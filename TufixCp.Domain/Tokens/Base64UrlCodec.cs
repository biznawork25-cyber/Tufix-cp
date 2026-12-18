namespace TufixCp.Domain.Tokens;

/// <summary>
/// RFC 4648 Base64url codec (URL-safe, unpadded). Local implementation because
/// System.Buffers.Text.Base64Url ships only in .NET 9+.
/// </summary>
internal static class Base64UrlCodec
{
    public static string EncodeToString(ReadOnlySpan<byte> bytes)
    {
        var base64 = Convert.ToBase64String(bytes);
        return base64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static byte[] DecodeFromString(string encoded)
    {
        var padded = encoded.Replace('-', '+').Replace('_', '/');
        // Base64 padding brings the length to a multiple of 4: two '=' for remainder 2,
        // one '=' for remainder 3, none for a multiple of 4.
        // NOTE: the switch operand needs explicit parens — a bare `x % 4 switch {...}`
        // parses as `x % (4 switch {...})` (int % string, CS0019).
        padded += ((4 - padded.Length % 4) % 4) switch
        {
            2 => "==",
            1 => "=",
            _ => ""
        };
        return Convert.FromBase64String(padded); // throws FormatException on bad input
    }
}
