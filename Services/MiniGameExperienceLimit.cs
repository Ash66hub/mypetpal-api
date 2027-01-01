using Microsoft.EntityFrameworkCore;
using mypetpal.dbContext;
using mypetpal.Models;

namespace mypetpal.Services
{
    /// <summary>
    /// Limits how much EXP mini-games can give each player in an hour. Scores come from the player's
    /// browser and can be made up, so this is set to more than anyone could really earn by playing.
    /// The window is stored in the database so it survives restarts and applies across instances.
    /// </summary>
    public class MiniGameExperienceLimit
    {
        public const int MaxPerHour = 3000;
        private static readonly TimeSpan WindowDuration = TimeSpan.FromHours(1);

        private readonly ApplicationDbContext _context;

        public MiniGameExperienceLimit(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <summary>Counts EXP towards the player's hourly limit, and returns how much of it they can have.</summary>
        public async Task<int> TakeAsync(long userId, int experience, DateTime? nowUtc = null)
        {
            if (experience <= 0)
            {
                return 0;
            }

            var now = nowUtc ?? DateTime.UtcNow;
            var score = await _context.MiniGameScores.FirstOrDefaultAsync(s => s.UserId == userId);
            if (score == null)
            {
                score = new MiniGameScore
                {
                    UserId = userId,
                    ExperienceWindowStartUtc = now,
                    ExperienceEarnedInWindow = 0
                };
                _context.MiniGameScores.Add(score);
            }
            else if (score.ExperienceWindowStartUtc == null || now - score.ExperienceWindowStartUtc >= WindowDuration)
            {
                score.ExperienceWindowStartUtc = now;
                score.ExperienceEarnedInWindow = 0;
            }

            var allowed = Math.Min(experience, Math.Max(0, MaxPerHour - score.ExperienceEarnedInWindow));
            if (allowed > 0)
            {
                score.ExperienceEarnedInWindow += allowed;
                await _context.SaveChangesAsync();
            }
            return allowed;
        }
    }
}
