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
