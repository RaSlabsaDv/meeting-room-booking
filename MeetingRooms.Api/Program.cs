using FluentValidation;
using MeetingRooms.Api.Auth;
using MeetingRooms.Api.Background;
using MeetingRooms.Api.Infrastructure;
using MeetingRooms.Api.Payments;
using MeetingRooms.Domain;
using MeetingRooms.Domain.Abstractions;
using MeetingRooms.Domain.Options;
using MeetingRooms.Integrations;
using MeetingRooms.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddValidatorsFromAssembly(typeof(Program).Assembly);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddJwtAuthentication(builder.Configuration);

builder.Services.AddOptions<BookingOptions>()
    .BindConfiguration(BookingOptions.SectionName)
    .Validate(o => o.PaymentWindow > TimeSpan.Zero, $"'{BookingOptions.SectionName}:PaymentWindow' must be positive.")
    .Validate(
        o => o.ExpirationJobInterval >= BookingOptions.MinExpirationJobInterval
             && o.ExpirationJobInterval <= BookingOptions.MaxExpirationJobInterval,
        $"'{BookingOptions.SectionName}:ExpirationJobInterval' must be between 1 ms and 49 days.")
    .ValidateOnStart();

builder.Services.AddHostedService<ExpirePendingBookingsService>();

builder.Services
    .AddDomain()
    .AddPersistence(builder.Configuration)
    .AddIntegrations(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapMockPaymentEndpoints();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Meeting Rooms API"));
}
else
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program { }
