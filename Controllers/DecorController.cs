using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using mypetpal.Auth;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("[controller]")]
    public class DecorController : ControllerBase
    {
        private readonly IDecorService _decorService;
        private readonly ILogger<DecorController> _logger;

        public DecorController(IDecorService decorService, ILogger<DecorController> logger)
        {
            _decorService = decorService;
            _logger = logger;
        }

        // GET: /Decor?userId={userId}
        [HttpGet]
        public async Task<IActionResult> GetDecor([FromQuery] long userId)
        {
            var decor = await _decorService.GetDecorByUserIdAsync(userId);
            return Ok(decor);
        }

        // POST: /Decor?userId={userId}
        [HttpPost]
        public async Task<IActionResult> SaveDecor([FromQuery] long userId, [FromBody] List<DecorInstance> instances)
        {
            if (!User.IsUser(userId)) return Forbid();

            try
            {
                long? revision = long.TryParse(Request.Headers["X-Layout-Revision"].FirstOrDefault(), out var parsed)
                    ? parsed
                    : null;
                var applied = await _decorService.SaveDecorForUserAsync(userId, instances, revision);
                if (!applied)
                {
                    _logger.LogWarning("Decor save conflict for UserId={UserId}, Revision={Revision}", userId, revision);
                    return Conflict("A newer layout has already been saved.");
                }
                return Ok();
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning("Decor save rejected for UserId={UserId}: {Reason}", userId, ex.Message);
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Decor save failed unexpectedly for UserId={UserId}", userId);
                return StatusCode(500, "Unable to save decor right now.");
            }
        }
    }
}
