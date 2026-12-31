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

        public DecorController(IDecorService decorService)
        {
            _decorService = decorService;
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
                return applied ? Ok() : Conflict("A newer layout has already been saved.");
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (Exception)
            {
                return StatusCode(500, "Unable to save decor right now.");
            }
        }
    }
}
