namespace MeetingRooms.Domain.Abstractions;

public interface IPaymentProviderResolver
{
    IPaymentProvider GetDefault();

    IPaymentProvider Get(string name);
}
