using MeetingRooms.Domain.Availability;

namespace MeetingRooms.Api.Contracts;

// The names of the sort orders in the API: time, cost and capacityFit.
public static class AvailabilitySortNames
{
    private static readonly Dictionary<string, AvailabilitySort> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["time"] = AvailabilitySort.Time,
        ["cost"] = AvailabilitySort.Cost,
        ["capacityFit"] = AvailabilitySort.CapacityFit
    };

    public static string All => string.Join(", ", ByName.Keys);

    // A missing sort is the default, time.
    public static bool TryParse(string? name, out AvailabilitySort sort)
    {
        sort = AvailabilitySort.Time;
        return name is null || ByName.TryGetValue(name, out sort);
    }

    public static string ToName(AvailabilitySort sort) => ByName.First(p => p.Value == sort).Key;
}
