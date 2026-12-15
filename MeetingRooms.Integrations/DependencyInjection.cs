using System.Reflection;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Integrations.ExchangeRates;
using MeetingRooms.Integrations.ExchangeRates.Frankfurter;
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

        AddExchangeRateProvider(services, configuration);

        return services;
    }

    // The booking logic depends only on IExchangeRateProvider; "ExchangeRates:Provider" picks the implementation.
    private static void AddExchangeRateProvider(IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration[$"{ExchangeRateOptions.SectionName}:Provider"];

        switch (provider)
        {
            case FrankfurterExchangeRateProvider.ProviderName:
                AddFrankfurter(services, configuration);
                break;
            default:
                throw new InvalidOperationException(
                    $"'{ExchangeRateOptions.SectionName}:Provider' must be '{FrankfurterExchangeRateProvider.ProviderName}', got '{provider}'.");
        }
    }

    private static void AddFrankfurter(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(FrankfurterOptions.SectionName).Get<FrankfurterOptions>();

        if (!Uri.TryCreate(options?.BaseUrl, UriKind.Absolute, out var baseUrl))
            throw new InvalidOperationException($"'{FrankfurterOptions.SectionName}:BaseUrl' must be an absolute URL.");

        if (options.Timeout <= TimeSpan.Zero)
            throw new InvalidOperationException($"'{FrankfurterOptions.SectionName}:Timeout' must be positive.");

        services.AddHttpClient<IExchangeRateProvider, FrankfurterExchangeRateProvider>(client =>
        {
            // A trailing slash keeps the version segment when relative paths are resolved.
            client.BaseAddress = new Uri(baseUrl.AbsoluteUri.TrimEnd('/') + "/");
            client.Timeout = options.Timeout;
        });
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
