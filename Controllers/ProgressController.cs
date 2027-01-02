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
        private readonly ILogger<ProgressController> _logger;

        public ProgressController(IProgressService progressService, ILogger<ProgressController> logger)
        {
            _progressService = progressService;
            _logger = logger;
        }

        // GET: api/Progress/{userId}
        [HttpGet]
        public Task<ActionResult<GameProgress>> Get(long userId) =>
            RespondAsync(userId, "get", () => _progressService.GetAsync(userId));

        // POST: api/Progress/{userId}/stories/{storyId}
        [HttpPost("stories/{storyId}")]
        public Task<ActionResult<GameProgress>> AdvanceStory(
            long userId, string storyId, [FromBody] AdvanceStoryRequest request) =>
            RespondAsync(userId, $"advance_story:{storyId}:{request.StepId}", async () =>
            {
                var result = await _progressService.AdvanceStoryAsync(userId, storyId, request.StepId);
                _logger.LogInformation(
                    "Story advanced: UserId={UserId}, StoryId={StoryId}, StepId={StepId}",
                    userId,
                    storyId,
                    request.StepId);
                return result;
            });

        // DELETE: api/Progress/{userId}/stories/latest?expected={storyId}
        [HttpDelete("stories/latest")]
        public Task<ActionResult<GameProgress>> ResetLatestStory(long userId, [FromQuery] string? expected = null) =>
            RespondAsync(userId, $"reset_story:{expected ?? "(any)"}", async () =>
            {
                var result = await _progressService.ResetLatestStoryAsync(userId, expected);
                _logger.LogInformation(
                    "Latest story reset: UserId={UserId}, ExpectedStoryId={ExpectedStoryId}",
                    userId,
                    expected ?? "(any)");
                return result;
            });

        // POST: api/Progress/{userId}/bag/{itemId}
        [HttpPost("bag/{itemId}")]
        public Task<ActionResult<GameProgress>> CollectItem(
            long userId, string itemId, [FromBody] CollectItemRequest request) =>
            RespondAsync(userId, $"collect_item:{itemId}", async () =>
            {
                var result = await _progressService.CollectItemAsync(userId, itemId, request.RequestId);
                _logger.LogInformation("Item collected: UserId={UserId}, ItemId={ItemId}", userId, itemId);
                return result;
            });

        private async Task<ActionResult<GameProgress>> RespondAsync(long userId, string actionName, Func<Task<GameProgress>> action)
        {
            if (!User.IsUser(userId)) return Forbid();

            try
            {
                return Ok(await action());
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogWarning("Progress action not found: UserId={UserId}, Action={Action}, Reason={Reason}", userId, actionName, ex.Message);
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning("Progress action conflict: UserId={UserId}, Action={Action}, Reason={Reason}", userId, actionName, ex.Message);
                return Conflict(ex.Message);
            }
        }
    }
}
