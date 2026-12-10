using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Exceptions;
using Microsoft.Extensions.Options;

namespace MeetingRooms.Integrations.Payments;

public sealed class PaymentProviderResolver(IEnumerable<IPaymentProvider> providers, IOptions<PaymentOptions> options)
    : IPaymentProviderResolver
{
    private readonly Dictionary<string, IPaymentProvider> _providers =
        providers.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    // A missing default is a configuration error, not a client error.
    public IPaymentProvider GetDefault()
    {
        var name = options.Value.DefaultProvider;
        if (string.IsNullOrWhiteSpace(name) || !_providers.TryGetValue(name, out var provider))
            throw new InvalidOperationException(
                $"Default payment provider '{name}' is not registered. Check '{PaymentOptions.SectionName}:DefaultProvider'.");

        return provider;
    }

    // Used with a name from the request, so an unknown name is a 404.
    public IPaymentProvider Get(string name) =>
        _providers.TryGetValue(name, out var provider)
            ? provider
            : throw new NotFoundException("Payment provider", name);
}
