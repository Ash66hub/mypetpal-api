using mypetpal.Models;
using mypetpal.Services;

namespace mypetpal.Tests;

public class DecorServiceTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private static DecorInstance Item(string decorId, int floor = 1, float x = 1000, float y = 1000) =>
        new() { DecorId = decorId, Floor = floor, X = x, Y = y, Rotation = "SE" };

    [Fact]
    public async Task Save_PersistsBothFloorsAndStampsUserId()
    {
        await using var ctx = _db.NewContext();
        var service = new DecorService(ctx);

        var ground = Item("f105", floor: 1);
        ground.UserId = 999; // client-supplied userId must be ignored
        var upstairs = Item("p1", floor: 2);

        await service.SaveDecorForUserAsync(1, [ground, upstairs]);

        var saved = await service.GetDecorByUserIdAsync(1);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, d => Assert.Equal(1, d.UserId));
        Assert.Contains(saved, d => d.DecorId == "f105" && d.Floor == 1);
        Assert.Contains(saved, d => d.DecorId == "p1" && d.Floor == 2);
    }

    [Fact]
    public async Task Save_ClampsOutOfRangeFloorsToValidRange()
    {
        await using var ctx = _db.NewContext();
        var service = new DecorService(ctx);

        await service.SaveDecorForUserAsync(1, [
            Item("f5", floor: 0),
            Item("f7", floor: -3),
            Item("p1", floor: 9)
        ]);

        var saved = await service.GetDecorByUserIdAsync(1);
        Assert.Equal(1, saved.Single(d => d.DecorId == "f5").Floor);
        Assert.Equal(1, saved.Single(d => d.DecorId == "f7").Floor);
        Assert.Equal(2, saved.Single(d => d.DecorId == "p1").Floor);
    }

    [Fact]
    public async Task Save_DoesNotTouchOtherUsers()
    {
        await using var ctx = _db.NewContext();
        var service = new DecorService(ctx);

        await service.SaveDecorForUserAsync(2, [Item("f5", floor: 1), Item("p1", floor: 2)]);
        await service.SaveDecorForUserAsync(1, []);

        Assert.Equal(2, (await service.GetDecorByUserIdAsync(2)).Count);
    }

    [Fact]
    public async Task NewDecorInstanceDefaultsToGroundFloor1()
    {
        await using var ctx = _db.NewContext();
        ctx.DecorInstances.Add(new DecorInstance { UserId = 1, DecorId = "f5", Rotation = "SE" });
        await ctx.SaveChangesAsync();

        var saved = Assert.Single(await new DecorService(ctx).GetDecorByUserIdAsync(1));
        Assert.Equal(1, saved.Floor);
    }

    [Fact]
    public async Task Save_PreservesV2AndLegacyRotations_AndDefaultsInvalidOnesToSE()
    {
        await using var ctx = _db.NewContext();
        var service = new DecorService(ctx);

        await service.SaveDecorForUserAsync(1, [
            new DecorInstance { DecorId = "f1", Rotation = "v2:SE" },
            new DecorInstance { DecorId = "f3", Rotation = "v2:SW" },
            new DecorInstance { DecorId = "f5", Rotation = "v2:NW" },
            new DecorInstance { DecorId = "f7", Rotation = "v2:ne" },
            new DecorInstance { DecorId = "f9", Rotation = "SW" },
            new DecorInstance { DecorId = "f11", Rotation = "garbage" }
        ]);

        var saved = (await service.GetDecorByUserIdAsync(1)).ToDictionary(d => d.DecorId, d => d.Rotation);
        Assert.Equal("v2:SE", saved["f1"]);
        Assert.Equal("v2:SW", saved["f3"]);
        Assert.Equal("v2:NW", saved["f5"]);
        Assert.Equal("v2:NE", saved["f7"]);
        Assert.Equal("SW", saved["f9"]);
        Assert.Equal("SE", saved["f11"]);
    }
}
