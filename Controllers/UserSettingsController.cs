using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using mypetpal.Auth;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class UserSettingsController : ControllerBase
    {
        private readonly IUserSettingsService _settingsService;

        public UserSettingsController(IUserSettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        [HttpGet("{userId}")]
        public async Task<ActionResult<UserSettings>> Get(long userId)
        {
            if (!User.IsUser(userId)) return Forbid();

            var settings = await _settingsService.GetSettingsAsync(userId);
            return Ok(settings);
        }

        [HttpPost]
        public async Task<IActionResult> Post(UserSettings settings)
        {
            if (!User.IsUser(settings.UserId)) return Forbid();

            await _settingsService.UpdateSettingsAsync(settings);
            return Ok();
        }
    }
}
