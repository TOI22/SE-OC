using Microsoft.AspNetCore.Mvc;
using NATS.Client;
using SEOC.Gateway.Services;
using System.Text;
using Newtonsoft.Json;
using SEOC.Shared.Commands;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/spawn")]
public class SpawnController : ControllerBase
{
    private readonly IConnection _nats;
    private readonly CommandCorrelator _correlator;
    private readonly ILogger<SpawnController> _logger;

    public SpawnController(IConnection nats, CommandCorrelator correlator, ILogger<SpawnController> logger)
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
            if (command == null || string.IsNullOrEmpty(command.Blueprint))
            {
                return BadRequest(new { error = "Blueprint is required" });
            }

            var commandId = command.CommandId.ToString();
            var timestamp = DateTime.UtcNow;
            
            var jsonMessage = JsonConvert.SerializeObject(command);
            var payload = Encoding.UTF8.GetBytes(jsonMessage);
            
            _logger.LogInformation("Publishing spawn command {CommandId}", commandId);
            
            _nats.Publish("seoc.command.spawn", payload);
            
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
