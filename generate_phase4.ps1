# SEOC Gateway Phase 4 Script
$basePath = "d:\repos\SE.Plugins\TOI22\SE-OC\SEOC.Gateway"

# Create directories if they don't exist
$dirs = @("Middleware", "Services", "Controllers")
foreach ($dir in $dirs) {
    $fullPath = Join-Path $basePath $dir
    if (-not (Test-Path $fullPath)) {
        New-Item -ItemType Directory -Path $fullPath -Force | Out-Null
    }
}

# 1. Program.cs
$programContent = @"
using System.Text.Json;
using NATS.Net;
using Serilog;
using SEOC.Gateway.Middleware;
using SEOC.Gateway.Services;

var builder = WebApplication.CreateBuilder(args);

// Serilog configuration
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/seoc-gateway-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();

builder.Host.UseSerilog();

// Add services
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// NATS connection
var natsUrl = builder.Configuration["NATS:Url"] ?? "nats://localhost:4222";
builder.Services.AddSingleton<INatsConnection>(sp => 
{
    var nats = new NatsConnection(new NatsOpts { Url = natsUrl });
    nats.ConnectAsync().GetAwaiter().GetResult();
    return nats;
});

// Command Correlator service
builder.Services.AddSingleton<CommandCorrelator>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CommandCorrelator>());

var app = builder.Build();

// Middleware
app.UseMiddleware<ApiKeyMiddleware>();

// Swagger
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
"@

Out-File -FilePath (Join-Path $basePath "Program.cs") -InputObject $programContent -Encoding UTF8

# 2. Middleware/ApiKeyMiddleware.cs
$middlewareContent = @"
namespace SEOC.Gateway.Middleware;

public class ApiKeyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ApiKeyMiddleware> _logger;

    public ApiKeyMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<ApiKeyMiddleware> logger)
    {
        _next = next;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Headers.TryGetValue("X-API-KEY", out var extractedApiKey))
        {
            context.Response.StatusCode = 401;
            await context.Response.WriteAsJsonAsync(new { error = "API Key was not provided." });
            return;
        }

        var configuredApiKey = _configuration["ApiKey"] ?? "seoc-dev-key-2024";
        if (!configuredApiKey.Equals(extractedApiKey))
        {
            context.Response.StatusCode = 401;
            await context.Response.WriteAsJsonAsync(new { error = "Unauthorized client." });
            return;
        }

        _logger.LogInformation("API Key validated for {Method} {Path}", context.Request.Method, context.Request.Path);
        await _next(context);
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Middleware\ApiKeyMiddleware.cs") -InputObject $middlewareContent -Encoding UTF8

# 3. Services/CommandCorrelator.cs
$correlatorContent = @"
using NATS.Net;
using NATS.Client.Core;
using System.Collections.Concurrent;
using System.Text.Json;

namespace SEOC.Gateway.Services;

public class CommandCorrelator : BackgroundService
{
    private readonly INatsConnection _nats;
    private readonly ILogger<CommandCorrelator> _logger;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pendingCommands = new();

    public CommandCorrelator(INatsConnection nats, ILogger<CommandCorrelator> logger)
    {
        _nats = nats;
        _logger = logger;
    }

    public Task<JsonElement> WaitForCommandAsync(string commandId, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_pendingCommands.TryAdd(commandId, tcs))
        {
            _ = tcs.Task.WaitAsync(timeout).ContinueWith(t =>
            {
                _pendingCommands.TryRemove(commandId, out _);
            });
            return tcs.Task.WaitAsync(timeout);
        }
        throw new InvalidOperationException($"Command {commandId} already exists");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CommandCorrelator started listening to se.events.grid.*");
        
