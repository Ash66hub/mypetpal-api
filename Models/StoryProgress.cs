using System.ComponentModel.DataAnnotations;

namespace mypetpal.Models
{
    /// <summary>Where a player is in one story. No row means they haven't started it.</summary>
    public class StoryProgress
    {
        public long UserId { get; set; }

        [MaxLength(64)]
        public string StoryId { get; set; } = string.Empty;

        [MaxLength(64)]
        [ConcurrencyCheck]
        public string StepId { get; set; } = string.Empty;
    }
}
