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
