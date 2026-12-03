using System.Text.RegularExpressions;

namespace AeroZone.Infrastructure.Security;

public sealed class PasswordHasher(int workFactor = 11)
{
    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor);

    public bool NeedsRehash(string hash) => BCrypt.Net.BCrypt.PasswordNeedsRehash(hash, workFactor);

    public bool Verify(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);

    public bool HasValidFormat(string hash) =>
        Regex.IsMatch(hash, @"\A\$2[aby]\$(1[1-9]|2[0-9]|3[01])\$[./A-Za-z0-9]{53}\z", RegexOptions.CultureInvariant);
}
