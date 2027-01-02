using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using mypetpal.Auth;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    /// <summary>Shortcuts for testing the stories. Only there when running in Development.</summary>
    [Authorize]
    [ApiController]
    [Route("api/Progress/{userId}/debug")]
    public class DebugProgressController : ControllerBase
    {
        private readonly IProgressService _progressService;
        private readonly IWebHostEnvironment _environment;

        public DebugProgressController(IProgressService progressService, IWebHostEnvironment environment)
        {
            _progressService = progressService;
            _environment = environment;
        }

        // POST: api/Progress/{userId}/debug/jump
        [HttpPost("jump")]
        public async Task<ActionResult<GameProgress>> JumpToStep(long userId, [FromBody] JumpToStepRequest request)
        {
            if (!_environment.IsDevelopment()) return NotFound();
            if (!User.IsUser(userId)) return Forbid();

            try
            {
                return Ok(await _progressService.JumpToStepAsync(userId, request.StoryId, request.StepId));
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(ex.Message);
            }
        }
    }
}
