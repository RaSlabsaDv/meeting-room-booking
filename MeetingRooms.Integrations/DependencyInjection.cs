using System.Reflection;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Integrations.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MeetingRooms.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services, IConfiguration configuration)
    {
        var providerNames = AddPaymentProviders(services);

        var defaultProvider = configuration[$"{PaymentOptions.SectionName}:DefaultProvider"];
        if (string.IsNullOrWhiteSpace(defaultProvider))
            throw new InvalidOperationException($"'{PaymentOptions.SectionName}:DefaultProvider' is not configured.");

        if (!providerNames.Contains(defaultProvider))
            throw new InvalidOperationException(
                $"Default payment provider '{defaultProvider}' is unknown. Registered: {string.Join(", ", providerNames)}.");

        services.AddOptions<PaymentOptions>().BindConfiguration(PaymentOptions.SectionName);
        services.AddScoped<IPaymentProviderResolver, PaymentProviderResolver>();

        return services;
    }

    // Registers every [PaymentProvider] class in this assembly as a keyed IPaymentProvider,
    // so a new provider needs only its class and its configuration section.
    private static HashSet<string> AddPaymentProviders(IServiceCollection services)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var providerTypes = typeof(DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IPaymentProvider)));

        foreach (var type in providerTypes)
        {
            var name = type.GetCustomAttribute<PaymentProviderAttribute>()?.Name
                ?? throw new InvalidOperationException($"{type.Name} must be marked with [{nameof(PaymentProviderAttribute)}].");

            if (!names.Add(name))
                throw new InvalidOperationException($"Payment provider name '{name}' is registered twice.");

            services.AddKeyedSingleton(typeof(IPaymentProvider), PaymentProviderResolver.ToKey(name), type);
        }

        return names;
    }
}
