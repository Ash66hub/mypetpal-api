using System.ComponentModel.DataAnnotations;

namespace mypetpal.Models
{
    /// <summary>All of a player's story progress and belongings, as sent to the UI.</summary>
    /// <param name="Stories">The current step of each story that's been started, by story id.</param>
    /// <param name="Bag">The quantity of each item being carried, by item id.</param>
    public record GameProgress(
        IReadOnlyDictionary<string, string> Stories,
        IReadOnlyDictionary<string, int> Bag);

    public class CollectItemRequest
    {
        /// <summary>Different for every find, and the same when one is sent again.</summary>
        [MaxLength(64)]
        public string? RequestId { get; set; }
    }

    public class AdvanceStoryRequest
    {
        public string StepId { get; set; } = string.Empty;
    }

    public class JumpToStepRequest
    {
        public string StoryId { get; set; } = string.Empty;
        public string StepId { get; set; } = string.Empty;
    }
}
