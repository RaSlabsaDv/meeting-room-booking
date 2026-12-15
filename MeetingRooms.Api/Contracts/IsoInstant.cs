using System.Globalization;
using System.Text.RegularExpressions;

namespace MeetingRooms.Api.Contracts;

// A point in time written as ISO 8601 with 'Z' or an explicit offset, for example 2031-03-10T09:00:00Z or
// 2031-03-10T11:00:00+02:00. In a query string '+' must be sent as %2B, or it arrives as a space.
public static partial class IsoInstant
{
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase)]
    private static partial Regex Format();

    // The instant in UTC, or false if the text is not in that format.
    public static bool TryParse(string? text, out DateTimeOffset value)
    {
        value = default;

        if (text is null || !Format().IsMatch(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;

        value = parsed.ToUniversalTime();
        return true;
    }

    public static DateTimeOffset Parse(string text) =>
        TryParse(text, out var value) ? value : throw new FormatException($"'{text}' is not an ISO 8601 instant with an offset.");
}
