namespace MeetingRooms.Domain.Currencies;

// One unit of From costs Rate units of To, as published by Source on Date.
public sealed record ExchangeRate(string From, string To, decimal Rate, DateOnly Date, string Source);
