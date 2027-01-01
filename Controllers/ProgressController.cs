using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using mypetpal.Auth;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]/{userId}")]
    public class ProgressController : ControllerBase
    {
        private readonly IProgressService _progressService;

        public ProgressController(IProgressService progressService)
        {
            _progressService = progressService;
        }

        // GET: api/Progress/{userId}
        [HttpGet]
        public Task<ActionResult<GameProgress>> Get(long userId) =>
            RespondAsync(userId, () => _progressService.GetAsync(userId));

        // POST: api/Progress/{userId}/stories/{storyId}
        [HttpPost("stories/{storyId}")]
        public Task<ActionResult<GameProgress>> AdvanceStory(
            long userId, string storyId, [FromBody] AdvanceStoryRequest request) =>
            RespondAsync(userId, () => _progressService.AdvanceStoryAsync(userId, storyId, request.StepId));

        // DELETE: api/Progress/{userId}/stories/latest?expected={storyId}
        [HttpDelete("stories/latest")]
        public Task<ActionResult<GameProgress>> ResetLatestStory(long userId, [FromQuery] string? expected = null) =>
            RespondAsync(userId, () => _progressService.ResetLatestStoryAsync(userId, expected));

        // POST: api/Progress/{userId}/bag/{itemId}
        [HttpPost("bag/{itemId}")]
        public Task<ActionResult<GameProgress>> CollectItem(
            long userId, string itemId, [FromBody] CollectItemRequest request) =>
            RespondAsync(userId, () => _progressService.CollectItemAsync(userId, itemId, request.RequestId));

        private async Task<ActionResult<GameProgress>> RespondAsync(long userId, Func<Task<GameProgress>> action)
        {
            if (!User.IsUser(userId)) return Forbid();

            try
            {
                return Ok(await action());
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }
    }
}
