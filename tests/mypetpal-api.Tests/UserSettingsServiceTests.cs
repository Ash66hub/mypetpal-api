using mypetpal.Models;
using mypetpal.Services;

namespace mypetpal.Tests;

public class UserSettingsServiceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task SeedUser(long userId)
    {
        await using var ctx = _db.NewContext();
        ctx.Users.Add(new User
        {
            UserId = userId,
            Id = $"user-{userId}",
            Username = $"user{userId}",
            Email = $"user{userId}@example.com",
            Password = "hash"
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task GetSettings_DefaultsLastFloorTo1()
    {
        await using var ctx = _db.NewContext();
        var settings = await new UserSettingsService(ctx).GetSettingsAsync(42);
        Assert.Equal(1, settings.LastFloor);
    }

    [Fact]
    public async Task UpdateSettings_PersistsAndClampsLastFloor()
    {
        await SeedUser(1);
        await using var ctx = _db.NewContext();
        var service = new UserSettingsService(ctx);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastFloor = 2 });
        Assert.Equal(2, (await service.GetSettingsAsync(1)).LastFloor);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastFloor = 5 });
        Assert.Equal(2, (await service.GetSettingsAsync(1)).LastFloor);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastFloor = 0 });
        Assert.Equal(1, (await service.GetSettingsAsync(1)).LastFloor);
    }
}
