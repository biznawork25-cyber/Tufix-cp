using System.Text.RegularExpressions;

namespace TufixCp.Services;

/// <summary>
/// Server-side validation helpers enforcing data minimization and format constraints.
/// </summary>
public static class ValidationHelpers
{
    private static readonly Regex UsernameRegex = new(@"^[A-Za-z0-9._-]{3,32}$", RegexOptions.Compiled);
    private static readonly Regex VinSuffixRegex = new(@"^[A-HJ-NPR-Z0-9]{4}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FourCharSuffixRegex = new(@"^[A-Z0-9]{4}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] ValidCategories = [
        "Infotainment", "Gateway", "Instrument Cluster", "Body Control",
        "Telematics", "ADAS", "Lighting", "Powertrain", "Chassis", "Other"
    ];
    private static readonly string[] ValidDocumentTypes = [ "registration", "insurance", "authorization" ];

    public static bool IsValidUsername(string? username)
        => username is not null && UsernameRegex.IsMatch(username.Trim());

    public static bool IsValidPassword(string? password)
        => password is not null && password.Length >= 14 && password.Length <= 128;

    public static bool IsValidVinSuffix(string? vinSuffix)
        => vinSuffix is not null && VinSuffixRegex.IsMatch(vinSuffix.Trim());

    public static bool IsValidFourCharSuffix(string? suffix)
        => suffix is not null && FourCharSuffixRegex.IsMatch(suffix.Trim());

    public static bool IsValidCategory(string? category)
        => category is not null && ValidCategories.Contains(category, StringComparer.OrdinalIgnoreCase);

    public static bool IsValidDocumentType(string? type)
        => type is not null && ValidDocumentTypes.Contains(type, StringComparer.OrdinalIgnoreCase);

    public static bool IsValidYear(int year)
    {
        var currentYear = DateTime.UtcNow.Year;
        return year >= 1950 && year <= currentYear + 2;
    }

    public static bool IsValidTextLength(string? text, int min, int max)
        => text is not null && text.Trim().Length >= min && text.Trim().Length <= max;

    public static string SanitizeText(string? text, int maxLength)
        => text?.Trim()[..Math.Min(text.Trim().Length, maxLength)] ?? "";

    public static string ToUpperSuffix(string? suffix)
        => suffix?.Trim().ToUpperInvariant() ?? "";
}