using MeetingRooms.Domain.Availability;

namespace MeetingRooms.Api.Contracts;

// The names of the sort orders in the API: time, cost and capacityFit.
public static class AvailabilitySortNames
{
    // In the order they are listed to clients.
    private static readonly string[] Names = ["time", "cost", "capacityFit"];

    private static readonly Dictionary<string, AvailabilitySort> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["time"] = AvailabilitySort.Time,
        ["cost"] = AvailabilitySort.Cost,
        ["capacityFit"] = AvailabilitySort.CapacityFit
    };

    public static string All => string.Join(", ", Names);

    // Surrounding spaces are ignored; a missing or blank sort is the default, time.
    public static bool TryParse(string? name, out AvailabilitySort sort)
    {
        sort = AvailabilitySort.Time;
        return string.IsNullOrWhiteSpace(name) || ByName.TryGetValue(name.Trim(), out sort);
    }

    public static string ToName(AvailabilitySort sort) => ByName.First(p => p.Value == sort).Key;
}
