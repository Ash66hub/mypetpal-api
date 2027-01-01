using Microsoft.EntityFrameworkCore;
using mypetpal.Models;

namespace mypetpal.dbContext
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }

        public DbSet<User> Users { get; set; }
        public DbSet<UserPet> UserPets { get; set; }
        public DbSet<PetAttributes> PetAttributes { get; set; }
        public DbSet<Friendship> Friendships { get; set; }
        public DbSet<DecorInstance> DecorInstances { get; set; }
        public DbSet<UserSettings> UserSettings { get; set; }
        public DbSet<VisitInvitation> VisitInvitations { get; set; }
        public DbSet<MiniGameScore> MiniGameScores { get; set; }
        public DbSet<StoryProgress> StoryProgress { get; set; }
        public DbSet<BagItem> BagItems { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Configure relationships and other model configurations here
            modelBuilder.Entity<Friendship>()
                  .HasKey(f => f.Id);

            modelBuilder.Entity<User>()
                  .HasKey(u => u.UserId);

            modelBuilder.Entity<User>()
                .HasIndex(u => u.Id)
                .IsUnique();

            modelBuilder.Entity<UserPet>()
               .HasOne(up => up.PetAttributes)
               .WithOne()
               .HasForeignKey<UserPet>(up => up.PetId)
               .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<UserPet>()
               .HasOne<User>() 
               .WithMany()
               .HasForeignKey(up => up.UserId)
               .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<UserPet>()
                .HasOne<User>() 
                .WithMany()
                .HasForeignKey(up => up.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PetAttributes>()
                .HasKey(pa => pa.PetId);

            modelBuilder.Entity<PetAttributes>()
                .HasIndex(pa => pa.Id)
                .IsUnique();


            modelBuilder.Entity<DecorInstance>()
                .HasKey(d => d.Id);

            modelBuilder.Entity<DecorInstance>()
                .Property(d => d.Floor)
                .HasDefaultValue(1);

            modelBuilder.Entity<DecorInstance>()
                .HasIndex(d => new { d.UserId, d.Floor });

            modelBuilder.Entity<UserSettings>()
                .HasKey(u => u.UserId);

            modelBuilder.Entity<UserSettings>()
                .Property(u => u.LastFloor)
                .HasDefaultValue(1);

            modelBuilder.Entity<UserSettings>()
                .Property(u => u.LastLocation)
                .HasDefaultValue(mypetpal.Models.UserSettings.LocationHouse);

            modelBuilder.Entity<UserSettings>()
                .Property(u => u.LastWorldId)
                .HasDefaultValue(mypetpal.Models.UserSettings.HomeWorldId);

            modelBuilder.Entity<VisitInvitation>()
                .HasKey(v => v.Id);

            modelBuilder.Entity<MiniGameScore>()
                .HasKey(m => m.Id);

            modelBuilder.Entity<MiniGameScore>()
                .HasIndex(m => m.UserId);

            modelBuilder.Entity<StoryProgress>()
                .HasKey(p => new { p.UserId, p.StoryId });

            modelBuilder.Entity<StoryProgress>()
                .HasOne<User>()
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<BagItem>()
                .HasKey(i => new { i.UserId, i.ItemId });

            modelBuilder.Entity<BagItem>()
                .HasOne<User>()
                .WithMany()
                .HasForeignKey(i => i.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            base.OnModelCreating(modelBuilder);
        }
    }
}


