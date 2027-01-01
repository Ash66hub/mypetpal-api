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

    [Fact]
    public async Task UpdateSettings_RemembersWhichWorldAndNormalizesInvalidIds()
    {
        await SeedUser(1);
        await using var ctx = _db.NewContext();
        var service = new UserSettingsService(ctx);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1 });
        Assert.Equal("meadow", (await service.GetSettingsAsync(1)).LastWorldId);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastWorldId = "beach" });
        Assert.Equal("beach", (await service.GetSettingsAsync(1)).LastWorldId);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastWorldId = "   " });
        Assert.Equal("meadow", (await service.GetSettingsAsync(1)).LastWorldId);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastWorldId = "bad world!" });
        Assert.Equal("meadow", (await service.GetSettingsAsync(1)).LastWorldId);
    }

    [Fact]
    public async Task GetSettings_DefaultsLastLocationToHouse()
    {
        await using var ctx = _db.NewContext();
        var settings = await new UserSettingsService(ctx).GetSettingsAsync(42);
        Assert.Equal("house", settings.LastLocation);
    }

    [Fact]
    public async Task UpdateSettings_PersistsWorldLocationAndRejectsUnknownLocations()
    {
        await SeedUser(1);
        await using var ctx = _db.NewContext();
        var service = new UserSettingsService(ctx);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastLocation = "world", LastWorldX = 320, LastWorldY = 480 });
        var saved = await service.GetSettingsAsync(1);
        Assert.Equal("world", saved.LastLocation);
        Assert.Equal(320f, saved.LastWorldX);
        Assert.Equal(480f, saved.LastWorldY);

        await service.UpdateSettingsAsync(new UserSettings { UserId = 1, LastLocation = "moon" });
        Assert.Equal("house", (await service.GetSettingsAsync(1)).LastLocation);
    }
}
