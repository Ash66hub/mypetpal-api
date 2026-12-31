using mypetpal.Models;

namespace mypetpal.Services.Contracts
{
    public interface IDecorService
    {
        Task<List<DecorInstance>> GetDecorByUserIdAsync(long userId);

        /// <summary>
        /// Replaces the user's room. Returns false (and saves nothing) when `revision` is older than
        /// one already applied, which means a newer save got there first.
        /// </summary>
        Task<bool> SaveDecorForUserAsync(long userId, List<DecorInstance> instances, long? revision = null);
    }
}
