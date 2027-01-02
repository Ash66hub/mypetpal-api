using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using mypetpal.Auth;
using mypetpal.Controllers;
using mypetpal.Hubs;
using mypetpal.Models;
using mypetpal.Services;

namespace mypetpal.Tests;

public class MiniGameExperienceTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly Mock<IClientProxy> _game = new();

    public void Dispose() => _db.Dispose();

    private async Task SeedUser(long experience)
    {
        await using var ctx = _db.NewContext();
        ctx.Users.Add(new User { UserId = 1, Id = "u", Username = "u", Email = "u@example.com", TotalExperience = experience });
        await ctx.SaveChangesAsync();
    }

    private async Task<IActionResult> Finish(long score, long userId = 1)
    {
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group("1")).Returns(_game.Object);
        var gameHub = new Mock<IHubContext<GameHub>>();
        gameHub.Setup(h => h.Clients).Returns(clients.Object);

        await using var ctx = _db.NewContext();
        var service = new ExperienceService(ctx, Mock.Of<IHubContext<SocialHub>>(), gameHub.Object, NullLogger<ExperienceService>.Instance);
        var controller = new MiniGameScoresController(ctx, service, new MiniGameExperienceLimit(ctx), NullLogger<MiniGameScoresController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(TokenService.UserIdClaim, "1")], "test"))
                }
            }
        };
        return await controller.AwardSaveTheJunkExperience(userId, new HighScoreRequest { Score = score });
    }

    private async Task<long> TotalExperience()
    {
        await using var ctx = _db.NewContext();
        return (await ctx.Users.FindAsync(1L))!.TotalExperience;
    }

    private void VerifySent(string message, Times times) =>
        _game.Verify(g => g.SendCoreAsync(message, It.IsAny<object?[]>(), It.IsAny<CancellationToken>()), times);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(566, 10)]
    [InlineData(1_000_000, MiniGameScoresController.MaxExperiencePerRound)]
    public void ExperienceDependsOnTheScore(long score, int expected) =>
        Assert.Equal(expected, MiniGameScoresController.ExperienceFor(score));

    [Fact]
    public async Task EveryRoundAddsUp()
    {
        await SeedUser(30);
        Assert.IsType<OkObjectResult>(await Finish(500));
        Assert.IsType<OkObjectResult>(await Finish(250));
        Assert.Equal(44, await TotalExperience());
        VerifySent("ExperienceUpdated", Times.Exactly(2));
        VerifySent("LeveledUp", Times.Never());
    }

    [Fact]
    public async Task LimitsEachPlayerSeparatelyAndResetsAfterAnHour()
    {
        var start = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await using (var ctx = _db.NewContext())
        {
            var limit = new MiniGameExperienceLimit(ctx);
            Assert.Equal(MiniGameExperienceLimit.MaxPerHour - 5,
                await limit.TakeAsync(1, MiniGameExperienceLimit.MaxPerHour - 5, start));
            Assert.Equal(5, await limit.TakeAsync(1, 10, start.AddMinutes(10)));
            Assert.Equal(0, await limit.TakeAsync(1, 10, start.AddMinutes(20)));
            Assert.Equal(10, await limit.TakeAsync(2, 10, start.AddMinutes(20)));
        }

        // New DbContext simulates an app restart / another instance.
        await using (var ctx = _db.NewContext())
        {
            var limit = new MiniGameExperienceLimit(ctx);
            Assert.Equal(0, await limit.TakeAsync(1, 10, start.AddMinutes(59)));
            Assert.Equal(10, await limit.TakeAsync(1, 10, start.AddHours(1)));
        }
    }

    [Fact]
    public async Task TellsTheGameAboutANewLevel()
    {
        await SeedUser(95);
        await Finish(500);
        VerifySent("LeveledUp", Times.Once());
    }

    [Fact]
    public async Task RefusesOtherPlayersAndImpossibleScores()
    {
        await SeedUser(0);
        Assert.IsType<ForbidResult>(await Finish(500, userId: 2));
        Assert.IsType<BadRequestObjectResult>(await Finish(-1));
        Assert.IsType<BadRequestObjectResult>(await Finish(MiniGameScoresController.MaxSaveTheJunkScore + 1));
        Assert.Equal(0, await TotalExperience());
    }
}
