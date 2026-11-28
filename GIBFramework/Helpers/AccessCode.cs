using System.Security.Cryptography;
using System.Text;

namespace GIBFramework.Helpers;

public static class AccessCode
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const int RawLength = 8;

    public static string New()
    {
        Span<char> chars = stackalloc char[RawLength];
        for (var i = 0; i < RawLength; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return Format(chars);
    }

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        Span<char> buffer = stackalloc char[RawLength];
        var len = 0;
        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            var upper = char.ToUpperInvariant(ch);
            if (!char.IsAsciiLetterOrDigit(upper) || len >= RawLength)
            {
                return null;
            }

            buffer[len++] = upper;
        }

        return len == RawLength ? Format(buffer) : null;
    }

    public static bool Matches(string? expected, string? supplied)
    {
        var a = Normalize(expected);
        var b = Normalize(supplied);
        if (a is null || b is null)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(a),
            Encoding.ASCII.GetBytes(b));
    }

    public static string DeriveLegacy(string signingKey, Guid tenantId, Guid invoiceId)
    {
        var key = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(signingKey) ? "gibframework-legacy-access-code" : signingKey);
        var message = Encoding.UTF8.GetBytes($"{tenantId:N}:{invoiceId:N}:access");
        Span<byte> mac = stackalloc byte[32];
        HMACSHA256.HashData(key, message, mac);
        Span<char> chars = stackalloc char[RawLength];
        for (var i = 0; i < RawLength; i++)
        {
            var word = (uint)((mac[i * 2] << 8) | mac[i * 2 + 1]);
            chars[i] = Alphabet[(int)(word % Alphabet.Length)];
        }

        return Format(chars);
    }

    private static string Format(ReadOnlySpan<char> raw8) =>
        $"{raw8[..4]}-{raw8[4..]}";
}
