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
using mypetpal.Services.Contracts;

namespace mypetpal.Tests;

public class ControllerTests
{
    private static (PetsController Controller, Mock<IClientProxy> GroupProxy) CreateController(
        long callerId,
        Mock<IPetService> petService)
    {
        var groupProxy = new Mock<IClientProxy>();
        var hubClients = new Mock<IHubClients>();
        hubClients.Setup(c => c.Group(SocialHub.RoomGroup(callerId.ToString())))
            .Returns(groupProxy.Object);

        var hubContext = new Mock<IHubContext<SocialHub>>();
        hubContext.Setup(h => h.Clients).Returns(hubClients.Object);

        var controller = new PetsController(petService.Object, Mock.Of<IUserService>(), hubContext.Object, NullLogger<PetsController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(TokenService.UserIdClaim, callerId.ToString())],
                        "test"))
                }
            }
        };

        return (controller, groupProxy);
    }

    [Fact]
    public async Task SetFloor2Room_ForbidsNonOwner()
    {
        var petService = new Mock<IPetService>();
        petService.Setup(s => s.IsOwnerAsync(10, 1)).ReturnsAsync(false);
        var (controller, _) = CreateController(1, petService);

        var result = await controller.SetFloor2Room(10, new SetFloor2RoomRequest { RoomKey = "room2" });
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task SetFloor2Room_MapsInvalidArgumentToBadRequest()
    {
        var petService = new Mock<IPetService>();
        petService.Setup(s => s.IsOwnerAsync(10, 1)).ReturnsAsync(true);
        petService.Setup(s => s.SetFloor2RoomAsync(10, "roomX"))
            .ThrowsAsync(new ArgumentException("Invalid room key."));
        var (controller, _) = CreateController(1, petService);

        var result = await controller.SetFloor2Room(10, new SetFloor2RoomRequest { RoomKey = "roomX" });
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task SetFloor2Room_MapsContentionToConflict()
    {
        var petService = new Mock<IPetService>();
        petService.Setup(s => s.IsOwnerAsync(10, 1)).ReturnsAsync(true);
        petService.Setup(s => s.SetFloor2RoomAsync(10, "room2"))
            .ThrowsAsync(new InvalidOperationException("try again"));
        var (controller, _) = CreateController(1, petService);

        var result = await controller.SetFloor2Room(10, new SetFloor2RoomRequest { RoomKey = "room2" });
        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task SetFloor2Room_ReturnsNotFoundWhenMissing()
    {
        var petService = new Mock<IPetService>();
        petService.Setup(s => s.IsOwnerAsync(10, 1)).ReturnsAsync(true);
        petService.Setup(s => s.SetFloor2RoomAsync(10, "room2"))
            .ReturnsAsync((PetAttributes?)null);
        var (controller, _) = CreateController(1, petService);

        var result = await controller.SetFloor2Room(10, new SetFloor2RoomRequest { RoomKey = "room2" });
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task SetFloor2Room_BroadcastsFloor2RoomUpdatedToRoomGroup()
    {
        var pet = new PetAttributes
        {
            PetId = 10,
            Selection = new PetSelection { RoomKey = "room1", Floor2RoomKey = "room3" }
        };
        var petService = new Mock<IPetService>();
        petService.Setup(s => s.IsOwnerAsync(10, 1)).ReturnsAsync(true);
        petService.Setup(s => s.SetFloor2RoomAsync(10, "room3")).ReturnsAsync(pet);
        var (controller, groupProxy) = CreateController(1, petService);

        var result = await controller.SetFloor2Room(10, new SetFloor2RoomRequest { RoomKey = "room3" });

        Assert.IsType<OkObjectResult>(result);
        groupProxy.Verify(p => p.SendCoreAsync(
            "Floor2RoomUpdated",
            It.Is<object?[]>(args => args.Length == 2 && (string?)args[0] == "1" && (string?)args[1] == "room3"),
            default), Times.Once);
    }
}
