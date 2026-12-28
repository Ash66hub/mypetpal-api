using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using mypetpal.Auth;
using mypetpal.dbContext;
using mypetpal.Models;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class MiniGameScoresController : ControllerBase
    {
        private readonly ApplicationDbContext _context;

        public MiniGameScoresController(ApplicationDbContext context)
        {
            _context = context;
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
    }

    public class HighScoreRequest
    {
        public long Score { get; set; }
    }
}
