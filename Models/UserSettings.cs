using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

using System;

namespace mypetpal.Models
{
    public class UserSettings
    {
        [Key]
        public long UserId { get; set; }

        public float LastPetX { get; set; } = 1000f; // Default to room center
        public float LastPetY { get; set; } = 1027f; // Default to room center + offset

        public int LastFloor { get; set; } = 1; // 1 = ground floor, 2 = second floor

        public const string LocationHouse = "house";
        public const string LocationWorld = "world";

        [MaxLength(16)]
        public string LastLocation { get; set; } = LocationHouse; // "house" or "world" (the overworld)
        public const string HomeWorldId = "meadow"; // The world outside the front door

        [MaxLength(64)]
        public string LastWorldId { get; set; } = HomeWorldId; // Which overworld the position below is in
        public float LastWorldX { get; set; } = 0f; // Pet position in the overworld, in world-scene px
        public float LastWorldY { get; set; } = 0f;

        public float LastCameraX { get; set; } = 1000f; // Default to room center
        public float LastCameraY { get; set; } = 1000f; // Default to room center

        public float ZoomLevel { get; set; } = 5.0f; // Default zoom

        public bool IsMuted { get; set; } = false;
        public float MusicVolume { get; set; } = 0.5f;
        public float SoundVolume { get; set; } = 0.5f;
        public bool MusicEnabled { get; set; } = true;
        public bool NeighborhoodPanelCollapsed { get; set; } = false;

        [ForeignKey("UserId")]
        [JsonIgnore]
        public virtual User? User { get; set; }
    }
}
