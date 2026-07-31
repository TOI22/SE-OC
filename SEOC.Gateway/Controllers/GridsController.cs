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
