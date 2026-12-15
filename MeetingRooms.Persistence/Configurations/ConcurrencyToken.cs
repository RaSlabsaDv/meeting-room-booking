namespace MeetingRooms.Persistence.Configurations;

internal static class ConcurrencyToken
{
    // Shadow property mapped by Npgsql to the xmin system column; queries written in SQL must select xmin explicitly.
    public const string PropertyName = "Version";
}
