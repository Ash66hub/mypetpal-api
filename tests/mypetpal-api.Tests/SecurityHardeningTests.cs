using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using mypetpal.Auth;
using mypetpal.Controllers;
using mypetpal.Models;
using mypetpal.Services;
using mypetpal.Services.Contracts;
using Xunit;

namespace mypetpal.Tests;

public class SecurityHardeningTests
{
    [Fact]
    public void RefreshTokenHashing_ValidatesMatchingRawTokenOnly()
    {
        const string raw = "super-secret-refresh-token-value";
        var hash = TokenService.HashRefreshToken(raw);

        Assert.NotEqual(raw, hash);
        Assert.True(TokenService.IsRefreshTokenValid(hash, raw));
        Assert.False(TokenService.IsRefreshTokenValid(hash, "wrong-token"));
        Assert.False(TokenService.IsRefreshTokenValid(null, raw));
        Assert.False(TokenService.IsRefreshTokenValid(hash, string.Empty));
    }

    [Fact]
    public async Task PasswordResetCodeStore_ValidatesAndLocksOutAfterFiveFailures()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new PasswordResetCodeStore(cache);
        await store.StoreCodeAsync("user@example.com", "123456", TimeSpan.FromMinutes(15));

        for (var i = 0; i < 5; i++)
        {
            Assert.False(store.VerifyCode("user@example.com", "000000"));
        }

        // 6th attempt must fail even with the correct code after lockout
        Assert.False(store.VerifyCode("user@example.com", "123456"));
    }

    [Fact]
    public async Task DecorService_RejectsMoreThanMaxDecorInstances()
    {
        using var testDb = new TestDb();
        using var ctx = testDb.NewContext();
        var service = new DecorService(ctx);
        var tooMany = Enumerable.Range(0, DecorService.MaxDecorInstances + 1)
            .Select(_ => new DecorInstance { DecorId = "f11", X = 10, Y = 10, Rotation = "SE", Floor = 1 })
            .ToList();

        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveDecorForUserAsync(1, tooMany));
    }

    [Fact]
    public void DetectImageContentType_AcceptsValidMagicBytesAndRejectsSpoofedFiles()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] webp = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P'];
        byte[] html = "<script>alert(1)</script>"u8.ToArray();

        Assert.Equal("image/jpeg", ProfilePictureStorageService.DetectImageContentType(jpeg));
        Assert.Equal("image/png", ProfilePictureStorageService.DetectImageContentType(png));
        Assert.Equal("image/webp", ProfilePictureStorageService.DetectImageContentType(webp));
        Assert.Null(ProfilePictureStorageService.DetectImageContentType(html));
        Assert.Null(ProfilePictureStorageService.DetectImageContentType([]));
    }

    [Fact]
    public async Task MiniGameScoresController_RejectsNegativeAndOutOfRangeScores()
    {
        using var testDb = new TestDb();
        using var ctx = testDb.NewContext();
        var controller = new MiniGameScoresController(ctx, Mock.Of<IExperienceService>(),
            new MiniGameExperienceLimit(ctx),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MiniGameScoresController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(
                        new System.Security.Claims.ClaimsIdentity(
                            [new System.Security.Claims.Claim(TokenService.UserIdClaim, "1")],
                            "Test"))
                }
            }
        };

        Assert.IsType<BadRequestObjectResult>(
            await controller.UpdateSaveTheJunk(1, new HighScoreRequest { Score = -5 }));
        Assert.IsType<BadRequestObjectResult>(
            await controller.UpdateSaveTheJunk(1, new HighScoreRequest { Score = MiniGameScoresController.MaxSaveTheJunkScore + 1 }));
    }
}
