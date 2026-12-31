using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using mypetpal.dbContext;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Services
{
    public class DecorService : IDecorService
    {
        public const int MaxDecorInstances = 250;

        private static readonly HashSet<string> AllowedRotations = new(StringComparer.OrdinalIgnoreCase)
        {
            "SE",
            "SW",
            "v2:SE",
            "v2:SW",
            "v2:NW",
            "v2:NE"
        };

        // A save replaces a user's whole room, so two at once can duplicate or interleave rows.
        // Saves for one user are queued here, and the database lock below covers other instances.
        private static readonly ConcurrentDictionary<long, SemaphoreSlim> UserLocks = new();
        // The newest revision applied per user, so a slow, abandoned request that lands late
        // can't overwrite a newer layout. In memory only: a restart forgets it, which is safe.
        private static readonly ConcurrentDictionary<long, long> LastRevisions = new();

        private readonly ApplicationDbContext _context;

        public DecorService(ApplicationDbContext context)
        {
            _context = context;
        }

        private static string NormalizeRotation(string? rotation)
        {
            var trimmed = rotation?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !AllowedRotations.Contains(trimmed))
            {
                return "SE";
            }

            return trimmed.StartsWith("v2:", StringComparison.OrdinalIgnoreCase)
                ? "v2:" + trimmed[3..].ToUpperInvariant()
                : trimmed.ToUpperInvariant();
        }

        public async Task<List<DecorInstance>> GetDecorByUserIdAsync(long userId)
        {
            return await _context.DecorInstances
                .Where(d => d.UserId == userId)
                .ToListAsync();
        }

        public async Task<bool> SaveDecorForUserAsync(long userId, List<DecorInstance> instances, long? revision = null)
        {
            if (instances == null)
            {
                throw new ArgumentException("Decor list is required.");
            }

            if (instances.Count > MaxDecorInstances)
            {
                throw new ArgumentException($"A room cannot have more than {MaxDecorInstances} decor items.");
            }

            foreach (var instance in instances)
            {
                if (string.IsNullOrWhiteSpace(instance.DecorId) || instance.DecorId.Length > 32)
                {
                    throw new ArgumentException("Invalid decor identifier.");
                }
            }

            var gate = UserLocks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                if (revision.HasValue
                    && LastRevisions.TryGetValue(userId, out var latest)
                    && revision.Value < latest)
                {
                    return false;
                }

                await using var transaction = await _context.Database.BeginTransactionAsync();
                if (_context.Database.IsNpgsql())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT pg_advisory_xact_lock({userId})");
                }

                var existingDecor = await _context.DecorInstances
                    .Where(d => d.UserId == userId)
                    .ToListAsync();
                _context.DecorInstances.RemoveRange(existingDecor);

                foreach (var instance in instances)
                {
                    instance.UserId = userId;
                    instance.Id = 0; // Ensure new ID is generated
                    instance.DecorId = instance.DecorId.Trim();
                    instance.Rotation = NormalizeRotation(instance.Rotation);
                    instance.Floor = Math.Clamp(instance.Floor, 1, 2);
                    _context.DecorInstances.Add(instance);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                if (revision.HasValue)
                {
                    LastRevisions.AddOrUpdate(userId, revision.Value, (_, old) => Math.Max(old, revision.Value));
                }
                return true;
            }
            finally
            {
                gate.Release();
            }
        }
    }
}
