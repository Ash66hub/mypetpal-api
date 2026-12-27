using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using mypetpal.Models;
using mypetpal.Services;
using static mypetpal.Data.Common.Enums.PetEnums;

namespace mypetpal.Tests;

public class PetServiceFloor2Tests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class CompetingWriter(long petId, Func<int, PetMetadata?> competitorFor) : DbCommandInterceptor
    {
        public int Updates { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("PetAttributes"))
            {
                var competitor = competitorFor(Updates++);
                if (competitor != null)
                {
                    using var write = command.Connection!.CreateCommand();
                    write.CommandText = "UPDATE \"PetAttributes\" SET \"Metadata\" = $m WHERE \"PetId\" = $id";
                    var m = write.CreateParameter();
                    m.ParameterName = "$m";
                    m.Value = System.Text.Json.JsonSerializer.Serialize(competitor);
                    var id = write.CreateParameter();
                    id.ParameterName = "$id";
                    id.Value = petId;
                    write.Parameters.Add(m);
                    write.Parameters.Add(id);
                    write.ExecuteNonQuery();
                }
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private static PetMetadata Metadata(string? floor2 = null, string room = "room1") => new()
    {
        SelectedPetAssetKey = nameof(PetTypes.GoldenRetriever_spritesheet),
        SelectedRoomKey = room,
        Floor2RoomKey = floor2
    };

    private async Task<long> SeedPet(string? floor2 = null)
    {
        await using var ctx = _db.NewContext();
        var pet = new PetAttributes
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            PetName = "Rex",
            PetType = PetTypes.GoldenRetriever_spritesheet,
            Health = 100,
            Happiness = 50
        };
        pet.SetPetMetadata(Metadata(floor2));
        ctx.PetAttributes.Add(pet);
        await ctx.SaveChangesAsync();
        return pet.PetId;
    }

    [Theory]
    [InlineData("")]
    [InlineData("room4")]
    [InlineData("invalid")]
    public async Task SetFloor2Room_RejectsInvalidRoomKey(string roomKey)
    {
        var petId = await SeedPet();
        await using var ctx = _db.NewContext();

        await Assert.ThrowsAsync<ArgumentException>(
            () => new PetService(ctx).SetFloor2RoomAsync(petId, roomKey));
    }

    [Fact]
    public async Task SetFloor2Room_ReturnsNullWhenPetNotFound()
    {
        await using var ctx = _db.NewContext();
        Assert.Null(await new PetService(ctx).SetFloor2RoomAsync(999, "room2"));
    }

    [Fact]
    public async Task SetFloor2Room_CanChangeRoomWhenRebuildingStairs()
    {
        var petId = await SeedPet(floor2: "room1");
        await using var ctx = _db.NewContext();
        var service = new PetService(ctx);

        var updated = await service.SetFloor2RoomAsync(petId, "room3");

        Assert.Equal("room3", updated!.Selection!.Floor2RoomKey);
        Assert.Equal("room3", (await service.GetPetByIdAsync(petId))!.Selection!.Floor2RoomKey);
    }

    [Fact]
    public async Task UpdatePet_PreservesFloor2RoomKey()
    {
        var petId = await SeedPet(floor2: "room2");
        await using var ctx = _db.NewContext();
        var service = new PetService(ctx);

        var updated = await service.UpdatePetAsync(petId, new PetAttributes
        {
            PetName = "Max",
            Happiness = 80,
            Health = 90,
            Xp = 100
        });

        Assert.Equal("room2", updated!.Selection!.Floor2RoomKey);
        Assert.Equal("room2", (await service.GetPetByIdAsync(petId))!.Selection!.Floor2RoomKey);
    }

    [Fact]
    public async Task SetFloor2Room_RetriesOnConcurrentMetadataChange_AndPreservesBoth()
    {
        var petId = await SeedPet();
        var interceptor = new CompetingWriter(petId, n => n == 0 ? Metadata(room: "room3") : null);

        await using var ctx = _db.NewContext(interceptor);
        var pet = await new PetService(ctx).SetFloor2RoomAsync(petId, "room2");

        Assert.Equal("room2", pet!.Selection!.Floor2RoomKey);
        Assert.Equal("room3", pet.Selection.RoomKey);
        Assert.Equal(2, interceptor.Updates);
    }

    [Fact]
    public async Task SetFloor2Room_ThrowsOnConstantContentionWithoutWriting()
    {
        var petId = await SeedPet();
        var interceptor = new CompetingWriter(petId, n => Metadata(room: n % 2 == 0 ? "room3" : "room1"));

        await using var ctx = _db.NewContext(interceptor);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new PetService(ctx).SetFloor2RoomAsync(petId, "room2"));

        await using var verifyCtx = _db.NewContext();
        Assert.Null((await verifyCtx.PetAttributes.FindAsync(petId))!.GetPetMetadata()!.Floor2RoomKey);
        Assert.Equal(3, interceptor.Updates);
    }
}
