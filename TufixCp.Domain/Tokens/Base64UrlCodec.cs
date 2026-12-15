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
        var remainder = (3 - padded.Length % 3) % 3;
        padded += remainder == 2 ? "==" : remainder == 1 ? "=" : "";
        return Convert.FromBase64String(padded); // throws FormatException on bad input
    }
}
