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
        private readonly ILogger<MiniGameScoresController> _logger;

        public MiniGameScoresController(
            ApplicationDbContext context,
            IExperienceService experienceService,
            MiniGameExperienceLimit experienceLimit,
            ILogger<MiniGameScoresController> logger)
        {
            _context = context;
            _experienceService = experienceService;
            _experienceLimit = experienceLimit;
            _logger = logger;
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
                _logger.LogInformation("New mini-game high score: UserId={UserId}, Game={Game}, Score={Score}", userId, "save-the-junk", request.Score);
            }
            else if (request.Score > score.SaveTheJunkHighScore)
            {
                score.SaveTheJunkHighScore = request.Score;
                _logger.LogInformation("New mini-game high score: UserId={UserId}, Game={Game}, Score={Score}", userId, "save-the-junk", request.Score);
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

            return await AwardAsync(userId, "save-the-junk", request.Score, ExperienceFor(request.Score));
        }

        /// <summary>
        /// The other mini-games, by the id the UI knows them by (MinigameId): how high a score can go
        /// and what it's worth. The games show the same sums. Adding one needs no migration.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, MiniGameRules> Games =
            new Dictionary<string, MiniGameRules>
            {
                ["crab-race"] = new(MaxScore: 100_000, PointsFor2Exp: 50),
                ["sandcastle-stack"] = new(MaxScore: 100_000, PointsFor2Exp: 10)
            };

        // POST: api/MiniGameScores/{userId}/{game}/experience
        [HttpPost("{userId}/{game}/experience")]
        public async Task<IActionResult> AwardExperience(long userId, string game, [FromBody] HighScoreRequest request)
        {
            if (!User.IsUser(userId)) return Forbid();
            if (!Games.TryGetValue(game, out var rules))
            {
                _logger.LogWarning("Unknown mini-game EXP request: UserId={UserId}, Game={Game}", userId, game);
                return NotFound("Unknown mini-game.");
            }
            if (request == null || request.Score < 0 || request.Score > rules.MaxScore)
            {
                return BadRequest("Invalid score.");
            }

            return await AwardAsync(userId, game, request.Score, rules.ExperienceFor(request.Score));
        }

        private async Task<IActionResult> AwardAsync(long userId, string game, long score, int earned)
        {
            var experience = await _experienceLimit.TakeAsync(userId, earned);
            var total = await _experienceService.AwardAsync(userId, experience);
            if (total == null)
            {
                return NotFound();
            }

            _logger.LogInformation(
                "Mini-game EXP awarded: UserId={UserId}, Game={Game}, Score={Score}, Earned={Earned}, Awarded={Awarded}, TotalExperience={TotalExperience}",
                userId,
                game,
                score,
                earned,
                experience,
                total);
            return Ok(new { experience, totalExperience = total });
        }
    }

    /// <summary>A mini-game's limits: 2 EXP for every `PointsFor2Exp` points, up to the most a round can give.</summary>
    public record MiniGameRules(long MaxScore, int PointsFor2Exp)
    {
        public int ExperienceFor(long score) =>
            (int)Math.Min(MiniGameScoresController.MaxExperiencePerRound, score / PointsFor2Exp * 2);
    }

    public class HighScoreRequest
    {
        public long Score { get; set; }
    }
}
