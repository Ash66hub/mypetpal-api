namespace mypetpal.Services.Contracts
{
    public interface IExperienceService
    {
        Task<bool> TouchLastActiveAsync(long userId, CancellationToken cancellationToken = default);

        /// <summary>Gives a player EXP and tells their game about it. Returns their new total, or null if there is no such player.</summary>
        Task<long?> AwardAsync(long userId, int amount, CancellationToken cancellationToken = default);
    }
}
