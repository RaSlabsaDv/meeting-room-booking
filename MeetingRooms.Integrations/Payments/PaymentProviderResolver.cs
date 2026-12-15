using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Exceptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MeetingRooms.Integrations.Payments;

public sealed class PaymentProviderResolver(IServiceProvider services, IOptions<PaymentOptions> options)
    : IPaymentProviderResolver
{
    // The default is validated at startup by AddIntegrations, so it always resolves.
    public IPaymentProvider GetDefault() =>
        services.GetRequiredKeyedService<IPaymentProvider>(ToKey(options.Value.DefaultProvider));

    // Used with a name from the request (the webhook route), so an unknown name is a 404.
    public IPaymentProvider Get(string name) =>
        services.GetKeyedService<IPaymentProvider>(ToKey(name))
            ?? throw new NotFoundException("Payment provider", name);

    internal static string ToKey(string name) => name.Trim().ToLowerInvariant();
}
