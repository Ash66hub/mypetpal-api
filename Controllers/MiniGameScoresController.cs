using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using mypetpal.Auth;
using mypetpal.dbContext;
using mypetpal.Models;
using mypetpal.Services;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class MiniGameScoresController : ControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly IExperienceService _experienceService;
        private readonly MiniGameExperienceLimit _experienceLimit;

        public MiniGameScoresController(
            ApplicationDbContext context,
            IExperienceService experienceService,
            MiniGameExperienceLimit experienceLimit)
        {
            _context = context;
            _experienceService = experienceService;
            _experienceLimit = experienceLimit;
        }

        [HttpGet("{userId}")]
        public async Task<ActionResult<MiniGameScore>> Get(long userId)
        {
            if (!User.IsUser(userId)) return Forbid();

            var score = await _context.MiniGameScores
                .FirstOrDefaultAsync(s => s.UserId == userId);

            if (score == null)
            {
                return Ok(new MiniGameScore { UserId = userId });
            }

            return Ok(score);
        }

        public const long MaxSaveTheJunkScore = 1_000_000;

        [HttpPost("{userId}/save-the-junk")]
        public async Task<IActionResult> UpdateSaveTheJunk(long userId, [FromBody] HighScoreRequest request)
        {
            if (!User.IsUser(userId)) return Forbid();
            if (request == null || request.Score < 0 || request.Score > MaxSaveTheJunkScore)
            {
                return BadRequest("Invalid score.");
            }

            var score = await _context.MiniGameScores
                .FirstOrDefaultAsync(s => s.UserId == userId);

            if (score == null)
            {
                score = new MiniGameScore { UserId = userId, SaveTheJunkHighScore = request.Score };
                _context.MiniGameScores.Add(score);
            }
            else if (request.Score > score.SaveTheJunkHighScore)
            {
                score.SaveTheJunkHighScore = request.Score;
            }

            await _context.SaveChangesAsync();
            return Ok(new { highScore = score.SaveTheJunkHighScore });
        }

        /// <summary>The most EXP one round can give, however high the score sent in.</summary>
        public const int MaxExperiencePerRound = 200;

        /// <summary>What a round is worth: 2 EXP for every 100 points. The game shows the same sum.</summary>
        public static int ExperienceFor(long score) =>
            (int)Math.Min(MaxExperiencePerRound, score / 100 * 2);

        // POST: api/MiniGameScores/{userId}/save-the-junk/experience
        [HttpPost("{userId}/save-the-junk/experience")]
        public async Task<IActionResult> AwardSaveTheJunkExperience(long userId, [FromBody] HighScoreRequest request)
        {
            if (!User.IsUser(userId)) return Forbid();
            if (request == null || request.Score < 0 || request.Score > MaxSaveTheJunkScore)
            {
                return BadRequest("Invalid score.");
            }

            var experience = await _experienceLimit.TakeAsync(userId, ExperienceFor(request.Score));
            var total = await _experienceService.AwardAsync(userId, experience);
            return total == null
                ? NotFound()
                : Ok(new { experience, totalExperience = total });
        }
    }

    public class HighScoreRequest
    {
        public long Score { get; set; }
    }
}
