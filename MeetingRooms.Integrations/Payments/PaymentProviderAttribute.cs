namespace MeetingRooms.Integrations.Payments;

// Marks an IPaymentProvider for automatic registration. The name is the keyed-service key,
// the "Payments:DefaultProvider" value and the {provider} segment of the webhook route.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PaymentProviderAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
