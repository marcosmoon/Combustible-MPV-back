using System.Security.Cryptography;

namespace Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

/// <summary>Random one-time password; Keycloak forces the user to replace it at first login.</summary>
public static class TemporaryPassword
{
    public const int Length = 16;

    // Ambiguous characters (0/O, 1/l/I) are left out so the password can be read aloud or retyped.
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "!@#$%*?-_";
    private const string All = Upper + Lower + Digits + Symbols;

    public static string Generate()
    {
        var characters = new char[Length];
        characters[0] = Pick(Upper);
        characters[1] = Pick(Lower);
        characters[2] = Pick(Digits);
        characters[3] = Pick(Symbols);
        for (var i = 4; i < Length; i++)
        {
            characters[i] = Pick(All);
        }

        RandomNumberGenerator.Shuffle(characters.AsSpan());
        return new string(characters);
    }

    private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}