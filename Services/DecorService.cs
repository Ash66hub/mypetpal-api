using Microsoft.EntityFrameworkCore;
using mypetpal.dbContext;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Services
{
    public class DecorService : IDecorService
    {
        public const int MaxDecorInstances = 500;

        private static readonly HashSet<string> AllowedRotations = new(StringComparer.OrdinalIgnoreCase)
        {
            "SE",
            "SW",
            "v2:SE",
            "v2:SW",
            "v2:NW",
            "v2:NE"
        };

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
        private readonly ApplicationDbContext _context;

        public DecorService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<DecorInstance>> GetDecorByUserIdAsync(long userId)
        {
            return await _context.DecorInstances
                .Where(d => d.UserId == userId)
                .ToListAsync();
        }

        public async Task SaveDecorForUserAsync(long userId, List<DecorInstance> instances)
        {
            if (instances == null)
            {
                throw new ArgumentException("Decor list is required.");
            }

            if (instances.Count > MaxDecorInstances)
            {
                throw new ArgumentException($"A room cannot have more than {MaxDecorInstances} decor items.");
            }

            // Remove existing decor for this user
            var existingDecor = await _context.DecorInstances
                .Where(d => d.UserId == userId)
                .ToListAsync();
            
            _context.DecorInstances.RemoveRange(existingDecor);

            // Add new decor instances
            foreach (var instance in instances)
            {
                if (string.IsNullOrWhiteSpace(instance.DecorId) || instance.DecorId.Length > 32)
                {
                    throw new ArgumentException("Invalid decor identifier.");
                }

                instance.UserId = userId;
                instance.Id = 0; // Ensure new ID is generated
                instance.DecorId = instance.DecorId.Trim();
                instance.Rotation = NormalizeRotation(instance.Rotation);
                instance.Floor = Math.Clamp(instance.Floor, 1, 2);
                _context.DecorInstances.Add(instance);
            }

            await _context.SaveChangesAsync();
        }
    }
}
