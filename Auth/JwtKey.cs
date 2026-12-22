using System.Security.Cryptography;
using System.Text;

namespace mypetpal.Auth
{
    public static class JwtKey
    {
        private const int MinimumBytes = 32;

        // SHA-256 of sample keys from this repository, which must not be used to sign tokens
        private static readonly HashSet<string> SampleKeyHashes = new()
        {
            "55A5ACABDB46F47C3270835CA157B0AA762094868629DFA5E4E04FEC2C26657C",
            "7D2AF4E522124FB68A64C0D38D38643023F6DF5FC5B05034F830D291E41E0837",
            "A0D21A0BF5F2013099A3EEBDE234588E49A63C5FC3C84E42C021C39B49033B22"
        };

        public static byte[] Read(IConfiguration config)
        {
            var key = Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? string.Empty);

            if (key.Length < MinimumBytes || SampleKeyHashes.Contains(Convert.ToHexString(SHA256.HashData(key))))
            {
                throw new InvalidOperationException(
                    "Jwt:Key must be a private random value of at least 32 bytes. "
                    + "Set Jwt__Key in the environment, e.g. to the output of `openssl rand -base64 48`.");
            }

            return key;
        }
    }
}
