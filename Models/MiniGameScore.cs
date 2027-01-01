namespace mypetpal.Models
{
    public class MiniGameScore
    {
        public int Id { get; set; }
        public long UserId { get; set; }
        public long SaveTheJunkHighScore { get; set; }
        public DateTime? ExperienceWindowStartUtc { get; set; }
        public int ExperienceEarnedInWindow { get; set; }
    }
}
