using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Integrations.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRooms.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        services.AddOptions<PaymentOptions>().BindConfiguration(PaymentOptions.SectionName);
        services.AddScoped<IPaymentProviderResolver, PaymentProviderResolver>();

        return services;
    }
}
