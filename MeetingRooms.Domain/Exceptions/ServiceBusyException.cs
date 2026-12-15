namespace MeetingRooms.Domain.Exceptions;

// A resource stayed locked by other requests for too long; the request can be retried.
public sealed class ServiceBusyException(string message, Exception? innerException = null)
    : Exception(message, innerException);
