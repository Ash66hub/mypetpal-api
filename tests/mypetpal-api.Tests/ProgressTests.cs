using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using mypetpal.Auth;
using mypetpal.Controllers;
using mypetpal.Data.Content;
using mypetpal.Models;
using mypetpal.Services;
using mypetpal.Services.Contracts;

namespace mypetpal.Tests;

public class ProgressTests : IDisposable
{
    private const long Level2Experience = 10;

    // Two small stories sharing an item, so these tests don't depend on the real ones
    private static readonly GameContent Content = new(
        [new("shell", MaxQuantity: 3, IsCollectable: true), new("key")],
        [
            new("cave",
            [
                new("Start"),
                new("HasKey") { Gives = [new("key")] },
                new("Open") { Takes = [new("key"), new("shell", 2)], MinLevel = 2 }
            ]),
            new("reef", [new("Start"), new("Paid") { Takes = [new("shell")] }])
        ]);

    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task SeedUser(long userId = 1, long experience = 0)
    {
        await using var ctx = _db.NewContext();
        ctx.Users.Add(new User
        {
            UserId = userId,
            Id = $"user-{userId}",
            Username = $"user{userId}",
            Email = $"user{userId}@example.com",
            Password = "hash",
            TotalExperience = experience
        });
        await ctx.SaveChangesAsync();
    }

    // A new context each time, like separate requests
    private async Task<GameProgress> Run(
        Func<ProgressService, Task<GameProgress>> action, params IInterceptor[] interceptors)
    {
        await using var ctx = _db.NewContext(interceptors);
        return await action(new ProgressService(ctx, Content));
    }

    private Task<GameProgress> Load(long userId = 1) => Run(s => s.GetAsync(userId));
    private Task<GameProgress> Advance(string story, string step) => Run(s => s.AdvanceStoryAsync(1, story, step));
    private Task<GameProgress> Collect(string item) => Run(s => s.CollectItemAsync(1, item));
    private Task<GameProgress> Jump(string story, string step) => Run(s => s.JumpToStepAsync(1, story, step));

    [Fact]
    public async Task Jump_PlaysTheStepsInBetween_WithoutLevelsOrFinding()
    {
        await SeedUser();

        var progress = await Jump("cave", "Open");

        Assert.Equal("Open", progress.Stories["cave"]);
        // The key was given and used; the shells it took count as found for it
        Assert.Empty(progress.Bag);
    }

    [Fact]
    public async Task Jump_FinishesTheStoriesBefore()
    {
        await SeedUser();

        var progress = await Jump("reef", "Start");

        Assert.Equal("Open", progress.Stories["cave"]);
        Assert.Equal("Start", progress.Stories["reef"]);
    }

    [Fact]
    public async Task Jump_GoesBack_UndoingStepsAndLaterStories()
    {
        await SeedUser(experience: Level2Experience);
        await Advance("cave", "HasKey");
        await Collect("shell");
        await Collect("shell");
        await Advance("cave", "Open");
        await Collect("shell");
        await Advance("reef", "Paid");

        var progress = await Jump("cave", "HasKey");

        Assert.Equal(new Dictionary<string, string> { ["cave"] = "HasKey" }, progress.Stories);
        Assert.Equal(new Dictionary<string, int> { ["key"] = 1 }, progress.Bag);
    }

    [Fact]
    public async Task Jump_RefusesStepsThatDoNotExist()
    {
        await SeedUser();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Jump("cave", "Nowhere"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Jump("moon", "Start"));
    }

    [Fact]
    public async Task Jump_IsOnlyThereInDevelopment_AndOnlyForYourself()
    {
        var service = new Mock<IProgressService>();
        service.Setup(s => s.JumpToStepAsync(1, "cave", "Open")).ReturnsAsync(new GameProgress(new Dictionary<string, string>(), new Dictionary<string, int>()));
        DebugProgressController ControllerIn(string environment)
        {
            var env = new Mock<IWebHostEnvironment>();
            env.Setup(e => e.EnvironmentName).Returns(environment);
            return new DebugProgressController(service.Object, env.Object)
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
        }
        var request = new JumpToStepRequest { StoryId = "cave", StepId = "Open" };

        Assert.IsType<NotFoundResult>((await ControllerIn("Production").JumpToStep(1, request)).Result);
        Assert.IsType<ForbidResult>((await ControllerIn("Development").JumpToStep(2, request)).Result);
        Assert.IsType<OkObjectResult>((await ControllerIn("Development").JumpToStep(1, request)).Result);
    }

    [Fact]
    public async Task NewPlayersHaveNothing()
    {
        var progress = await Load(42);
        Assert.Empty(progress.Stories);
        Assert.Empty(progress.Bag);
    }

    [Fact]
    public async Task Advance_TakesAndGivesItemsOnce()
    {
        await SeedUser(experience: Level2Experience);
        await Collect("shell");
        await Collect("shell");
        await Advance("cave", "HasKey");
        Assert.Equal(1, (await Advance("cave", "HasKey")).Bag["key"]);

        var opened = await Advance("cave", "Open");
        Assert.Equal("Open", opened.Stories["cave"]);
        Assert.Empty(opened.Bag);

        // Late or repeated requests change nothing
        var later = await Advance("cave", "HasKey");
        Assert.Equal("Open", later.Stories["cave"]);
        Assert.Empty(later.Bag);
    }

