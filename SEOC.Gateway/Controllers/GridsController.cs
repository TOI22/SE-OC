using Microsoft.AspNetCore.Mvc;
using NATS.Client;
using Npgsql;
using System.Text;
using Newtonsoft.Json;
using SEOC.Shared.Commands;
using Newtonsoft.Json.Linq;
using SEOC.Gateway.Services;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/grids")]
public class GridsController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly IConnection _nats;
    private readonly CommandCorrelator _correlator;
    private readonly ILogger<GridsController> _logger;

    public GridsController(
        IConfiguration configuration,
        IConnection nats,
        CommandCorrelator correlator,
        ILogger<GridsController> logger)
    {
        _configuration = configuration;
        _nats = nats;
        _correlator = correlator;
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
        try
        {
            var commandId = Guid.NewGuid().ToString();
            var timestamp = DateTime.UtcNow;

            var despawnCommand = new DespawnCommandDto
            {
                CommandId = Guid.Parse(commandId),
                LogicalId = logicalId
            };

            var jsonMessage = JsonConvert.SerializeObject(despawnCommand);
            _logger.LogInformation("Publishing despawn command {CommandId} for {LogicalId}", commandId, logicalId);

            _nats.Publish("seoc.command.despawn", Encoding.UTF8.GetBytes(jsonMessage));

            var response = await _correlator.WaitForCommandAsync(commandId, TimeSpan.FromSeconds(30));

            var connectionString = _configuration.GetConnectionString("TimescaleDB")
                ?? "Host=localhost;Database=seoc;Username=postgres;Password=postgres";
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync();
            await using var dbCmd = new NpgsqlCommand("DELETE FROM telemetry WHERE logical_id = @logicalId", conn);
            dbCmd.Parameters.AddWithValue("@logicalId", logicalId);
            await dbCmd.ExecuteNonQueryAsync();

            return Ok(new
            {
                success = true,
                command_id = commandId,
                logical_id = logicalId,
                response,
                elapsed_ms = (DateTime.UtcNow - timestamp).TotalMilliseconds
            });
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("Despawn command timed out after 30 seconds");
            return StatusCode(504, new { error = "Despawn command timed out" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing despawn for {LogicalId}", logicalId);
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPut("{logicalId}/script")]
    public async Task<IActionResult> UpdateScript(string logicalId, [FromBody] JObject scriptData)
    {
        try
        {
            var commandId = Guid.NewGuid().ToString();
            var timestamp = DateTime.UtcNow;

            var code = scriptData.TryGetValue("scriptCode", StringComparison.OrdinalIgnoreCase, out var sc) ? sc.ToString()
                     : scriptData.TryGetValue("code", StringComparison.OrdinalIgnoreCase, out var c) ? c.ToString()
                     : null;

            if (string.IsNullOrEmpty(code))
                return BadRequest(new { error = "scriptCode or code is required" });

            var injectCommand = new PBInjectCommandDto
            {
                CommandId = Guid.Parse(commandId),
                LogicalId = logicalId,
                Code = code,
                AutoRun = false
            };

            var jsonMessage = JsonConvert.SerializeObject(injectCommand);
            _logger.LogInformation("Publishing PB inject command {CommandId} for {LogicalId}", commandId, logicalId);

            _nats.Publish("seoc.command.pb.inject", Encoding.UTF8.GetBytes(jsonMessage));

            var response = await _correlator.WaitForCommandAsync(commandId, TimeSpan.FromSeconds(30));

            return Ok(new
            {
                success = true,
                command_id = commandId,
                logical_id = logicalId,
                script_length = code.Length,
                response,
                elapsed_ms = (DateTime.UtcNow - timestamp).TotalMilliseconds
            });
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("PB inject command timed out after 30 seconds");
            return StatusCode(504, new { error = "Script injection timed out" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error injecting script for {LogicalId}", logicalId);
            return StatusCode(500, new { error = ex.Message });
        }
    }

    [HttpPost("{logicalId}/run")]
    public async Task<IActionResult> RunGrid(string logicalId, [FromBody] JObject? runData)
    {
        try
        {
            var commandId = Guid.NewGuid().ToString();
            var timestamp = DateTime.UtcNow;

            var argument = runData?.TryGetValue("argument", StringComparison.OrdinalIgnoreCase, out var arg) == true ? arg.ToString() : "";

            var runCommand = new PBRunCommandDto
            {
                CommandId = Guid.Parse(commandId),
                LogicalId = logicalId,
                Argument = argument ?? ""
            };

            var jsonMessage = JsonConvert.SerializeObject(runCommand);
            _logger.LogInformation("Publishing PB run command {CommandId} for {LogicalId}", commandId, logicalId);

            _nats.Publish("seoc.command.pb.run", Encoding.UTF8.GetBytes(jsonMessage));

            var response = await _correlator.WaitForCommandAsync(commandId, TimeSpan.FromSeconds(30));

            return Ok(new
            {
                success = true,
                command_id = commandId,
                logical_id = logicalId,
                response,
                elapsed_ms = (DateTime.UtcNow - timestamp).TotalMilliseconds
            });
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("PB run command timed out after 30 seconds");
            return StatusCode(504, new { error = "Script run timed out" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error running script for {LogicalId}", logicalId);
            return StatusCode(500, new { error = ex.Message });
        }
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
