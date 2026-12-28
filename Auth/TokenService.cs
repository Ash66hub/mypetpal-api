using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using mypetpal.Models;

namespace mypetpal.Auth
{
    public class TokenService
    {
        public const string UserIdClaim = "sub";
        public const string StampClaim = "stamp";

        private readonly IConfiguration _config;
        private readonly byte[] _key;

        public TokenService(IConfiguration config)
        {
            _config = config;
            _key = JwtKey.Read(config);
        }

        public string CreateAccessToken(User user)
        {
            var credentials = new SigningCredentials(new SymmetricSecurityKey(_key), SecurityAlgorithms.HmacSha256);
            var claims = new[]
            {
                new Claim(UserIdClaim, user.UserId.ToString()),
                new Claim(StampClaim, CreateStamp(user.UserId, user.Password)),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            };

            var token = new JwtSecurityToken(_config["Jwt:Issuer"], _config["Jwt:Audience"], claims,
                expires: DateTime.UtcNow.AddMinutes(60),
                signingCredentials: credentials);

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        public bool IsStampValid(long userId, string passwordHash, string? stamp) =>
            stamp != null && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(stamp),
                Encoding.UTF8.GetBytes(CreateStamp(userId, passwordHash)));

        public static string HashRefreshToken(string rawToken) =>
            Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

        public static bool IsRefreshTokenValid(string? storedHash, string rawToken)
        {
            if (string.IsNullOrEmpty(storedHash) || string.IsNullOrEmpty(rawToken))
            {
                return false;
            }

            var expected = Encoding.UTF8.GetBytes(storedHash);
            var actual = Encoding.UTF8.GetBytes(HashRefreshToken(rawToken));
            return expected.Length == actual.Length &&
                   CryptographicOperations.FixedTimeEquals(expected, actual);
        }

        // Changes with the password, so a new password revokes every older access token
        private string CreateStamp(long userId, string passwordHash) =>
            Base64UrlEncoder.Encode(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{userId}:{passwordHash}")));
    }
}
