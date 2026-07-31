using Microsoft.AspNetCore.Mvc;
using NATS.Client;

namespace SEOC.Gateway.Controllers;

[ApiController]
[Route("api/v2/health")]
public class HealthController : ControllerBase
{
    private readonly ILogger<HealthController> _logger;
    private readonly IConnection _natsConnection;

    public HealthController(ILogger<HealthController> logger, IConnection natsConnection)
    {
        _logger = logger;
        _natsConnection = natsConnection;
    }

    [HttpGet]
    public IActionResult Get()
    {
        bool isNatsConnected = _natsConnection.State == ConnState.CONNECTED;

        if (isNatsConnected)
        {
            return Ok(new
            {
                status = "healthy",
                nats = "connected",
                timestamp = DateTime.UtcNow,
                service = "SEOC.Gateway",
                version = "2.0.0"
            });
        }
        else
        {
            return StatusCode(503, new
            {
                status = "unhealthy",
                nats = _natsConnection.State.ToString().ToLowerInvariant(),
                timestamp = DateTime.UtcNow,
                service = "SEOC.Gateway",
                version = "2.0.0"
            });
        }
    }
}
