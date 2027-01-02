using Microsoft.AspNetCore.Mvc;
using mypetpal.Services.Contracts;
using mypetpal.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using mypetpal.Auth;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("[controller]")]
    public class UsersController : ControllerBase
    {
        private readonly IUserService _userService;
        private readonly IExperienceService _experienceService;
        private readonly ILogger<UsersController> _logger;

        private UserDto MapToDto(User user, bool includeEmail = false)
        {
            return new UserDto
            {
                UserId = user.UserId,
                Id = user.Id,
                Username = user.Username,
                ProfilePictureUrl = user.ProfilePictureUrl,
                CurrentLevel = user.CurrentLevel,
                TotalExperience = user.TotalExperience,
                LastActive = user.LastActive,
                Email = includeEmail ? user.Email : null,
                AuthProvider = user.AuthProvider,
                HasLocalPassword = user.HasLocalPassword
            };
        }

        public UsersController(
            IUserService userService,
            IExperienceService experienceService,
            ILogger<UsersController> logger)
        {
            _userService = userService;
            _experienceService = experienceService;
            _logger = logger;
        }

        // POST: User (Create new user)
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        [HttpPost("signup")]
        public async Task<IActionResult> CreateUser([FromBody] User user)
        {
            if (!IsPasswordValid(user.Password))
            {
                _logger.LogWarning("Signup failed for Username={Username}: weak password.", user.Username);
                return BadRequest("Password must be at least 12 characters and include both letters and numbers.");
            }

            try
            {
                var createdUser = await _userService.CreateNewUser(user.Username, user.Email, user.Password);
                _logger.LogInformation(
                    "Signup succeeded: UserId={UserId}, Username={Username}",
                    createdUser.UserId,
                    createdUser.Username);
                return CreatedAtAction(nameof(GetUserById), new { userId = createdUser.UserId }, MapToDto(createdUser, true));
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning("Signup conflict for Username={Username}: {Reason}", user.Username, ex.Message);
                return Conflict(ex.Message); // Handle conflict if username or email already exists
            }
        }

        private static bool IsPasswordValid(string? password)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            {
                return false;
            }

            var hasLetter = password.Any(char.IsLetter);
            var hasDigit = password.Any(char.IsDigit);
            return hasLetter && hasDigit;
        }

        [HttpGet("leaderboard")]
        public async Task<IActionResult> GetLeaderboard([FromQuery] int top = 10)
        {
            var leaderboard = await _userService.GetLeaderboard(top);
            return Ok(leaderboard);
        }

        // GET: User/{userId}
        [HttpGet("{userId}")]
        public async Task<IActionResult> GetUserById(long userId)
        {
            if (!User.IsUser(userId)) return Forbid();

            var user = await _userService.GetUserById(userId);

            if (user == null)
            {
                return NotFound();
            }

            return Ok(MapToDto(user, false));
        }

        [HttpGet("id/{id}")]
        public async Task<IActionResult> GetUserByStringId(string id)
        {
            var user = await _userService.GetUserById(id);

            if (user == null)
            {
                return NotFound();
            }

            if (!User.IsUser(user.UserId)) return Forbid();

            return Ok(MapToDto(user, false));
        }

        [HttpPost("{userId}/profile-picture")]
        public async Task<IActionResult> UpdateProfilePicture(long userId, IFormFile? file)
        {
            if (!User.IsUser(userId)) return Forbid();

            if (file == null || file.Length == 0)
            {
                return BadRequest("Profile image file is required.");
            }

            try
            {
                var updated = await _userService.UpdateProfilePicture(userId, file);
                _logger.LogInformation("Profile picture updated for UserId={UserId}, Username={Username}", updated.UserId, updated.Username);
                return Ok(MapToDto(updated, true));
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning("Profile picture update rejected for UserId={UserId}: {Reason}", userId, ex.Message);
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("activity")]
        public async Task<IActionResult> UpdateActivity([FromQuery] long? userId, [FromQuery] string? id)
        {
            long resolvedUserId;

            if (userId.HasValue)
            {
                resolvedUserId = userId.Value;
            }
            else if (!string.IsNullOrWhiteSpace(id))
            {
                var user = await _userService.GetUserById(id);
                if (user == null)
                {
                    return NotFound();
                }

                resolvedUserId = user.UserId;
            }
            else
            {
                return BadRequest("Provide either userId or id.");
            }

            if (!User.IsUser(resolvedUserId)) return Forbid();

            var updated = await _experienceService.TouchLastActiveAsync(resolvedUserId);
            if (!updated)
            {
                return NotFound();
            }

            return Ok();
        }
    }
}
