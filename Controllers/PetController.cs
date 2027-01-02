using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using mypetpal.Auth;
using mypetpal.Hubs;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Authorize]
    [ApiController]
    [Route("[controller]")]
    public class PetsController : ControllerBase
    {
        private readonly IPetService _petService;
        private readonly IUserService _userService;
        private readonly IHubContext<SocialHub> _hubContext;
        private readonly ILogger<PetsController> _logger;

        public PetsController(
            IPetService petService,
            IUserService userService,
            IHubContext<SocialHub> hubContext,
            ILogger<PetsController> logger)
        {
            _petService = petService;
            _userService = userService;
            _hubContext = hubContext;
            _logger = logger;
        }

        // POST: /Pets 
        [HttpPost]
        public async Task<IActionResult> CreatePet(
            [FromBody] PetAttributes petAttributes,
            [FromQuery] long? userId,
            [FromQuery] string? id)
        {
            try
            {
                var resolvedUserId = await ResolveUserId(userId, id);
                if (resolvedUserId == null)
                {
                    return BadRequest("Provide either userId or id.");
                }

                if (!User.IsUser(resolvedUserId.Value)) return Forbid();

                var newPet = await _petService.CreatePetAsync(petAttributes, resolvedUserId.Value);
                _logger.LogInformation(
                    "Pet created: UserId={UserId}, PetId={PetId}, PetName={PetName}, PetType={PetType}",
                    resolvedUserId.Value,
                    newPet.PetId,
                    newPet.PetName,
                    newPet.PetType);
                return CreatedAtAction(nameof(GetPetById), new { petId = newPet.PetId }, newPet);
            }
            catch (ArgumentException ex)
            {
                _logger.LogWarning("Pet creation rejected: {Reason}", ex.Message);
                return BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Pet creation failed unexpectedly for UserId={UserId}", userId);
                return StatusCode(500, "Unable to create pet right now.");
            }
        }

        // GET: /Pets?userId={userId}
        [HttpGet]
        public async Task<IActionResult> GetAllPets([FromQuery] long? userId, [FromQuery] string? id)
        {
            var resolvedUserId = await ResolveUserId(userId, id);
            if (resolvedUserId == null)
            {
                return BadRequest("Provide either userId or id.");
            }

            var pets = await _petService.GetAllPetsAsync(resolvedUserId.Value);
            return Ok(pets);
        }

        // GET: /Pets/{petId}
        [HttpGet("{petId}")]
        public async Task<IActionResult> GetPetById(long petId)
        {
            var pet = await _petService.GetPetByIdAsync(petId);
            if (pet == null)
            {
                return NotFound();
            }
            return Ok(pet);
        }

        // GET: /Pets/id/{id}
        [HttpGet("id/{id}")]
        public async Task<IActionResult> GetPetById(string id)
        {
            var pet = await _petService.GetPetByIdAsync(id);
            if (pet == null)
            {
                return NotFound();
            }
            return Ok(pet);
        }

        // PATCH: /Pets/{petId} (Update pet attributes)
        [HttpPatch("{petId}")]
        public async Task<IActionResult> UpdatePet(long petId, [FromBody] PetAttributes updatedPet)
        {
            if (!await CallerOwnsPet(petId)) return Forbid();

            var pet = await _petService.UpdatePetAsync(petId, updatedPet);
            if (pet == null)
            {
                return NotFound();
            }

            return Ok(pet);
        }

        // PUT: /Pets/{petId}/floor2-room
        // PATCH would also overwrite the pet's stats from the request body.
        [HttpPut("{petId}/floor2-room")]
        public async Task<IActionResult> SetFloor2Room(long petId, [FromBody] SetFloor2RoomRequest request)
        {
            if (!await CallerOwnsPet(petId)) return Forbid();

            try
            {
                var pet = await _petService.SetFloor2RoomAsync(petId, request.RoomKey ?? string.Empty);
                if (pet == null)
                {
                    return NotFound();
                }

                var ownerId = User.GetUserId()!.Value.ToString();
                await _hubContext.Clients
                    .Group(SocialHub.RoomGroup(ownerId))
                    .SendAsync("Floor2RoomUpdated", ownerId, pet.Selection?.Floor2RoomKey);

                _logger.LogInformation(
                    "Floor 2 room updated: UserId={UserId}, PetId={PetId}, PetName={PetName}, RoomKey={RoomKey}",
                    ownerId,
                    pet.PetId,
                    pet.PetName,
                    pet.Selection?.Floor2RoomKey);
                return Ok(pet);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ex.Message);
            }
        }

        // DELETE: /Pets/{petId}
        [HttpDelete("{petId}")]
        public async Task<IActionResult> DeletePet(long petId)
        {
            if (!await CallerOwnsPet(petId)) return Forbid();

            var result = await _petService.DeletePetAsync(petId);
            if (!result)
            {
                return NotFound();
            }

            _logger.LogInformation("Pet deleted: UserId={UserId}, PetId={PetId}", User.GetUserId(), petId);
            return NoContent();
        }

        private async Task<bool> CallerOwnsPet(long petId)
        {
            return User.GetUserId() is long callerId && await _petService.IsOwnerAsync(petId, callerId);
        }

        private async Task<long?> ResolveUserId(long? userId, string? id)
        {
            if (userId.HasValue)
            {
                return userId.Value;
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            var user = await _userService.GetUserById(id);
            return user?.UserId;
        }
    }
}
