using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Payments;
using MeetingRooms.Integrations.Payments.Mock;

namespace MeetingRooms.Api.Payments;

public static class MockPaymentEndpoints
{
    // Development only: simulates the user finishing checkout at the mock provider. It signs a notification
    // exactly as the provider would and runs it through the same path as the real webhook.
    public static IEndpointRouteBuilder MapMockPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/payments/mock/{providerPaymentId}/complete", CompleteAsync)
            .WithTags("Payments")
            .Produces(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> CompleteAsync(
        string providerPaymentId,
        string outcome,
        IPaymentProviderResolver providers,
        IPaymentService paymentService,
        CancellationToken ct)
    {
        PaymentNotificationOutcome? parsed = outcome switch
        {
            "succeeded" => PaymentNotificationOutcome.Succeeded,
            "failed" => PaymentNotificationOutcome.Failed,
            _ => null
        };

        if (parsed is null)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(outcome)] = ["Outcome must be 'succeeded' or 'failed'."]
            });

        // Otherwise any signed-in user could pay or fail someone else's booking.
        await paymentService.GetByProviderPaymentIdAsync(MockPaymentProvider.ProviderName, providerPaymentId, ct);

        var provider = (MockPaymentProvider)providers.Get(MockPaymentProvider.ProviderName);
        var (rawBody, signature) = provider.CreateSignedNotification(providerPaymentId, parsed.Value);

        await paymentService.HandleNotificationAsync(
            provider.Name,
            rawBody,
            new Dictionary<string, string> { [MockPaymentProvider.SignatureHeader] = signature },
            ct);

        return Results.Ok();
    }
}
