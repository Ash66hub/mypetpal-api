using mypetpal.Models;

namespace mypetpal.Services.Contracts
{
    public interface IProgressService
    {
        Task<GameProgress> GetAsync(long userId);

        /// <summary>
        /// Moves a story on to its next step, taking and giving that step's items. Asking for a step
        /// that's already been reached changes nothing, so requests can safely be repeated.
        /// </summary>
        /// <exception cref="KeyNotFoundException">There is no such story or step.</exception>
        /// <exception cref="InvalidOperationException">
        /// The step isn't next or something it needs is missing. The message is for the player.
        /// </exception>
        Task<GameProgress> AdvanceStoryAsync(long userId, string storyId, string stepId);

        /// <summary>
        /// Puts one of an item found in the world in the bag, up to as many as fit. Sending the same
        /// request again straight afterwards changes nothing.
        /// </summary>
        /// <exception cref="KeyNotFoundException">There is no such item to be found.</exception>
        Task<GameProgress> CollectItemAsync(long userId, string itemId, string? requestId = null);

        /// <summary>
        /// Takes the latest story the player has started back to its beginning, so that the one before
        /// is their latest. Undoes what it did to their bag, and removes anything collected for it.
        /// Changes nothing if no story has been started, or if the latest isn't the expected one (so that
        /// sending a reset twice can't reset two stories).
        /// </summary>
        Task<GameProgress> ResetLatestStoryAsync(long userId, string? expectedStoryId = null);

        /// <summary>
        /// For testing: puts the player at any step of any story, forwards or back. The stories before
        /// it are finished, the ones after it haven't been started, and the bag changes as if the
        /// steps in between had been played. Items found in the world are taken as found when a step
        /// needs them, and levels aren't checked.
        /// </summary>
        /// <exception cref="KeyNotFoundException">There is no such story or step.</exception>
        Task<GameProgress> JumpToStepAsync(long userId, string storyId, string stepId);
    }
}
