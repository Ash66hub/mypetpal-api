using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using mypetpal.Auth;
using mypetpal.Hubs;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Controllers
{
    [Route("[controller]")]
    [ApiController]

    public class AuthenticationController : ControllerBase
    {
        private readonly IConfiguration _config;
        private readonly IUserService _userService;
        private readonly IEmailService _emailService;
        private readonly IPasswordResetCodeStore _passwordResetCodeStore;
        private readonly ILogger<AuthenticationController> _logger;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly TokenService _tokenService;
        private readonly HubConnections _hubConnections;

        public AuthenticationController(
            IConfiguration configuration,
            IUserService userService,
            IEmailService emailService,
            IPasswordResetCodeStore passwordResetCodeStore,
            ILogger<AuthenticationController> logger,
            IHttpClientFactory httpClientFactory,
            TokenService tokenService,
            HubConnections hubConnections)
        {
            _config = configuration;
            _userService = userService;
            _emailService = emailService;
            _passwordResetCodeStore = passwordResetCodeStore;
            _logger = logger;
            _httpClientFactory = httpClientFactory;
            _tokenService = tokenService;
            _hubConnections = hubConnections;
        }

        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        [HttpPost]
        public async Task<IActionResult> Login(User user)
        {
            var identifierType = !string.IsNullOrWhiteSpace(user.Email)
                ? "email"
                : !string.IsNullOrWhiteSpace(user.Username) ? "username" : "missing";
            _logger.LogInformation(
                "Login attempt via {IdentifierType} (Username={Username})",
                identifierType,
                identifierType == "username" ? user.Username : "(not-logged)");

            if (identifierType == "missing")
            {
                _logger.LogWarning("Login failed: missing username and email.");
                return Unauthorized();
            }

            if (string.IsNullOrEmpty(user.Password))
            {
                _logger.LogWarning("Login failed via {IdentifierType}: missing password.", identifierType);
                return Unauthorized();
            }

            IActionResult response = Unauthorized();
            var (_user, failureReason) = await AuthenticateUser(user);

            if (_user != null)
            {
                try
                {
                    var token = _tokenService.CreateAccessToken(_user);
                    var refreshToken = GenerateRefreshToken();
                    await _userService.SaveRefreshToken(_user.UserId, refreshToken);

                    _logger.LogInformation(
                        "Login succeeded for UserId={UserId}, Username={Username} via {IdentifierType}",
                        _user.UserId,
                        _user.Username,
                        identifierType);
                    response = Ok(new { token, refreshToken, userId = _user.UserId, id = _user.Id });
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Login failed during token generation for UserId={UserId}, Username={Username}",
                        _user.UserId,
                        _user.Username);
                    response = StatusCode(500, "Internal server error");
                }
            }
            else
            {
                _logger.LogWarning(
                    "Login failed via {IdentifierType} (Username={Username}): reason={Reason}",
                    identifierType,
                    identifierType == "username" ? user.Username : "(not-logged)",
                    failureReason);
            }

            return response;
        }

        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        [HttpPost("refreshToken")]
        public async Task<IActionResult> Refresh([FromBody] RefreshRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.RefreshToken))
            {
                _logger.LogWarning("Refresh token failed: missing request body or token.");
                return BadRequest("Invalid request.");
            }

            if (!long.TryParse(request.UserId, out var userId))
            {
                _logger.LogWarning("Refresh token failed: invalid userId format.");
                return BadRequest("Invalid userId.");
            }

            // Validate refresh token hash and expiry, then rotate
            var user = await _userService.GetUserById(userId);

            if (user == null)
            {
                _logger.LogWarning("Refresh token failed for UserId={UserId}: user not found.", userId);
                return Unauthorized("Invalid refresh token or user");
            }

            if (user.RefreshTokenExpiresAtUtc == null || user.RefreshTokenExpiresAtUtc <= DateTime.UtcNow)
            {
                _logger.LogWarning(
                    "Refresh token failed for UserId={UserId}, Username={Username}: token expired or unset.",
                    user.UserId,
                    user.Username);
                return Unauthorized("Invalid refresh token or user");
            }

            if (!TokenService.IsRefreshTokenValid(user.RefreshToken, request.RefreshToken))
            {
                _logger.LogWarning(
                    "Refresh token failed for UserId={UserId}, Username={Username}: token hash mismatch.",
                    user.UserId,
                    user.Username);
                return Unauthorized("Invalid refresh token or user");
            }

            try
            {
                var newToken = _tokenService.CreateAccessToken(user);
                var newRefreshToken = GenerateRefreshToken();

                await _userService.SaveRefreshToken(user.UserId, newRefreshToken);

                _logger.LogInformation(
                    "Refresh token rotated for UserId={UserId}, Username={Username}",
                    user.UserId,
                    user.Username);
                return Ok(new { token = newToken, refreshToken = newRefreshToken });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Refresh token failed during token rotation for UserId={UserId}, Username={Username}",
                    user.UserId,
                    user.Username);
                return StatusCode(500, "Internal server error");
            }
        }

        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        [HttpPost("google-signin")]
        public async Task<IActionResult> GoogleSignIn([FromBody] SocialSignInRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.AccessToken))
            {
                _logger.LogWarning("Google sign-in failed: missing Supabase access token.");
                return BadRequest("Missing Supabase access token.");
            }

            var supabaseUser = await GetSupabaseUser(request.AccessToken);
            if (supabaseUser == null)
            {
                _logger.LogWarning("Google sign-in failed: Supabase session lookup returned null.");
                return Unauthorized("Invalid or expired Supabase session.");
            }

            if (string.IsNullOrWhiteSpace(supabaseUser.Email))
            {
                _logger.LogWarning(
                    "Google sign-in failed: Supabase user missing email (appProvider={Provider}, identityCount={IdentityCount}).",
                    supabaseUser.AppMetadata?.Provider ?? "(null)",
                    supabaseUser.Identities?.Count ?? 0);
                return Unauthorized("Invalid or expired Supabase session.");
            }

            var email = supabaseUser.Email.Trim();

            // Accept any Supabase user that has a verified Google identity matching this email,
            // even if their account was originally created via email/password (where
            // app_metadata.provider stays "email").
            if (!HasGoogleIdentity(supabaseUser, email))
            {
                var providers = supabaseUser.Identities == null
                    ? "(none)"
                    : string.Join(",", supabaseUser.Identities.Select(i => i.Provider ?? "(null)"));
                _logger.LogWarning(
                    "Google sign-in rejected: no matching Google identity (appProvider={Provider}, identityCount={IdentityCount}, identityProviders={IdentityProviders}).",
                    supabaseUser.AppMetadata?.Provider ?? "(null)",
                    supabaseUser.Identities?.Count ?? 0,
                    providers);
                return Unauthorized("The Google account does not match this email.");
            }

            try
            {
                var user = await _userService.GetUserByEmail(email);
                var isFirstLogin = user == null;

                if (user == null)
                {
                    var preferredUsername = ResolvePreferredUsername(supabaseUser, email);
                    var uniqueUsername = await BuildUniqueUsername(preferredUsername);
                    var randomPassword = GenerateRandomPassword();

                    user = await _userService.CreateNewUser(uniqueUsername, email, randomPassword);
                    _logger.LogInformation(
                        "Google sign-in created new account: UserId={UserId}, Username={Username}",
                        user.UserId,
                        user.Username);
                }

                var metadata = user.GetUserMetadata() ?? new UserMetadata();
                metadata.Provider = "Google";
                metadata.ProviderUserId = supabaseUser.Id;
                metadata.HasLocalPassword = isFirstLogin ? false : (metadata.HasLocalPassword ?? false);
                metadata.LastLogin = DateTime.UtcNow;
                metadata.Metadata_updatedUtc = DateTime.UtcNow;
                if (isFirstLogin && metadata.Metadata_createdUtc == null)
                {
                    metadata.Metadata_createdUtc = DateTime.UtcNow;
                }

                await _userService.UpdateUserMetadata(user.UserId, metadata);

                var token = _tokenService.CreateAccessToken(user);
                var refreshToken = GenerateRefreshToken();
                await _userService.SaveRefreshToken(user.UserId, refreshToken);

                _logger.LogInformation(
                    "Google sign-in succeeded for UserId={UserId}, Username={Username}, IsFirstLogin={IsFirstLogin}",
                    user.UserId,
                    user.Username,
                    isFirstLogin);
                return Ok(new { token, refreshToken, userId = user.UserId, id = user.Id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Google sign-in failed unexpectedly while provisioning or issuing tokens.");
                return StatusCode(500, "Internal server error");
            }
        }
        
        public class RefreshRequest
        {
            public string UserId { get; set; } = string.Empty;
            public string RefreshToken { get; set; } = string.Empty;
        }

        public class SocialSignInRequest
        {
            public string AccessToken { get; set; } = string.Empty;
        }

        [Authorize]
        [HttpPost("change-password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            if (!User.IsUser(request.UserId))
            {
                _logger.LogWarning("ChangePassword forbidden: caller mismatch for target UserId={TargetUserId}.", request.UserId);
                return Forbid();
            }

            if (!IsPasswordValid(request.NewPassword))
            {
                _logger.LogWarning("ChangePassword failed for UserId={UserId}: weak new password.", request.UserId);
                return BadRequest("Password must be at least 12 characters and include both letters and numbers.");
            }

            if (request.OldPassword == request.NewPassword)
            {
                _logger.LogWarning("ChangePassword failed for UserId={UserId}: new password matches old.", request.UserId);
                return BadRequest("New password must be different from your old password.");
            }

            var user = await _userService.GetUserById(request.UserId);
            var metadata = user?.GetUserMetadata();
            var hasLocalPassword = metadata?.HasLocalPassword
                ?? !string.Equals(metadata?.Provider, "Google", StringComparison.OrdinalIgnoreCase);

            if (user == null)
            {
                _logger.LogWarning("ChangePassword failed for UserId={UserId}: user not found.", request.UserId);
                return BadRequest("Invalid credentials.");
            }

            if (!hasLocalPassword)
            {
                _logger.LogWarning(
                    "ChangePassword failed for UserId={UserId}, Username={Username}: no local password set.",
                    user.UserId,
                    user.Username);
                return BadRequest("This account uses Google sign-in. Set a password first.");
            }

            if (!VerifyPassword(request.OldPassword, user.Password))
            {
                _logger.LogWarning(
                    "ChangePassword failed for UserId={UserId}, Username={Username}: incorrect old password.",
                    user.UserId,
                    user.Username);
                return BadRequest("Invalid credentials.");
            }

            await _userService.UpdateUser(
                request.UserId,
                user.Username ?? string.Empty,
                user.Email ?? string.Empty,
                request.NewPassword);

            var session = await ReplaceSessions(user);
            _logger.LogInformation(
                "Password changed and sessions rotated for UserId={UserId}, Username={Username}",
                user.UserId,
                user.Username);
            return Ok(new { message = "Password updated successfully.", session.token, session.refreshToken });
        }

        [Authorize]
        [HttpPost("set-password")]
        public async Task<IActionResult> SetPassword([FromBody] SetPasswordRequest request)
        {
            if (!User.IsUser(request.UserId))
            {
                _logger.LogWarning("SetPassword forbidden: caller mismatch for target UserId={TargetUserId}.", request.UserId);
                return Forbid();
            }

            if (!IsPasswordValid(request.NewPassword))
            {
                _logger.LogWarning("SetPassword failed for UserId={UserId}: weak new password.", request.UserId);
                return BadRequest("Password must be at least 12 characters and include both letters and numbers.");
            }

            var user = await _userService.GetUserById(request.UserId);
            if (user == null)
            {
                _logger.LogWarning("SetPassword failed for UserId={UserId}: user not found.", request.UserId);
                return NotFound("User not found.");
            }

            var metadata = user.GetUserMetadata() ?? new UserMetadata();
            var provider = metadata.Provider;

            if (!string.Equals(provider, "Google", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "SetPassword failed for UserId={UserId}, Username={Username}: non-Google provider ({Provider}).",
                    user.UserId,
                    user.Username,
                    provider ?? "(null)");
                return BadRequest("Set password is only for social login accounts.");
            }

            if (user.HasLocalPassword)
            {
                _logger.LogWarning(
                    "SetPassword failed for UserId={UserId}, Username={Username}: local password already set.",
                    user.UserId,
                    user.Username);
                return BadRequest("This account already has a password. Change it instead.");
            }

            await _userService.UpdateUser(
                request.UserId,
                user.Username ?? string.Empty,
                user.Email ?? string.Empty,
                request.NewPassword);

            metadata.HasLocalPassword = true;
            metadata.Metadata_updatedUtc = DateTime.UtcNow;
            await _userService.UpdateUserMetadata(request.UserId, metadata);

            var session = await ReplaceSessions(user);
            _logger.LogInformation(
                "Local password set and sessions rotated for UserId={UserId}, Username={Username}",
                user.UserId,
                user.Username);
            return Ok(new { message = "Password set successfully.", session.token, session.refreshToken });
        }

        [Authorize]
        [HttpDelete("delete-account/{userId}")]
        public async Task<IActionResult> DeleteAccount(long userId)
        {
            if (!User.IsUser(userId))
            {
                _logger.LogWarning("DeleteAccount forbidden: caller mismatch for target UserId={TargetUserId}.", userId);
                return Forbid();
            }

            var success = await _userService.DeleteUser(userId);
            if (!success)
            {
                _logger.LogWarning("DeleteAccount failed: UserId={UserId} not found.", userId);
                return NotFound("User not found.");
            }
            _hubConnections.DisconnectUser(userId);
            _logger.LogInformation("Account deleted and sessions disconnected for UserId={UserId}", userId);

            return Ok(new { message = "Account deleted successfully." });
        }

        [AllowAnonymous]
        [EnableRateLimiting("password-reset")]
        [HttpPost("forgot-password/request")]
        public async Task<IActionResult> RequestPasswordResetCode([FromBody] ForgotPasswordRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email))
            {
                _logger.LogWarning("Password reset request failed: missing email.");
                return BadRequest("Email is required.");
            }

            var email = request.Email.Trim();
            var user = await _userService.GetUserByEmail(email);

            if (user == null)
            {
                _logger.LogInformation("Password reset requested for unknown account (generic success returned).");
                // Always return success to avoid leaking account existence.
                return Ok(new
                {
                    message = "If an account exists for this email, a reset code has been sent."
                });
            }

            var code = GeneratePasswordResetCode();
            await _passwordResetCodeStore.StoreCodeAsync(email, code, TimeSpan.FromMinutes(15));

            var emailSent = await _emailService.SendPasswordResetCodeAsync(email, code);
            if (!emailSent)
            {
                _logger.LogError(
                    "Password reset email dispatch failed for UserId={UserId}, Username={Username}",
                    user.UserId,
                    user.Username);
                return StatusCode(500, "Unable to send reset email right now. Please try again.");
            }

            _logger.LogInformation(
                "Password reset code issued for UserId={UserId}, Username={Username}",
                user.UserId,
                user.Username);
            return Ok(new
            {
                message = "If an account exists for this email, a reset code has been sent."
            });
        }

        [AllowAnonymous]
        [EnableRateLimiting("password-reset")]
        [HttpPost("forgot-password/reset")]
        public async Task<IActionResult> ResetPasswordWithCode([FromBody] ResetPasswordWithCodeRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Code))
            {
                _logger.LogWarning("Password reset confirm failed: missing email or code.");
                return BadRequest("Email and reset code are required.");
            }

            if (!IsPasswordValid(request.NewPassword))
            {
                _logger.LogWarning("Password reset confirm failed: weak new password.");
                return BadRequest("Password must be at least 12 characters and include both letters and numbers.");
            }

            var email = request.Email.Trim();
            var code = request.Code.Trim();

            var user = await _userService.GetUserByEmail(email);
            if (user == null)
            {
                _logger.LogWarning("Password reset confirm failed: account not found.");
                return BadRequest("Invalid or expired reset code.");
            }

            if (!_passwordResetCodeStore.VerifyCode(email, code))
            {
                _logger.LogWarning(
                    "Password reset confirm failed for UserId={UserId}, Username={Username}: invalid or expired code.",
                    user.UserId,
                    user.Username);
                return BadRequest("Invalid or expired reset code.");
            }

            await _userService.UpdateUser(
                user.UserId,
                user.Username ?? string.Empty,
                user.Email ?? string.Empty,
                request.NewPassword);

            var metadata = user.GetUserMetadata() ?? new UserMetadata();
            metadata.HasLocalPassword = true;
            metadata.Metadata_updatedUtc = DateTime.UtcNow;
            await _userService.UpdateUserMetadata(user.UserId, metadata);

            _passwordResetCodeStore.RemoveCode(email);
            await ReplaceSessions(user);

            _logger.LogInformation(
                "Password reset completed and sessions rotated for UserId={UserId}, Username={Username}",
                user.UserId,
                user.Username);
            return Ok(new { message = "Password reset successful." });
        }

        private async Task<(User? user, string failureReason)> AuthenticateUser(User user)
        {
            if (user.Username != null || user.Email != null)
            {
                User? existingUser = null;

                if (user.Email != null)
                {
                    existingUser = await _userService.GetUserByEmail(user.Email);
                }
                else if (user.Username != null)
                {
                    existingUser = await _userService.GetUserByUsername(user.Username);
                }

                if (existingUser == null)
                {
                    return (null, "user_not_found");
                }

                if (!VerifyPassword(user.Password, existingUser.Password))
                {
                    return (null, "invalid_password");
                }

                return (existingUser, string.Empty);
            }

            return (null, "missing_identifier");
        }

        private static bool VerifyPassword(string inputPassword, string storedPassword)
        {
            return BCrypt.Net.BCrypt.Verify(inputPassword, storedPassword); 
        }

        private static bool IsPasswordValid(string? password)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            {
                return false;
            }

            var hasLetter = password.Any(char.IsLetter);
            var hasDigit = password.Any(char.IsDigit);
            return hasLetter && hasDigit;
        }

        private async Task<(string token, string refreshToken)> ReplaceSessions(User user)
        {
            var refreshToken = GenerateRefreshToken();
            await _userService.SaveRefreshToken(user.UserId, refreshToken);
            _hubConnections.DisconnectUser(user.UserId);

            return (_tokenService.CreateAccessToken(user), refreshToken);
        }

        private static bool HasGoogleIdentity(SupabaseUserResponse supabaseUser, string email)
        {
            return supabaseUser.Identities?.Any(identity =>
                string.Equals(identity.Provider, "google", StringComparison.OrdinalIgnoreCase)
                && string.Equals(GetMetadataValue(identity.IdentityData, "email"), email, StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static string GenerateRefreshToken()
        {
            var randomNumber = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(randomNumber);
                return Convert.ToBase64String(randomNumber);
            }
        }

        private async Task<SupabaseUserResponse?> GetSupabaseUser(string accessToken)
        {
            var supabaseUrl = _config["Supabase:Url"];
            if (string.IsNullOrWhiteSpace(supabaseUrl))
            {
                _logger.LogError("Supabase:Url is not configured.");
                return null;
            }

            var request = new HttpRequestMessage(HttpMethod.Get, $"{supabaseUrl.TrimEnd('/')}/auth/v1/user");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            var anonKey = _config["Supabase:AnonKey"];
            if (!string.IsNullOrWhiteSpace(anonKey))
            {
                request.Headers.Add("apikey", anonKey);
            }

            try
            {
                var client = _httpClientFactory.CreateClient();
                var response = await client.SendAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Supabase user lookup failed with status code: {StatusCode}", response.StatusCode);
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync();
                return await JsonSerializer.DeserializeAsync<SupabaseUserResponse>(stream);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Supabase user lookup request failed (network error).");
                return null;
            }
            catch (TaskCanceledException ex)
            {
                _logger.LogError(ex, "Supabase user lookup timed out.");
                return null;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Supabase user lookup returned invalid JSON.");
                return null;
            }
        }

        private static string ResolvePreferredUsername(SupabaseUserResponse supabaseUser, string email)
        {
            var displayName = GetMetadataValue(supabaseUser.UserMetadata, "name");
            var fullName = GetMetadataValue(supabaseUser.UserMetadata, "full_name");
            var emailPrefix = email.Split('@')[0];

            return NormalizeUsername(displayName ?? fullName ?? emailPrefix);
        }

        private static string? GetMetadataValue(Dictionary<string, JsonElement>? metadata, string key)
        {
            if (metadata == null || !metadata.TryGetValue(key, out var value))
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private async Task<string> BuildUniqueUsername(string preferredUsername)
        {
            var baseUsername = NormalizeUsername(preferredUsername);
            var candidate = baseUsername;
            var suffix = 1;

            while (await _userService.GetUserByUsername(candidate) != null)
            {
                var suffixValue = suffix.ToString();
                var maxBaseLength = Math.Max(1, 30 - suffixValue.Length);
                var trimmedBase = baseUsername.Length > maxBaseLength
                    ? baseUsername[..maxBaseLength]
                    : baseUsername;

                candidate = $"{trimmedBase}{suffixValue}";
                suffix++;
            }

            return candidate;
        }

        private static string NormalizeUsername(string? rawValue)
        {
            var input = string.IsNullOrWhiteSpace(rawValue) ? "petpaluser" : rawValue.Trim();
            var filtered = new string(input
                .Where(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')
                .ToArray());

            if (string.IsNullOrWhiteSpace(filtered))
            {
                filtered = "petpaluser";
            }

            if (filtered.Length > 30)
            {
                filtered = filtered[..30];
            }

            if (filtered.Length < 5)
            {
                filtered = filtered.PadRight(5, '0');
            }

            return filtered;
        }

        private static string GenerateRandomPassword()
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        }

        private static string GeneratePasswordResetCode()
        {
            return RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        }

        public class SupabaseUserResponse
        {
            [JsonPropertyName("id")]
            public string Id { get; set; } = string.Empty;

            [JsonPropertyName("email")]
            public string? Email { get; set; }

            [JsonPropertyName("app_metadata")]
            public SupabaseAppMetadata? AppMetadata { get; set; }

            [JsonPropertyName("user_metadata")]
            public Dictionary<string, JsonElement>? UserMetadata { get; set; }

            [JsonPropertyName("identities")]
            public List<SupabaseIdentity>? Identities { get; set; }
        }

        public class SupabaseIdentity
        {
            [JsonPropertyName("provider")]
            public string? Provider { get; set; }

            [JsonPropertyName("identity_data")]
            public Dictionary<string, JsonElement>? IdentityData { get; set; }
        }

        public class SupabaseAppMetadata
        {
            [JsonPropertyName("provider")]
            public string? Provider { get; set; }
        }
    }
}