    [Fact]
    public async Task Advance_CannotSkipSteps()
    {
        await SeedUser(experience: Level2Experience);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Advance("cave", "Open"));
        Assert.Empty((await Load()).Stories);
    }

    [Theory]
    [InlineData(1, Level2Experience)]
    [InlineData(2, Level2Experience - 1)]
    public async Task Advance_ChangesNothingWhenSomethingIsMissing(int shells, long experience)
    {
        await SeedUser(experience: experience);
        for (var i = 0; i < shells; i++) await Collect("shell");
        await Advance("cave", "HasKey");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Advance("cave", "Open"));
        var progress = await Load();
        Assert.Equal("HasKey", progress.Stories["cave"]);
        Assert.Equal(shells, progress.Bag["shell"]);
        Assert.Equal(1, progress.Bag["key"]);
    }

    [Fact]
    public async Task StoriesAreSeparateButShareTheBag()
    {
        await SeedUser();
        await Collect("shell");
        await Advance("cave", "HasKey");
        var progress = await Advance("reef", "Paid");

        Assert.Equal("HasKey", progress.Stories["cave"]);
        Assert.Equal("Paid", progress.Stories["reef"]);
        Assert.Equal(new Dictionary<string, int> { ["key"] = 1 }, progress.Bag);
    }

    [Fact]
    public async Task Collect_StopsWhenFull()
    {
        await SeedUser();
        for (var i = 0; i < 5; i++) await Collect("shell");
        Assert.Equal(3, (await Load()).Bag["shell"]);
    }

    [Fact]
    public async Task RejectsUnknownContentAndPickingUpStoryItems()
    {
        await SeedUser();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Advance("nowhere", "Start"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Advance("cave", "Nothing"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Collect("nothing"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Collect("key"));
    }

    [Fact]
    public async Task Reset_StartsTheLatestStoryAgainAndKeepsTheOneBefore()
    {
        await SeedUser();
        await Collect("shell");
        await Collect("shell");
        await Advance("cave", "HasKey");
        await Advance("reef", "Paid");

        var once = await Run(s => s.ResetLatestStoryAsync(1));
        Assert.Equal(new Dictionary<string, string> { ["cave"] = "HasKey" }, once.Stories);
        // The key is from the cave. The shells were being collected for the reef.
        Assert.Equal(new Dictionary<string, int> { ["key"] = 1 }, once.Bag);

        var twice = await Run(s => s.ResetLatestStoryAsync(1));
        Assert.Empty(twice.Stories);
        Assert.Empty(twice.Bag);
        Assert.Empty((await Run(s => s.ResetLatestStoryAsync(1))).Stories);
    }

    [Fact]
    public async Task Reset_GivesBackWhatAnEarlierStoryGave()
    {
        var content = new GameContent(
            [new("boat"), new("map")],
            [
                new("first", [new("Start"), new("HasBoat") { Gives = [new("boat")] }]),
                new("second", [new("Start"), new("Traded") { Takes = [new("boat")], Gives = [new("map")] }])
            ]);
        await SeedUser();
        await using var ctx = _db.NewContext();
        var service = new ProgressService(ctx, content);
        await service.AdvanceStoryAsync(1, "first", "HasBoat");
        await service.AdvanceStoryAsync(1, "second", "Traded");

        var progress = await service.ResetLatestStoryAsync(1);
        Assert.Equal(new Dictionary<string, int> { ["boat"] = 1 }, progress.Bag);
    }

    [Fact]
    public async Task Collect_CountsARepeatedRequestOnce()
    {
        await SeedUser();
        await Run(s => s.CollectItemAsync(1, "shell", "a"));
        await Run(s => s.CollectItemAsync(1, "shell", "a"));
        Assert.Equal(1, (await Load()).Bag["shell"]);
        await Run(s => s.CollectItemAsync(1, "shell", "b"));
        Assert.Equal(2, (await Load()).Bag["shell"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Collect_CountsARepeatOnceEvenWhileTheFirstIsStillRunning(bool alreadyHasOne)
    {
        await SeedUser();
        if (alreadyHasOne) await Collect("shell");
        var first = new BeforeFirstSave(() => Run(s => s.CollectItemAsync(1, "shell", "a")));
        var progress = await Run(s => s.CollectItemAsync(1, "shell", "a"), first);
        Assert.Equal(alreadyHasOne ? 2 : 1, progress.Bag["shell"]);
    }

    [Fact]
    public async Task Reset_SentTwiceResetsOneStory()
    {
        await SeedUser();
        await Collect("shell");
        await Advance("cave", "HasKey");
        await Advance("reef", "Paid");
        await Run(s => s.ResetLatestStoryAsync(1, "reef"));
        var progress = await Run(s => s.ResetLatestStoryAsync(1, "reef"));
        Assert.Equal(new Dictionary<string, string> { ["cave"] = "HasKey" }, progress.Stories);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SimultaneousFindsAreBothKept(bool alreadyHasOne)
    {
        await SeedUser();
        if (alreadyHasOne) await Collect("shell");

        // Another request gets in between this one reading the bag and saving it
        var other = new BeforeFirstSave(() => Collect("shell"));
        var progress = await Run(s => s.CollectItemAsync(1, "shell"), other);
        Assert.Equal(alreadyHasOne ? 3 : 2, progress.Bag["shell"]);
    }

    [Fact]
    public void ContentIsChecked()
    {
        Assert.Throws<ArgumentException>(() => new GameContent([], [new("empty", [])]));
        Assert.Throws<ArgumentException>(() => new GameContent([], [new("twice", [new("A"), new("A")])]));
        Assert.Throws<ArgumentException>(() =>
            new GameContent([], [new("story", [new("A") { Gives = [new("missing")] }])]));
    }

    [Fact]
    public async Task Controller_MapsErrorsAndForbidsOtherPlayers()
    {
        var service = new Mock<IProgressService>();
        service.Setup(s => s.AdvanceStoryAsync(1, "cave", "Open"))
            .ThrowsAsync(new InvalidOperationException("Not yet."));
        service.Setup(s => s.CollectItemAsync(1, "nothing", null)).ThrowsAsync(new KeyNotFoundException());
        var controller = new ProgressController(
            service.Object,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ProgressController>.Instance)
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

        Assert.IsType<ForbidResult>((await controller.Get(2)).Result);
        Assert.IsType<ForbidResult>((await controller.AdvanceStory(2, "cave", new AdvanceStoryRequest())).Result);
        Assert.IsType<ForbidResult>((await controller.CollectItem(2, "shell", new CollectItemRequest())).Result);
        Assert.IsType<ForbidResult>((await controller.ResetLatestStory(2)).Result);
        var conflict = Assert.IsType<ConflictObjectResult>(
            (await controller.AdvanceStory(1, "cave", new AdvanceStoryRequest { StepId = "Open" })).Result);
        Assert.Equal("Not yet.", conflict.Value);
        Assert.IsType<NotFoundObjectResult>((await controller.CollectItem(1, "nothing", new CollectItemRequest())).Result);
    }

    private sealed class BeforeFirstSave(Func<Task> action) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await action();
            }
            return result;
        }
    }
}

/// <summary>Plays the real stories through, with the items and level each step asks for.</summary>
public class GameCatalogTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task TheMeadowCanBeFinished()
    {
        var content = GameCatalog.Create();
        var story = content.FindStory("meadow")!;
        await using var ctx = _db.NewContext();
        ctx.Users.Add(new User { UserId = 1, Id = "u", Username = "u", Email = "u@example.com", TotalExperience = 100 });
        await ctx.SaveChangesAsync();
        var service = new ProgressService(ctx, content);
        for (var i = 0; i < 25; i++) await service.CollectItemAsync(1, "wood");

        foreach (var step in story.Steps.Skip(1))
        {
            await service.AdvanceStoryAsync(1, story.Id, step.Id);
        }

        var progress = await service.GetAsync(1);
        Assert.Equal("Crossed", progress.Stories["meadow"]);
        Assert.Equal(new[] { "boat", "boat-manual" }, progress.Bag.Keys.Order());
    }

    [Fact]
    public async Task TheBeachCanBeFinished()
    {
        var content = GameCatalog.Create();
        Assert.Equal(new[] { "meadow", "beach" }, content.Stories.Select(s => s.Id));
        var story = content.FindStory("beach")!;
        await using var ctx = _db.NewContext();
        // Level 10, for the lighthouse stairs
        ctx.Users.Add(new User { UserId = 1, Id = "u", Username = "u", Email = "u@example.com", TotalExperience = 500 });
        await ctx.SaveChangesAsync();
        var service = new ProgressService(ctx, content);
        for (var i = 0; i < 5; i++) await service.CollectItemAsync(1, "seashell");
        for (var i = 0; i < 15; i++) await service.CollectItemAsync(1, "driftwood");

        foreach (var step in story.Steps.Skip(1))
        {
            await service.AdvanceStoryAsync(1, story.Id, step.Id);
        }

        var progress = await service.GetAsync(1);
        Assert.Equal("Departed", progress.Stories["beach"]);
        Assert.Equal(
            new[] { "lighthouse-key", "shovel", "tide-chart", "treasure-map" },
            progress.Bag.Keys.Order());
    }

    [Fact]
    public async Task TheLighthouseNeedsLevel10AndTheDriftwood()
    {
        var content = GameCatalog.Create();
        await using var ctx = _db.NewContext();
        ctx.Users.Add(new User { UserId = 1, Id = "u", Username = "u", Email = "u@example.com", TotalExperience = 100 });
        await ctx.SaveChangesAsync();
        var service = new ProgressService(ctx, content);
        await service.JumpToStepAsync(1, "beach", "LensReturned");
        for (var i = 0; i < 15; i++) await service.CollectItemAsync(1, "driftwood");

        var tooLow = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AdvanceStoryAsync(1, "beach", "LighthouseRepaired"));
        Assert.Contains("level 10", tooLow.Message);
    }
}
