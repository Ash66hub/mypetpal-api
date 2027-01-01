using System.ComponentModel.DataAnnotations;

namespace mypetpal.Models
{
    /// <summary>How many of an item a player is carrying, whichever world it came from.</summary>
    public class BagItem
    {
        public long UserId { get; set; }

        [MaxLength(64)]
        public string ItemId { get; set; } = string.Empty;

        [ConcurrencyCheck]
        public int Quantity { get; set; }

        /// <summary>The last find that was added, so that sending it again doesn't add another.</summary>
        [MaxLength(64)]
        public string? LastRequestId { get; set; }
    }
}