        await foreach (var msg in _nats.SubscribeAsync<string>("se.events.grid.*", cancellationToken: stoppingToken))
        {
            try
            {
                var eventData = JsonDocument.Parse(msg.Data).RootElement;
                if (eventData.TryGetProperty("command_id", out var cmdIdElement))
                {
                    var commandId = cmdIdElement.GetString();
                    if (!string.IsNullOrEmpty(commandId) && _pendingCommands.TryRemove(commandId, out var tcs))
                    {
                        tcs.TrySetResult(eventData);
                        _logger.LogInformation("Resolved command {CommandId}", commandId);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing NATS event");
            }
        }
    }

    public override void Dispose()
    {
        _nats.DisposeAsync().AsTask().GetAwaiter().GetResult();
        base.Dispose();
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Services\CommandCorrelator.cs") -InputObject $correlatorContent -Encoding UTF8

# 4. Controllers/HealthController.cs
$healthContent = @"
using Microsoft.AspNetCore.Mvc;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/health")]
public class HealthController : ControllerBase
{
    private readonly ILogger<HealthController> _logger;

    public HealthController(ILogger<HealthController> logger)
    {
        _logger = logger;
    }

    [HttpGet]
    public IActionResult Get()
    {
        _logger.LogInformation("Health check requested");
        return Ok(new
        {
            status = "healthy",
            timestamp = DateTime.UtcNow,
            service = "SEOC.Gateway",
            version = "2.0.0"
        });
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Controllers\HealthController.cs") -InputObject $healthContent -Encoding UTF8

# 5. Controllers/GridsController.cs
$gridsContent = @"
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using System.Text.Json;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/grids")]
public class GridsController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<GridsController> _logger;

    public GridsController(IConfiguration configuration, ILogger<GridsController> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> GetGrids()
    {
        var connectionString = _configuration.GetConnectionString("TimescaleDB") 
            ?? "Host=localhost;Database=seoc;Username=postgres;Password=postgres";
        
        var grids = new List<Dictionary<string, object>>();
        
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        
        await using var cmd = new NpgsqlCommand("""
            SELECT DISTINCT ON (logical_id) 
                logical_id, 
                name, 
                type, 
                status, 
                created_at
            FROM telemetry
            ORDER BY logical_id, created_at DESC
        """, conn);
        
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var grid = new Dictionary<string, object>
            {
                ["logical_id"] = reader["logical_id"].ToString(),
                ["name"] = reader["name"].ToString() ?? "",
                ["type"] = reader["type"].ToString() ?? "",
                ["status"] = reader["status"].ToString() ?? "unknown",
                ["created_at"] = reader["created_at"]
            };
            grids.Add(grid);
        }
        
        return Ok(new { grids, total = grids.Count });
    }

    [HttpDelete("{logicalId}")]
    public async Task<IActionResult> DeleteGrid(string logicalId)
    {
        var connectionString = _configuration.GetConnectionString("TimescaleDB")
            ?? "Host=localhost;Database=seoc;Username=postgres;Password=postgres";
        
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        
        await using var cmd = new NpgsqlCommand("DELETE FROM telemetry WHERE logical_id = @logicalId", conn);
        cmd.Parameters.AddWithValue("@logicalId", logicalId);
        
        var affected = await cmd.ExecuteNonQueryAsync();
        _logger.LogInformation("Deleted {Count} records for grid {LogicalId}", affected, logicalId);
        
        return Ok(new { deleted = affected, logical_id = logicalId });
    }

    [HttpPut("{id}/script")]
    public async Task<IActionResult> UpdateScript(int id, [FromBody] JsonElement scriptData)
    {
        _logger.LogInformation("Updating script for grid {Id}", id);
        
        // Stub implementation - would store script in database
        var script = scriptData.GetProperty("script").GetString();
        
        return Ok(new { 
            message = "Script updated", 
            grid_id = id,
            script_length = script?.Length ?? 0,
            timestamp = DateTime.UtcNow
        });
    }

    [HttpPost("{id}/run")]
    public async Task<IActionResult> RunGrid(int id, [FromBody] JsonElement runData)
    {
        _logger.LogInformation("Running grid {Id}", id);
        
        var parameters = runData.TryGetProperty("parameters", out var p) ? p.ToString() : "{}";
        
        // Stub implementation - would trigger actual run via NATS
        return Ok(new { 
            message = "Grid run initiated", 
            grid_id = id,
            parameters = JsonDocument.Parse(parameters),
            timestamp = DateTime.UtcNow
        });
    }

    [HttpGet("{id}/echo")]
    public IActionResult Echo(int id)
    {
        return Ok(new { 
            echo = true, 
            grid_id = id,
            timestamp = DateTime.UtcNow,
            service = "SEOC.Gateway"
        });
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Controllers\GridsController.cs") -InputObject $gridsContent -Encoding UTF8

# 6. Controllers/SpawnController.cs
$spawnContent = @"
using Microsoft.AspNetCore.Mvc;
using NATS.Net;
using SEOC.Gateway.Services;
using System.Text.Json;
using SEOC.Shared;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/spawn")]
public class SpawnController : ControllerBase
{
    private readonly INatsConnection _nats;
    private readonly CommandCorrelator _correlator;
    private readonly ILogger<SpawnController> _logger;

    public SpawnController(INatsConnection nats, CommandCorrelator correlator, ILogger<SpawnController> logger)
    {
        _nats = nats;
        _correlator = correlator;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Spawn([FromBody] SpawnCommandDto command)
    {
        try
        {
            if (command == null || string.IsNullOrEmpty(command.BlueprintId))
            {
                return BadRequest(new { error = "BlueprintId is required" });
            }

            var commandId = Guid.NewGuid().ToString();
            var timestamp = DateTime.UtcNow;
            
            var message = new
            {
                command_id = commandId,
                blueprint_id = command.BlueprintId,
                payload = command.Payload ?? new Dictionary<string, object>(),
                timestamp,
                source = "seoc.gateway"
            };
            
            var jsonMessage = JsonSerializer.Serialize(message);
            
            _logger.LogInformation("Publishing spawn command {CommandId} for blueprint {BlueprintId}", 
                commandId, command.BlueprintId);
            
            await _nats.PublishAsync("se.commands.grid.spawn", jsonMessage);
            
            // Wait for the spawned event (timeout 30 seconds)
            var response = await _correlator.WaitForCommandAsync(commandId, TimeSpan.FromSeconds(30));
            
            _logger.LogInformation("Spawn command {CommandId} completed", commandId);
            
            return Ok(new
            {
                success = true,
                command_id = commandId,
                response = response,
                elapsed_ms = (DateTime.UtcNow - timestamp).TotalMilliseconds
            });
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Spawn command timed out after 30 seconds");
            return StatusCode(504, new { error = "Spawn command timed out after 30 seconds" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing spawn command");
            return StatusCode(500, new { error = ex.Message });
        }
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Controllers\SpawnController.cs") -InputObject $spawnContent -Encoding UTF8

# 7. Controllers/BlueprintsController.cs
$blueprintsContent = @"
using Microsoft.AspNetCore.Mvc;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/blueprints")]
public class BlueprintsController : ControllerBase
{
    private readonly ILogger<BlueprintsController> _logger;

    public BlueprintsController(ILogger<BlueprintsController> logger)
    {
        _logger = logger;
    }

    [HttpGet]
    public IActionResult GetBlueprints()
    {
        _logger.LogInformation("Fetching blueprints");
        
        // Stub implementation - would fetch from database
        return Ok(new
        {
            blueprints = Array.Empty<object>(),
            total = 0,
            message = "Blueprint listing will be available in Phase 5"
        });
    }
}
"@

Out-File -FilePath (Join-Path $basePath "Controllers\BlueprintsController.cs") -InputObject $blueprintsContent -Encoding UTF8

Write-Host "SEOC Gateway Phase 4 files generated successfully at $basePath"
Write-Host "Generated files:"
Get-ChildItem -Recurse -Path $basePath -Include "*.cs" | ForEach-Object { Write-Host "  - $($_.FullName)" }
```
