# Meeting Room Booking API

An ASP.NET Core Web API for booking meeting rooms.

## 1. Overview

- **Rooms.** Authenticated users can list rooms and see a room's daily schedule.
- **Availability search.** Authenticated users can find rooms and start times where a meeting fits, filtered by seats, location and budget, sorted by time, cost or capacity fit, with alternatives when nothing fits; see [section 12](#12-room-availability-search).
- **Bookings with ownership.** Every booking belongs to the user who created it. Only the owner or an admin can view it in full or cancel it.
- **JWT authentication.** Users log in with an email and password and get a bearer token. Every endpoint except login and the payment webhook needs that token.
- **Paid rooms.** A room has an optional hourly price in EUR. A booking in a free room is confirmed at once. A booking in a paid room waits for payment within a payment window.
- **Payments.** Payments go through a provider abstraction. The only implementation is a Mock provider with HMAC-signed webhooks and a development-only endpoint that completes a payment.
- **Currency conversion.** For a paid room the user sends an amount and a currency. The API converts the amount to EUR with live rates from Frankfurter, behind its own abstraction, and requires it to cover the price.
- **Safe under concurrency.** Concurrent requests for the same slot produce exactly one booking, also across several API instances. A per-room lock and a PostgreSQL exclusion constraint guarantee it; see [section 11](#11-concurrency-and-booking-integrity).

Business rules are enforced in the domain layer. Every error is returned as ProblemDetails.

## 2. Architecture

```
MeetingRooms.Api ─────────► MeetingRooms.Domain ◄───────── MeetingRooms.Persistence
       │                            ▲
       │                            └──────────────────── MeetingRooms.Integrations
       └──► Persistence, Integrations  (only to register them in DI)
```

| Project | Responsibility |
|---|---|
| **MeetingRooms.Domain** | Entities (`Room`, `Booking`, `Payment`, `User`) and their invariants, enums, domain exceptions, abstractions (repositories, `IUnitOfWork`, `IRoomLock`, `ICurrentUser`, `IPaymentProvider`, `IPaymentProviderResolver`, `IExchangeRateProvider`), domain services (`BookingService`, `RoomService`, `PaymentService`, `CurrencyConverter`, `RoomAvailabilityService`), the availability algorithms (`Availability/FreeSlotFinder`, `Availability/SlotMerge`), the ownership checks (`Authorization/BookingAccess`) and `BookingOptions`. It references only `Microsoft.Extensions.*` abstractions (DI, Options, Logging), not EF Core or ASP.NET Core. |
| **MeetingRooms.Persistence** | EF Core `AppDbContext` for PostgreSQL, entity configurations, seed data (rooms, users), migrations, the repository implementations, the unit of work and room lock, and the translation of PostgreSQL concurrency errors into domain exceptions. |
| **MeetingRooms.Integrations** | External providers: `MockPaymentProvider` with its `PaymentProviderResolver`, and `FrankfurterExchangeRateProvider`, a typed `HttpClient`. |
| **MeetingRooms.Api** | Controllers, minimal-API mock payment endpoint, DTOs, FluentValidation validators, JWT authentication, `HttpCurrentUser`, the global exception handler, the background expiration job and DI setup. Controllers contain no business rules. |
| **MeetingRooms.UnitTests** | Fast tests of the domain without a database: the slot finder, slot counting and merging, the search service's queries, pricing and room invariants. |
| **MeetingRooms.IntegrationTests** | End-to-end tests against a real PostgreSQL started by Testcontainers. |

**Where business rules live**
- **Invariants live in the entities.** Examples: `Booking.Create` checks the period and calculates the price, `Booking.ConfirmPayment` rejects a late payment, and `Payment.Succeed` and `Payment.Fail` only move a payment out of `Pending`. Properties have private setters, so a status changes only through these methods.
- **Rules that need the database, the current user or an external service live in the domain services.** Examples: the overlap check, the ownership checks, starting a payment and handling a payment notification.
- **The services live in Domain to keep the solution small.** In a larger system they would move to a separate Application layer.

**Why providers are behind abstractions.** Booking and payment logic depends only on `IPaymentProvider` and `IExchangeRateProvider`.
- A provider can be replaced through configuration and DI without changing the business rules.
- Tests replace the exchange-rate provider with a fake, so they never call the real API.
- Provider details stay in Integrations: HTTP calls, signature formats and the provider's error codes.

**Authentication is an API-layer concern.** The domain sees only `ICurrentUser` (`UserId`, `IsAdmin`). `HttpCurrentUser` in the API reads it from the JWT claims. The project uses its own small `User` entity with `PasswordHasher<User>` (PBKDF2, from the ASP.NET Core shared framework) and issues JWTs itself, instead of using ASP.NET Core Identity. The reasons:
- The API needs only login and two roles. Identity would add its own tables, `UserManager`/`SignInManager` and cookie defaults, and none of that is used.
- The `User` table stays under the same EF configuration and seeding as the rest of the model.
- The domain does not depend on Identity types.

## 3. Tech stack

.NET 10, ASP.NET Core (controllers + one minimal-API endpoint), EF Core 10 with Npgsql, PostgreSQL 17, JWT Bearer authentication, FluentValidation, Microsoft.AspNetCore.OpenApi with Swagger UI, `IHttpClientFactory`, xUnit, FluentAssertions, Testcontainers and `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`).

## 4. Prerequisites

- .NET 10 SDK.
- Docker. The tests start PostgreSQL with Testcontainers, so your user must be able to use Docker **without `sudo`**.
- Optional: the EF Core CLI (`dotnet tool install --global dotnet-ef`), needed only to run migrations manually.
- Internet access, but only for currency conversion at runtime. The tests do not call external APIs.

## 5. Setup and run

1. **Start PostgreSQL**

   ```bash
   docker compose up -d
   ```

   This starts PostgreSQL 17 on `localhost:5432` with database, user and password all set to `meetingrooms`. The matching connection string is in `MeetingRooms.Api/appsettings.Development.json`.

2. **Run the API**

   ```bash
   dotnet run --project MeetingRooms.Api
   ```

   The default `http` launch profile listens on `http://localhost:5069` in the Development environment. The `https` profile also listens on `https://localhost:7065`.

   In Development, pending migrations are applied automatically on startup, which also creates the seed rooms and users. To apply them manually:

   ```bash
   dotnet ef database update -p MeetingRooms.Persistence -s MeetingRooms.Api
   ```

3. **Open Swagger UI** at `http://localhost:5069/swagger`. The OpenAPI document is at `/openapi/v1.json`. Swagger UI, the OpenAPI document and the mock payment endpoint exist only in Development.

4. **Log in and authorize**
   1. In Swagger UI, call `POST /api/auth/login` with one of the [test credentials](#6-test-credentials).
   2. Copy `accessToken` from the response.
   3. Click **Authorize** and paste the token without the `Bearer ` prefix. Swagger adds the prefix itself.

   Tokens are valid for 60 minutes (`Jwt:ExpirationMinutes`).

**Configuration keys**

| Key | Where | Default / dev value | Purpose |
|---|---|---|---|
| `ConnectionStrings:Default` | Development | local compose database | PostgreSQL connection |
| `Jwt:Issuer`, `Jwt:Audience` | `appsettings.json` | `MeetingRooms.Api` | Token issuer and audience |
| `Jwt:ExpirationMinutes` | `appsettings.json` | `60` | Token lifetime |
| `Jwt:SigningKey` | Development | dev-only key | HMAC-SHA256 key, at least 32 bytes. The app does not start without it. |
| `Booking:PaymentWindow` | `appsettings.json` | `00:15:00` | Time to pay for a paid booking. Must be positive. |
| `Booking:ExpirationJobEnabled` | `appsettings.json` | `true` | Turns the background expiration job on or off |
| `Booking:ExpirationJobInterval` | `appsettings.json` | `00:01:00` | Time between expiration job runs. Must be between 1 ms and 49 days. |
| `Payments:DefaultProvider` | `appsettings.json` | `Mock` | Payment provider used for new payments. The app does not start if it is missing or unknown. |
| `Payments:Mock:CheckoutBaseUrl` | Development | `http://localhost:5069/mock-checkout` | Base of the mock checkout URL |
| `Payments:Mock:Secret` | Development | dev-only secret | HMAC key for mock webhooks |
| `ExchangeRates:Provider` | `appsettings.json` | `Frankfurter` | Exchange-rate implementation. The app does not start if it is unknown. |
| `ExchangeRates:Frankfurter:BaseUrl` | `appsettings.json` | `https://api.frankfurter.dev/v2/` | Frankfurter API base. Must be an absolute URL. |
| `ExchangeRates:Frankfurter:Timeout` | `appsettings.json` | `00:00:05` | HTTP timeout. Must be positive. |

Outside Development, set the secrets through environment variables or a secret store (for example `Jwt__SigningKey`, `Payments__Mock__Secret`, `ConnectionStrings__Default`).

## 6. Test credentials

Seeded by `MeetingRooms.Persistence/Seed/UserSeed.cs`:

| Id | Email | Password | Role |
|---|---|---|---|
| 1 | `admin@test.com` | `Admin123!` | Admin |
| 2 | `user1@test.com` | `User123!` | User |
| 3 | `user2@test.com` | `User123!` | User |
| 4 | `user3@test.com` | `User123!` | User |
| 5 | `user4@test.com` | `User123!` | User |

Email matching is case-insensitive. Seeded rooms (`RoomSeed.cs`):

| Id | Name | Capacity | Location | Active | Price per hour |
|---|---|---|---|---|---|
| 1 | Room1 | 10 | Floor 1 | yes | free |
| 2 | Room2 | 15 | Floor 1 | yes | 20.00 EUR |
| 3 | Room3 | 30 | Floor 2 | yes | 35.50 EUR |
| 4 | Room4 | 50 | Floor 3 | **no** | free |

## 7. API reference

Access levels:
- **Anonymous:** no token needed.
- **Authenticated:** any valid token.
- **Owner:** the user who created the booking.
- **Owner/Admin:** the owner or any user with the Admin role.

A request without a valid token to a non-anonymous endpoint returns `401` with an empty body.

| Method | Route | Access | Description | Status codes |
|---|---|---|---|---|
| `POST` | `/api/auth/login` | Anonymous | Exchange email and password for a JWT | `200`, `400`, `401` |
| `GET` | `/api/rooms` | Authenticated | List all rooms, with price and `isPaid` | `200`, `401` |
| `GET` | `/api/rooms/availability?from=…&to=…&durationMinutes=…&participants=…` | Authenticated | Find rooms and start times where a meeting fits, optionally by `location` and `maxBudgetEur`, with `sort` and `limit`. See [section 12](#12-room-availability-search). | `200`, `400`, `401` |
| `GET` | `/api/rooms/{roomId}/bookings?date=YYYY-MM-DD` | Authenticated | Confirmed bookings of the room that overlap the UTC day, ordered by start. Reduced fields. | `200`, `400`, `401`, `404` |
| `POST` | `/api/bookings` | Authenticated | Create a booking owned by the current user. Paid rooms need `amount` + `currency`. | `201`, `400`, `401`, `404`, `409`, `503` |
| `GET` | `/api/bookings/{id}` | Owner/Admin | Full booking, including price and conversion data | `200`, `401`, `403`, `404` |
| `POST` | `/api/bookings/{id}/cancel` | Owner/Admin | Cancel a `Confirmed` or `PendingPayment` booking. The row is kept. | `200`, `401`, `403`, `404`, `409`, `503` |
| `POST` | `/api/bookings/{id}/payments` | Owner | Start a payment for a `PendingPayment` booking, or return the existing pending one | `201`, `401`, `403`, `404`, `409`, `503` |
| `POST` | `/api/payments/webhooks/{provider}` | Anonymous (provider signature) | Payment provider notification. The `{provider}` match is case-insensitive, for example `mock`. | `200`, `400`, `404`, `409`, `503` |
| `POST` | `/api/payments/mock/{providerPaymentId}/complete?outcome=succeeded\|failed` | Owner/Admin, **Development only** | Simulate the user finishing mock checkout | `200`, `400`, `401`, `403`, `404`, `409`, `503` |

### Login

```http
POST /api/auth/login
Content-Type: application/json

{ "email": "user1@test.com", "password": "User123!" }
```

`200 OK`:

```json
{
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "expiresAt": "2026-12-11T06:38:56.7975458+00:00"
}
```

A wrong password and an unknown email both return the same `401`. The password check runs against a dummy hash for unknown emails, so the response time does not reveal which emails exist.

The token carries the claims `sub` (user id), `email` and `role` (`User` or `Admin`).

### Create a booking in a free room

```http
POST /api/bookings
Authorization: Bearer <token>
Content-Type: application/json

{
  "roomId": 1,
  "title": "Standup",
  "start": "2031-03-10T09:00:00Z",
  "end": "2031-03-10T10:00:00Z"
}
```

`201 Created`, `Location: /api/bookings/1`:

```json
{
  "id": 1,
  "roomId": 1,
  "userId": 2,
  "title": "Standup",
  "start": "2031-03-10T09:00:00+00:00",
  "end": "2031-03-10T10:00:00+00:00",
  "status": "Confirmed",
  "priceEur": null,
  "paymentExpiresAt": null,
  "cancelledAt": null,
  "originalAmount": null,
  "originalCurrency": null,
  "amountEur": null,
  "exchangeRate": null,
  "exchangeRateDate": null,
  "exchangeRateSource": null
}
```

### Create a booking in a paid room with amount and currency

Room2 costs 20.00 EUR/h, so 1.5 hours cost 30.00 EUR. The user offers 40 USD.

```http
POST /api/bookings
Authorization: Bearer <token>
Content-Type: application/json

{
  "roomId": 2,
  "title": "Planning",
  "start": "2031-03-10T13:00:00Z",
  "end": "2031-03-10T14:30:00Z",
  "amount": 40,
  "currency": "USD"
}
```

`201 Created`, `Location: /api/bookings/2`:

```json
{
  "id": 2,
  "roomId": 2,
  "userId": 2,
  "title": "Planning",
  "start": "2031-03-10T13:00:00+00:00",
  "end": "2031-03-10T14:30:00+00:00",
  "status": "PendingPayment",
  "priceEur": 30.00,
  "paymentExpiresAt": "2026-12-11T05:53:57.4251361+00:00",
  "cancelledAt": null,
  "originalAmount": 40,
  "originalCurrency": "USD",
  "amountEur": 36.80,
  "exchangeRate": 0.92,
  "exchangeRateDate": "2026-12-10",
  "exchangeRateSource": "Frankfurter"
}
```

The rate and its date come from Frankfurter at the time of the request; `0.92` is an example.

### Start a payment

```http
POST /api/bookings/2/payments
Authorization: Bearer <token>
```

`201 Created`:

```json
{
  "paymentId": 1,
  "provider": "Mock",
  "providerPaymentId": "mock_9b01f25990de42b8a039fb309b8afa9e",
  "checkoutUrl": "http://localhost:5069/mock-checkout/mock_9b01f25990de42b8a039fb309b8afa9e",
  "amountEur": 30.00,
  "status": "Pending"
}
```

The payment amount is always the booking's `priceEur`, not the converted `amountEur`. Calling the endpoint again while the payment is `Pending` returns the same payment.

### Webhook

The provider sends the raw JSON body and an HMAC signature header. No JWT is needed.

```bash
BODY='{"providerPaymentId":"mock_9b01f25990de42b8a039fb309b8afa9e","transactionId":"tx_123","status":"succeeded"}'
SIG=$(printf '%s' "$BODY" | openssl dgst -sha256 -hmac "dev-only-mock-webhook-secret" | sed 's/^.* //')

curl -i -X POST http://localhost:5069/api/payments/webhooks/mock \
  -H "Content-Type: application/json" \
  -H "X-Mock-Signature: $SIG" \
  --data "$BODY"
```

The response is `200 OK` with an empty body, both for a processed notification and for a duplicate. After a success, the booking is `Confirmed` and shows up in the room schedule:

```json
[
  {
    "id": 2,
    "roomId": 2,
    "title": "Planning",
    "start": "2031-03-10T13:00:00+00:00",
    "end": "2031-03-10T14:30:00+00:00",
    "status": "Confirmed"
  }
]
```

### Error responses (ProblemDetails)

Overlap, `409 Conflict`, `Content-Type: application/problem+json`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Booking conflict",
  "status": 409,
  "detail": "Room 1 is already booked for part of 2031-03-10T09:30:00.0000000+00:00 – 2031-03-10T10:30:00.0000000+00:00.",
  "traceId": "00-df0d3bc29befb5ff401f31d8bd4ae61f-52827ac8abc6adb2-00"
}
```

Request validation, `400 Bad Request`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Validation failed",
  "status": 400,
  "errors": {
    "Title": ["'Title' must not be empty."],
    "End": ["'End' must be strictly after 'Start'."],
    "Amount": ["'Amount' and 'Currency' must be provided together."]
  },
  "traceId": "00-9c6f37cb64089b47d9e040051a84e961-b60a7d774e19c96e-00"
}
```

Somebody else's booking, `403 Forbidden`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.4",
  "title": "Forbidden",
  "status": 403,
  "detail": "Booking 2 is available only to its owner or an admin.",
  "traceId": "00-ff170d00e15027bc725ac161dd91ee87-16096ad04327b473-00"
}
```

## 8. Booking lifecycle

```
                    create (free room)
   ──────────────────────────────────────────────►  Confirmed ──cancel──► Cancelled (paid: payment → RefundRequired)
                                                       ▲
   create (paid room)                                  │ success webhook, before PaymentExpiresAt
   ──────────────────►  PendingPayment ────────────────┘
                          │  │  │  │
                          │  │  │  └── cancel ──────────────────────────► Cancelled (open payment → Cancelled)
                          │  │  └───── failure webhook ──────────────────► PaymentFailed
                          │  └──────── success webhook at/after
                          │            PaymentExpiresAt ─────────────────► Expired (payment → RefundRequired)
                          └─────────── PaymentExpiresAt passed, stored by
                                       a new booking or the job ─────────► Expired (open payment → Cancelled)
```

| Method on `Booking` | Allowed from | To |
|---|---|---|
| `ConfirmPayment(now)` | `PendingPayment`, and only if `now < PaymentExpiresAt`. Otherwise `PaymentWindowExpiredException` and the status does not change. | `Confirmed` |
| `FailPayment()` | `PendingPayment` | `PaymentFailed` |
| `Expire(now)` | `PendingPayment`, and only if `now >= PaymentExpiresAt` | `Expired` |
| `ExpireBecauseSlotTaken()` | `PendingPayment`. Used if confirming a payment finds the slot taken. | `Expired` |
| `Cancel(now)` | `Confirmed`, `PendingPayment` (sets `CancelledAt`) | `Cancelled` |

Any other transition throws `InvalidBookingStateException` and returns `409`. `PaymentFailed`, `Expired` and `Cancelled` are final.

**Price and payment window.**
- `PriceEur = hours × PricePerHourEur`. Partial hours are charged pro rata, and the result is rounded to cents with `MidpointRounding.AwayFromZero`.
- `PaymentExpiresAt = now + Booking:PaymentWindow`, which is 15 minutes by default.
- A room's `PricePerHourEur` is either null (a free room) or at least 1.00 EUR (`Room.MinPricePerHourEur`). The entity rejects a lower price, and the database check `ck_rooms_price_minimum` enforces the same rule. So every booking in a paid room, even a short one, costs more than 0.00 EUR.

**Which bookings block a slot.** A booking blocks its slot if it is `Confirmed`, or if it is `PendingPayment` with `PaymentExpiresAt > now`. Two bookings overlap when `existing.Start < new.End && new.Start < existing.End`, so back-to-back bookings are allowed. An unpaid booking stops blocking its slot exactly when its window passes.
- **Expiry is stored in two ways.** A new booking for an overlapping interval stores `Expired` on it under the room lock, before its own insert. The background job stores it on the rest.
- **Neither depends on the other.** The job only keeps statuses current; see [section 11](#11-concurrency-and-booking-integrity).

**Late payment.** A success notification that arrives at or after `PaymentExpiresAt` does not confirm the booking. Someone else may already have the slot. The booking moves to `Expired`, the payment becomes `RefundRequired`, and a warning is logged.
- A success for a booking that is no longer `PendingPayment` for another reason (for example `Cancelled`) also marks the payment `RefundRequired`. So does a success for a payment that was `Cancelled` with its booking, or that had already been reported `Failed`.
- A late payment never confirms a booking whose slot was given to someone else.

**Other rules.**
- All times are stored and compared in UTC.
- Inactive rooms cannot be booked (`409`), but their schedule can still be read.
- Bookings in the past are allowed.

## 9. Payments

**Abstraction.** `IPaymentProvider` in Domain has three members:
- `Name`;
- `CreatePaymentAsync(bookingId, amountEur, description)`, which returns a `ProviderPaymentId` and a `CheckoutUrl`;
- `ParseAndVerify(rawBody, headers)`, which returns a `PaymentNotification` or throws `InvalidPaymentSignatureException`.

`IPaymentProviderResolver` has two members:
- `GetDefault()`, used to start payments;
- `Get(name)`, used for webhooks. An unknown name gives `404`.

**Default provider selection.**
- At startup, `AddIntegrations` scans the Integrations assembly for classes that implement `IPaymentProvider` and have a `[PaymentProvider("Name")]` attribute.
- Each one is registered as a keyed singleton. Keys are lower-case, so lookups are case-insensitive.
- `Payments:DefaultProvider` selects the provider used for new payments. Startup fails if the key is missing or names an unregistered provider, or if two providers share a name.

**Adding a provider.**
1. Add a class in `MeetingRooms.Integrations` that implements `IPaymentProvider` and is marked with `[PaymentProvider("Stripe")]`. The name here is an example.
2. Put its settings under `Payments:Stripe`.
3. Optionally, set `Payments:DefaultProvider` to `Stripe`.

Its webhook URL is then `/api/payments/webhooks/stripe`. The booking and payment logic does not change.

**Mock provider (`Mock`).**
- **`CreatePaymentAsync`** returns `ProviderPaymentId = "mock_" + Guid` and `CheckoutUrl = {Payments:Mock:CheckoutBaseUrl}/{providerPaymentId}`. The checkout URL is only illustrative: the API does not serve that page.
- **Webhook body:** `{ "providerPaymentId", "transactionId", "status": "succeeded" | "failed" }`.
- **Signature:** the header `X-Mock-Signature` must be the lower-case hex HMAC-SHA256 of the exact raw body, keyed with `Payments:Mock:Secret`. The comparison uses `CryptographicOperations.FixedTimeEquals`. A missing or wrong signature gives `400`. A correctly signed but malformed body, or an unknown `status`, also gives `400`.

**Webhook behaviour** (`PaymentService.HandleNotificationAsync`). The webhook body is read raw, because the signature covers the exact bytes. Then the service:
1. Resolves the provider. An unknown provider gives `404`.
2. Verifies the signature.
3. Finds the payment by `(Provider, ProviderPaymentId)`. An unknown payment gives `404`.

   The payment is created at the provider before it is saved here. A notification can therefore arrive while starting the payment is still waiting for the room lock. That notification gets `404`, and the payment counts on the provider to retry it; providers retry any non-`2xx` answer.
4. In one transaction, locks the booking's room, then the booking, then the payment, and re-reads both.
5. Applies the outcome:
   - **Success:** the booking becomes `Confirmed` and the payment `Succeeded`. A late success, or a success for a booking that is no longer pending, instead gives `RefundRequired` (see the late-payment rule in section 8).
   - **Failure:** the payment becomes `Failed`. The booking becomes `PaymentFailed` if it is still `PendingPayment`.

The payment and the booking are saved together, so the update is atomic. The full table of outcomes, including notifications for cancelled payments, is in [section 11](#payment-and-cancellation-states).

**Idempotency.**
- **Repeated notifications.** A notification for a settled payment (`Succeeded`, `Failed`, `RefundRequired`) is logged and ignored, and the webhook still returns `200`. The check runs under the room lock, so concurrent duplicates are safe too. A failure that arrives after a success does not change anything. The exceptions are a success for a `Cancelled` or `Failed` payment: money was taken, so the payment moves to `RefundRequired`.
- **One pending payment per booking.** A partial unique index `ux_payments_booking_pending` on `payments ("BookingId") WHERE "Status" = 'Pending'` enforces it.
- **Repeated start.** `StartPayment` returns the existing pending payment, with the same `PaymentId`, `ProviderPaymentId` and `CheckoutUrl`, without calling the provider again.
- **Concurrent starts.** Both requests call the provider outside the lock, then save under the room lock one after the other. The second finds the first one's pending payment and returns it. Its own provider payment is logged as orphaned. The unique index stays as a safety net: if it rejects an insert (PostgreSQL `23505`), the pending payment that won is returned.
- **Unique provider ids.** `(Provider, ProviderPaymentId)` is unique.

**Starting a payment.** All of these must hold:
- the caller is the booking owner (admins are not an exception);
- the booking is `PendingPayment` (otherwise `409`);
- the payment window is still open (otherwise `409 Payment window expired`).

These are checked before the provider is called and again under the room lock before the payment is saved, so a booking cancelled or expired in the meantime gets no payment.

**Development-only mock completion.** `POST /api/payments/mock/{providerPaymentId}/complete?outcome=succeeded|failed`:
- builds and signs a notification exactly as the Mock provider would, and runs it through the same `HandleNotificationAsync` as the real webhook;
- needs a JWT of the booking owner or an admin;
- is mapped only in the Development environment.

## 10. Currency conversion

**Assumption.**
- Room prices are in EUR.
- For a **paid** room the user must send `amount` and `currency` when creating a booking. The API converts the amount to EUR and requires the converted amount to be **≥ `PriceEur`**. Otherwise it returns `400` ("does not cover the price").
- Payment is then made in EUR for exactly `PriceEur`.
- Free rooms ignore `amount` and `currency`, and no rate is fetched.

**Request rules.**
- **Validator:** `amount` and `currency` must be sent together or not at all. `amount` must be > 0, and `currency` must be 3 letters in any case.
- **Domain:** the currency is stored in upper case. A paid booking without them gets `400`.
- **Order of checks:** a quick overlap check runs before the rate is fetched, so a booking for an obviously occupied slot does not call the external API. The rate is fetched outside the booking transaction, and the decisive overlap check runs afterwards under the room lock (see section 11).

**Abstraction and provider.**
- Domain defines `IExchangeRateProvider.GetRateAsync(from, to)`, which returns an `ExchangeRate(From, To, Rate, Date, Source)`.
- The implementation is `FrankfurterExchangeRateProvider`, a typed `HttpClient` that calls `GET {BaseUrl}rate/{from}/{to}` on the Frankfurter API v2 (`https://api.frankfurter.dev/v2/`). The response looks like `{ "date": "2026-12-10", "base": "USD", "quote": "EUR", "rate": 0.91964 }`.

**What is stored on the booking.**

| Field | Column | Meaning |
|---|---|---|
| `OriginalAmount` | `numeric(18,2)` | Amount as sent by the user |
| `OriginalCurrency` | `varchar(3)` | Upper-case currency code |
| `AmountEur` | `numeric(18,2)` | Converted amount |
| `ExchangeRate` | `numeric(18,6)` | Rate actually used |
| `ExchangeRateDate` | `date` | Date the rate is published for |
| `ExchangeRateSource` | `varchar(50)` | `Frankfurter`, or `Identity` for EUR |

**Rounding.**
1. The provider rate is rounded to 6 decimals.
2. `AmountEur` is calculated as `Math.Round(amount × rate, 2)`.

Both steps use `MidpointRounding.AwayFromZero`. The stored values always satisfy `round(OriginalAmount × ExchangeRate, 2) = AmountEur`.

**EUR shortcut.** For `EUR` the converter uses rate `1`, today's date and source `Identity`, without calling the provider.

**Errors.**

| Case | Exception | Status |
|---|---|---|
| Frankfurter answers `404` or `422` (unknown or invalid currency) | `UnsupportedCurrencyException` | `400` |
| Network error, non-success status (for example `5xx`), timeout or unreadable body | `ExchangeRateUnavailableException` | `503`, and no booking is created |

**Replacing the provider.**
1. Implement `IExchangeRateProvider` in Integrations.
2. Add a `case` for it in `AddExchangeRateProvider` (`MeetingRooms.Integrations/DependencyInjection.cs`).
3. Set `ExchangeRates:Provider` to its name.

`BookingService` and `CurrencyConverter` do not change. Tests replace the provider in DI with `FakeExchangeRateProvider`.

## 11. Concurrency and booking integrity

### Guarantees

- **One winner.** Of any number of concurrent requests for the same or overlapping intervals in a room, exactly one succeeds. The others get `409`. This holds across several API instances that share one database, because all coordination happens in PostgreSQL, not in process memory.
- **Rooms are independent.** Requests for different rooms never wait for each other. There is no global lock.
- **Exact expiry.** An unpaid booking frees its slot exactly at `PaymentExpiresAt`, to the microsecond precision of `timestamptz`, however late the background job runs.
- **No double confirmation.** A late payment never creates a second confirmed booking. It is recorded as `RefundRequired` instead.
- **Consistent payment state.** Cancellation, payment start and payment notifications for one booking never interleave. Every booking and its payments end in a consistent pair of statuses.
- **No lock during network calls.** Calls to the exchange-rate and payment providers never run while a room is locked.

### How it works

**Per-room lock.** Every operation that changes a room's schedule runs in one Read Committed transaction (`IUnitOfWork`). That covers creating a booking, cancelling it, starting a payment and handling a payment notification. The transaction starts by locking the room's row (`IRoomLock`):

```sql
SELECT * FROM rooms WHERE "Id" = @roomId FOR NO KEY UPDATE
```

- Requests for the same room queue on this lock; requests for other rooms do not touch it.
- `FOR NO KEY UPDATE` conflicts with itself, but not with the `KEY SHARE` lock that inserting a booking takes on its room for the foreign key.
- Read Committed is enough: every statement after the lock sees everything committed before the lock was granted.
- The current time is read after the lock is acquired, because waiting for it can take long enough to cross a payment deadline.

**Creating a booking.**
1. Validate the request and read the room without a lock.
2. Run a quick overlap check without a lock. An obviously taken slot gets `409` before any exchange-rate call. This check never decides on its own.
3. For a paid room, fetch the exchange rate, outside any transaction.
4. In one transaction: lock the room → re-check that it is active and re-read its price → read the current time → expire overdue bookings in the interval → check for overlaps → insert → commit.

**Lazy expiration.** Under the room lock, step 4 stores `Expired` on every `PendingPayment` booking that overlaps the requested interval and whose `PaymentExpiresAt <= now`. Their `Pending` payments become `Cancelled` in the same statement. This is what frees a slot at the exact deadline: correctness never depends on the background job.

**Exclusion constraint as a safety net.** Migration `AddBookingNoOverlapConstraint` creates the `btree_gist` extension and this constraint:

```sql
ALTER TABLE bookings ADD CONSTRAINT ex_bookings_room_no_overlap
EXCLUDE USING gist ("RoomId" WITH =, tstzrange("Start", "End", '[)') WITH &&)
WHERE ("Status" IN ('Confirmed', 'PendingPayment'));
```

- `'[)'` makes the ranges half-open, so back-to-back bookings are allowed.
- It rejects any second active booking for the same instant, even one written around the application.
- A constraint cannot use `now()`, so a `PendingPayment` booking holds its range until `Expired` is stored. Lazy expiration under the lock stores it before the insert.
- A violation (`23P01`) is reported as `409 Booking conflict`.

**Row locks and lock order.** After the room, an operation locks the booking row, then the booking's payment rows (in `Id` order), each with `FOR NO KEY UPDATE`. They are re-read at that point, so decisions use the current state. The order is the same everywhere: **room → booking → payment**. That keeps the operations from deadlocking each other.

**Optimistic concurrency.** `bookings` and `payments` use PostgreSQL's `xmin` system column as a concurrency token (a shadow property; no column is added). Saving a row that changed since it was read fails, which can only happen if something bypasses the locks:
- API calls answer `409`;
- a payment notification re-reads the payment. If it is already settled, the notification is treated as a duplicate (`200`). Otherwise the provider gets an error and retries.

**External calls outside the lock.**
- **Exchange rate:** fetched before the booking transaction starts.
- **Payment provider:** `StartPayment` creates the provider payment before its transaction. Under the lock it then checks again that the booking is `PendingPayment` and its window is open.
  - If not, it returns the same `409` as the first check and logs the provider payment as orphaned.
  - If a concurrent start saved a payment first, that payment is returned and this one is logged as orphaned.

**Background expiration job.** `ExpirePendingBookingsService` runs every `Booking:ExpirationJobInterval`. Overdue `PendingPayment` bookings become `Expired`, and their `Pending` payments become `Cancelled`. A run works in batches of 500 bookings, one statement each, and continues while a batch comes back full, so no statement holds many row locks.
- It selects the rows with `FOR NO KEY UPDATE SKIP LOCKED`, so it never waits for rows that requests hold. It therefore cannot deadlock with lazy expiration, and a skipped row is handled by a later run.
- It is idempotent and safe on several instances at once.
- It keeps stored statuses current for reads. Slot availability does not depend on it.
- An error is logged and the next run tries again.

### Payment and cancellation states

| Payment status | Meaning | Reached from |
|---|---|---|
| `Pending` | Checkout is open at the provider | Start payment |
| `Succeeded` | Paid; the booking is `Confirmed` | `Pending`, on a success inside the payment window |
| `Failed` | The provider reported a failure; the booking is `PaymentFailed` | `Pending`, on a failure |
| `Cancelled` | The booking was cancelled or expired while checkout was open | `Pending`, on cancellation or expiry |
| `RefundRequired` | Money was taken, but the booking cannot be kept | `Pending`, `Cancelled` or `Failed` on a success that cannot confirm; `Succeeded` when the confirmed booking is cancelled |

How a notification is applied, under the room lock:

| Payment | Notification | Result |
|---|---|---|
| `Pending` | success, booking `PendingPayment`, window open | booking `Confirmed`, payment `Succeeded` |
| `Pending` | success at or after `PaymentExpiresAt` | booking `Expired`, payment `RefundRequired` |
| `Pending` | success, booking already `Cancelled`, `Expired` or `PaymentFailed` | payment `RefundRequired` |
| `Pending` | failure | payment `Failed`; booking `PaymentFailed` if still `PendingPayment` |
| `Cancelled` | success | payment `RefundRequired` |
| `Cancelled` | failure | ignored |
| `Failed` | success | payment `RefundRequired`; the booking stays `PaymentFailed`. Some providers let a failed payment succeed later, for example with another card. |
| `Failed` | failure | ignored (a duplicate) |
| `Succeeded`, `RefundRequired` | any | ignored (a duplicate) |

- **Every handled or ignored notification returns `200`**, so the provider stops retrying.
- **Concurrent notifications for one payment run one after another.** The first one decides and the rest are duplicates. A success and a failure racing each other give `Confirmed` + `Succeeded` if the success is processed first. If the failure is first, they give `PaymentFailed` + `RefundRequired`: the success that follows means money was taken. A booking is never `Confirmed` without a `Succeeded` payment.
- **A slot conflict on confirmation is not the provider's error.** If confirming ever hit the exclusion constraint, the booking would become `Expired`, the payment `RefundRequired`, and the provider would still get `200`.

**Cancellation.**
- The owner-or-admin check runs before the room lock, so other users never hold it. It runs again on the locked row.
- Cancelling a `Confirmed` paid booking moves its `Succeeded` payment to `RefundRequired`.
- Cancelling a `PendingPayment` booking with an open checkout moves that payment to `Cancelled`. If the user pays anyway, the success notification moves it to `RefundRequired`.

### Errors

| Status | Title | When |
|---|---|---|
| `409` | Booking conflict | The interval overlaps an active booking (application check or exclusion constraint), or a concurrent request changed the same booking first (`xmin` check, or a deadlock reported by PostgreSQL) |
| `409` | Invalid booking state, Payment window expired | The operation does not fit the booking's current state, for example starting a payment after the booking was cancelled |
| `503` | Service busy | The room stayed locked by other requests for longer than `lock_timeout`. Every transaction sets `SET LOCAL lock_timeout = '5s'`. The request can be retried. |

### Configuration

| Key | Default | Purpose |
|---|---|---|
| `Booking:PaymentWindow` | `00:15:00` | Time to pay for a paid booking. Must be positive. |
| `Booking:ExpirationJobEnabled` | `true` | Turns the background expiration job on or off. Slot availability does not depend on it. |
| `Booking:ExpirationJobInterval` | `00:01:00` | Time between job runs. Must be between 1 ms and 49 days. |

### How the guarantees are tested

The integration tests run against a real PostgreSQL in Testcontainers, so they exercise the actual locks and constraints.
- **Concurrent requests.** Concurrent requests are released together from a start gate (a `TaskCompletionSource`).
- **Database invariant.** Every concurrency test also checks the database directly: no two active bookings of the room overlap.
- **Unique dates.** Each test uses its own future date.

| Test class | Proves |
|---|---|
| `ConcurrentBookingsApiTests` | 100 concurrent identical requests, and 100 staggered ones that all share one instant, give exactly one `201` and 99 `409`, for a free room and for a paid room with a slow exchange-rate provider. Also: a slot frees exactly at `PaymentExpiresAt` (1 µs earlier is still `409`), with a `FakeTimeProvider`; a room locked past `lock_timeout` gives `503`; the exclusion constraint rejects overlapping rows written around the API. |
| `MultiInstanceBookingTests` | Two API hosts, each with its own DI container and connection pool, on one database: 100 identical and 100 staggered requests split 50/50 between them give exactly one `201`. Both hosts run in the test process, so they share static state; the load script below, run against two real processes, is the cross-process check. |
| `RoomLockTests` | While a request for room A waits for room A's lock (detected through `pg_blocking_pids`, not by timing), a request for room B completes, and room A completes after the lock is released. A non-owner's cancellation gets `403` without waiting for the room lock. |
| `ConcurrentPaymentsApiTests` | 50 concurrent cancel + success-notification pairs end in valid states. A late success after cancellation and rebooking requires a refund and leaves only the new booking active. 20 identical concurrent notifications make exactly one transition. Concurrent success and failure end as `Confirmed` + `Succeeded` or `PaymentFailed` + `RefundRequired`, never a confirmed booking without its payment. Start payment racing cancellation leaves no `Pending` payment. Cancelling a confirmed paid booking requires a refund. |
| `ExpirationJobTests` | With the job on and a `FakeTimeProvider`, an overdue booking is stored as `Expired` and its open payment `Cancelled`, while a booking still inside its window is left alone. |

The job is off in all other tests, so they rely only on lazy expiration.

### Load test script

`scripts/concurrency-test.sh` fires concurrent, identical booking requests at running API instances. It prints the status codes and exits non-zero unless exactly one request got `201`.

1. Start the database:

   ```bash
   docker compose up -d
   ```

2. Start one or two API instances, each in its own terminal:

   ```bash
   dotnet run --project MeetingRooms.Api --urls http://localhost:5001
   dotnet run --project MeetingRooms.Api --urls http://localhost:5002
   ```

   Each instance can open up to 100 connections (Npgsql's default pool size) and keeps them open while idle. The compose database allows 100 connections in total. With two instances, cap each pool so they fit, and so `--check-db` can still connect:

   ```bash
   dotnet run --project MeetingRooms.Api --urls http://localhost:5001 \
     --ConnectionStrings:Default "Host=localhost;Port=5432;Database=meetingrooms;Username=meetingrooms;Password=meetingrooms;Maximum Pool Size=40"
   ```

3. Run the script:

   ```bash
   scripts/concurrency-test.sh --urls http://localhost:5001,http://localhost:5002 --check-db
   ```

   ```
   Booking room 1 for 2041-08-11T22:00:00Z – 2041-08-11T23:00:00Z with 100 concurrent requests to: http://localhost:5001 http://localhost:5002
   Status codes: 201: 1, 409: 99
     http://localhost:5001 -> 201: 1, 409: 49
     http://localhost:5002 -> 409: 50
   OK: exactly one request succeeded.
   Database: 0 overlapping pairs of active bookings in room 1, 1 active booking(s) in the interval.
   ```

Options (also settable through environment variables; see `--help`):

| Option | Default | Meaning |
|---|---|---|
| `--urls` | `http://localhost:5069` (the default `dotnet run` profile) | One or more comma-separated base URLs; requests are spread round-robin |
| `--room` | `1` | Room to book |
| `--start`, `--end` | a random hour between 2040 and 2049 | Interval in UTC, for example `2045-01-10T09:00:00Z` |
| `-n`, `--requests` | `100` | Number of concurrent requests |
| `--email`, `--password` | `user1@test.com` / `User123!` | Seeded user to book as |
| `--amount`, `--currency` | none | Offered amount, required for a paid room, for example `--room 2 --amount 50 --currency EUR` |
| `--check-db` | off | Also query the compose database: no overlapping active bookings in the room, and exactly one in the interval |

The script needs `bash` and `curl`; `--check-db` also needs `docker compose`.

### Limitations

- **Refunds are status-only.** `RefundRequired` marks a payment whose money has to go back, and a warning is logged. No refund is sent to the provider.
- **Orphaned provider payments are only logged.** When a payment start fails after the provider call, for any reason (the booking changed, another start won, a `503` lock timeout), its provider-side payment is not stored. It is logged as a warning with the provider and its payment id, but not voided at the provider.
- **Early notifications rely on provider retries.** A notification for a payment that is not saved yet gets `404`; it is processed when the provider retries it.
- **Connection pools under heavy contention.** Requests waiting for a room lock each hold a database connection. Npgsql's default pool size (100 per instance) and PostgreSQL's default `max_connections` (100) have to be sized together for the number of instances. Otherwise connections run out before `lock_timeout` does.
- **The constraint migration fails on purpose for overlapping data.** Before adding the exclusion constraint, `AddBookingNoOverlapConstraint` stores `Expired` on overdue `PendingPayment` rows. If two active bookings still overlap after that, they are real double bookings and the migration fails. They have to be resolved by hand.
- **Times come from each instance's clock.** Expiry uses the application's `TimeProvider`, read under the room lock. Clock skew between instances only shifts which request wins at a deadline; it cannot create two active bookings, because the stored status is what every instance checks.

## 12. Room availability search

`GET /api/rooms/availability` (authenticated) answers the question "where and when can this meeting take place?". Given a time range, a meeting length and a number of participants, it returns concrete room and start-time pairs where the meeting fits, with the price a booking of that slot would be charged. Optional filters narrow it to a location and a budget. When nothing fits, it suggests close alternatives instead.

Booking stays a separate step: a suggested slot is booked with `POST /api/bookings` as usual.

### Request

```http
GET /api/rooms/availability?from=2027-03-10T09:00:00Z&to=2027-03-10T12:00:00Z&durationMinutes=60&participants=6&location=Floor%201&maxBudgetEur=25&sort=cost&limit=3
Authorization: Bearer <token>
```

| Parameter | Required | Rules |
|---|---|---|
| `from`, `to` | yes | ISO 8601 date and time with `Z` or an explicit offset, for example `2027-03-10T09:00:00Z` or `2027-03-10T11:00:00%2B02:00`. A `+` must be URL-encoded as `%2B`; an unencoded `+` arrives as a space and the value is rejected. A value without an offset is rejected rather than read in the server's time zone. `from` must not be before `2000-01-01T00:00:00Z`; `to` must be after `from` and at most 1 year from now. The range is at most 30 days. |
| `durationMinutes` | yes | 15 to 1440 (24 hours), a multiple of 15, and not longer than the range. |
| `participants` | yes | At least 1. Only rooms with at least this many seats are considered. |
| `location` | no | Exact match, ignoring case and surrounding spaces; at most 200 characters after trimming. A blank value means any location. Rooms without a location never match a given location. |
| `maxBudgetEur` | no | The most the whole meeting may cost, in EUR, inclusive. At least 0. `0` returns free rooms only. |
| `sort` | no | `time` (default), `cost` or `capacityFit`. Case and surrounding spaces are ignored; a blank value means `time`. Anything else is rejected. |
| `limit` | no | 1 to 200, default 50. The maximum number of results returned. |

An invalid request returns `400` with `ValidationProblemDetails`. Its `errors` are keyed by parameter name, for example `"Sort": ["'Sort' must be one of: time, cost, capacityFit."]`. Without a token the endpoint returns `401`.

### How slots are found

- **Rooms.** Only active rooms with enough seats, in the requested location and within the budget.
- **Start times** lie on the 15-minute UTC grid (`:00`, `:15`, `:30`, `:45`). Every real-world UTC offset is a multiple of 15 minutes, so these are local quarter hours too. Within one room, slots start every 15 minutes and may overlap each other; each is a separate option.
- **Half-open intervals.** A slot `[start, start + duration)` fits when it lies inside `[from, to)` and overlaps no blocking booking. A slot may end exactly when a booking starts or when the range ends, and start exactly when a booking ends.
- **No past slots.** If the range has already started, the first slot is the first quarter hour at or after the current time. A range entirely in the past returns no results.
- **The same blocking rule as booking creation.** A booking blocks its room if it is `Confirmed`, or `PendingPayment` with `PaymentExpiresAt` later than now. `Expired`, `Cancelled` and `PaymentFailed` bookings never block. An unpaid booking stops blocking exactly at `PaymentExpiresAt`, whether or not the background job has stored `Expired` yet (see [section 8](#8-booking-lifecycle)).
- **Bookings across midnight.** Search works on continuous time, not calendar days. A booking from 23:00 to 01:00 blocks both the end of one day and the start of the next, and a range may span several days.

### Cost

`costEur` is the full price of the meeting. It uses the same calculation as a booking, `Booking.CalculatePrice`: hours × `PricePerHourEur`, partial hours pro rata, rounded to cents with `MidpointRounding.AwayFromZero`. Booking a suggested slot is charged exactly that amount. A free room costs `0` and has `isPaid: false`.

A paid room costs at least 1.00 EUR per hour (`Room.MinPricePerHourEur`, enforced by the entity and by the database check `ck_rooms_price_minimum`). Even the shortest meeting in a paid room therefore costs more than 0.00 EUR, which is what makes `maxBudgetEur=0` mean "free rooms only".

### Sort orders

Surplus is `capacity - participants`: the number of seats left empty. Every order ends with the room id, so equal keys always come back in the same order.

| `sort` | Order |
|---|---|
| `time` (default) | start, then cost, then surplus, then room id |
| `cost` | cost, then start, then surplus, then room id |
| `capacityFit` | surplus, then start, then cost, then room id |

`capacityFit` puts the room that fits the group most closely first, so large rooms stay free for large groups. A room with exactly as many seats as participants has surplus 0.

### Response

`200 OK` for the request above, with the seeded rooms and no bookings on that day:

```json
{
  "from": "2027-03-10T09:00:00+00:00",
  "to": "2027-03-10T12:00:00+00:00",
  "durationMinutes": 60,
  "participants": 6,
  "sort": "cost",
  "limit": 3,
  "totalCount": 18,
  "hasMore": true,
  "results": [
    {
      "roomId": 1,
      "roomName": "Room1",
      "capacity": 10,
      "location": "Floor 1",
      "start": "2027-03-10T09:00:00+00:00",
      "end": "2027-03-10T10:00:00+00:00",
      "durationMinutes": 60,
      "costEur": 0,
      "isPaid": false
    },
    {
      "roomId": 1,
      "roomName": "Room1",
      "capacity": 10,
      "location": "Floor 1",
      "start": "2027-03-10T09:15:00+00:00",
      "end": "2027-03-10T10:15:00+00:00",
      "durationMinutes": 60,
      "costEur": 0,
      "isPaid": false
    },
    {
      "roomId": 1,
      "roomName": "Room1",
      "capacity": 10,
      "location": "Floor 1",
      "start": "2027-03-10T09:30:00+00:00",
      "end": "2027-03-10T10:30:00+00:00",
      "durationMinutes": 60,
      "costEur": 0,
      "isPaid": false
    }
  ],
  "alternatives": []
}
```

| Field | Meaning |
|---|---|
| `from`, `to` | The requested range, in UTC |
| `sort`, `limit` | The order and limit used, `sort` in its canonical spelling |
| `totalCount` | The number of all matching slots, before `limit` is applied |
| `hasMore` | `true` when `totalCount` is larger than the number of `results` |
| `results` | The first `limit` matching slots in the requested order |
| `alternatives` | Suggestions when nothing matches; otherwise an empty array |

Results contain room data only. Search shows that a slot is taken, including by a booking still waiting for payment, but never by whom or why.

### Alternatives

Alternatives appear **only when there are no results** (`totalCount` is 0), and they are never mixed into `results`. Each one has the same fields as a result plus `reason`:

| `reason` | When it is used | What it offers |
|---|---|---|
| `LaterTime` | Some room matches seats, location and budget, but none is free in the range | Slots in the same rooms that start at or after `to` and end within 7 days after `to`, but never beyond 1 year from now |
| `OverBudget` | `maxBudgetEur` is given | Rooms in the requested location, inside the range, costing more than the budget but at most 20% more (`cost <= maxBudgetEur × 1.2`, inclusive) |
| `OtherLocation` | `location` is given | Rooms in other locations or without a location, inside the range and within the budget |

- **Limits.** At most 3 alternatives per reason, at most 10 in total. Reasons come in the order of the table, and within a reason the selected `sort` applies.
- **Always usable.** Every alternative has enough seats and the requested duration.
- **No duplicates.** A room belongs to at most one reason, and later times lie outside the range.
- **Naming.** Reason names are PascalCase (`LaterTime`), while sort names are camelCase (`capacityFit`).

For example, 12 participants in `Floor 1` for 3 hours with a budget of 50 EUR: Room1 seats only 10, and Room2 costs 60.00 EUR, exactly 20% over the budget. The response is:

```json
{
  "from": "2027-03-10T09:00:00+00:00",
  "to": "2027-03-10T12:00:00+00:00",
  "durationMinutes": 180,
  "participants": 12,
  "sort": "time",
  "limit": 50,
  "totalCount": 0,
  "hasMore": false,
  "results": [],
  "alternatives": [
    {
      "roomId": 2,
      "roomName": "Room2",
      "capacity": 15,
      "location": "Floor 1",
      "start": "2027-03-10T09:00:00+00:00",
      "end": "2027-03-10T12:00:00+00:00",
      "durationMinutes": 180,
      "costEur": 60,
      "isPaid": true,
      "reason": "OverBudget"
    }
  ]
}
```

### Consistency

- **One snapshot.** Both queries of a search run in one `REPEATABLE READ`, read-only transaction (`IUnitOfWork.ExecuteReadOnlyAsync`), so the rooms and their bookings are read at the same moment.
- **No locks.** Search takes no room lock and never blocks a booking, a cancellation or a payment.
- **Advisory results.** A slot can be taken between the search and the booking. Booking it then returns `409 Booking conflict` through the usual locked create path (see [section 11](#11-concurrency-and-booking-integrity)).
- **Same clock.** The current time comes from the application's `TimeProvider`, the same one booking creation uses, so search and booking agree on when an unpaid booking stops blocking.

### Performance

- **A constant number of SQL commands.** Besides beginning and committing its transaction, every search sends the same three commands, however many rooms, bookings or slots there are, and whatever the sort or alternatives:
  1. a statement that makes the transaction read-only;
  2. one `SELECT` of the active rooms with enough seats;
  3. one `SELECT` of the blocking bookings of all rooms that can appear, with the room ids passed as array parameters (`"RoomId" = ANY(@ids)`).
- **Bookings are read only as far as needed.** Rooms that can appear in `results` or as `LaterTime` alternatives are read up to the later-time horizon. Rooms that can only be `OverBudget` or `OtherLocation` alternatives are read only up to `to`, and not at all when the range has passed. When no room matches, nothing is read past `to`.
- **Location and budget are applied in memory.** Rooms that miss them can still be alternatives, and the cost must be the exact amount a booking is charged.
- **Slots are counted, not listed.** Each room's free gaps are computed once. `totalCount` is computed arithmetically per gap, without producing the slots.
- **Only the returned slots are produced.** Each room yields its slots lazily in start order, and a k-way merge (a priority queue holding one slot per room) produces them in the requested order. For `cost` and `capacityFit`, rooms are grouped by cost or surplus and the groups are merged one after another, so a group that is not reached is never read. Taking `limit` results reads at most `limit` slots plus one per room. A 30-day search over hundreds of free rooms therefore does not build or sort hundreds of thousands of slots.

### Search tests

- **Unit tests** (`MeetingRooms.UnitTests`, no database):
  - `FreeSlotFinderTests`: the slot finder;
  - `SlotCountingTests`: counting agrees with listing;
  - `SlotMergeTests`: each order with its tie-breakers;
  - `RoomAvailabilityServiceTests`: the exact rooms and ranges passed to the bookings query.
- **Integration tests** (`RoomAvailabilityApiTests`): run against PostgreSQL. They cover:
  - the acceptance example and the blocking rules;
  - the filters and validation;
  - sorting, limit and alternatives;
  - the constant query count.

  A brute-force check over 20 rooms and 30 days compares every sort with an independent calculation.

See [section 15](#15-tests) for the full list.

## 13. Authorization rules

- **Fallback policy.** Every endpoint requires an authenticated user unless it is explicitly `[AllowAnonymous]`. Only login, the webhook and the dev-only OpenAPI document are anonymous.
- **Booking details** (`GET /api/bookings/{id}`) and **cancellation**: owner or admin, otherwise `403`.
- **Payment data** goes only to the booking owner (start payment) or to the owner or an admin (mock completion).
- **Starting a payment:** owner only. An admin may view and cancel any booking but does not pay for other users.
- **Room list and room schedule** are visible to every authenticated user. The schedule returns a reduced DTO, `ScheduleEntryResponse` (`id`, `roomId`, `title`, `start`, `end`, `status`), with no owner, price, payment or currency data.
- **Single check.** All ownership checks go through `BookingAccess.EnsureOwnerOrAdmin` and `BookingAccess.EnsureOwner` (extension methods on `ICurrentUser` in Domain).
- **403 vs 404.** The booking is loaded first, so an unknown id returns `404` and an existing booking owned by someone else returns `403`. This is a deliberate choice: it tells the client exactly what went wrong. The trade-off is that a user can find out that a booking id exists. Ids are sequential anyway, and nothing about the booking is revealed. Returning `404` for other users' bookings would hide that, if it ever matters.

## 14. Error handling

`DomainExceptionHandler` (an `IExceptionHandler`, with `AddProblemDetails`) maps exceptions to ProblemDetails. Every response includes a `traceId`.

| Exception | Status | Title |
|---|---|---|
| `FluentValidation.ValidationException` | `400` | Validation failed (`ValidationProblemDetails` with `errors`) |
| `DomainValidationException` | `400` | Validation failed |
| `InvalidPaymentSignatureException` | `400` | Invalid payment signature |
| `UnsupportedCurrencyException` | `400` | Unsupported currency |
| `ForbiddenException` | `403` | Forbidden |
| `NotFoundException` | `404` | Resource not found |
| `BookingConflictException` | `409` | Booking conflict. Also raised for an exclusion-constraint violation (`23P01`), an `xmin` concurrency conflict or a deadlock (`40P01`). |
| `PaymentWindowExpiredException` | `409` | Payment window expired |
| `InvalidPaymentStateException` | `409` | Invalid payment state |
| `InvalidBookingStateException` | `409` | Invalid booking state |
| `RoomUnavailableException` | `409` | Room unavailable |
| `ExchangeRateUnavailableException` | `503` | Exchange rate unavailable |
| `ServiceBusyException` | `503` | Service busy. A room lock was not acquired within `lock_timeout` (5 s; PostgreSQL `55P03`). |
| Anything else | `500` | Generic ProblemDetails, without internal details |

A failed login returns `401` from the controller. A missing or invalid token returns `401` from the JWT middleware.

## 15. Tests

```bash
dotnet test
```

The suite has two projects: 86 unit tests in `MeetingRooms.UnitTests` and 135 integration tests in `MeetingRooms.IntegrationTests`. A theory counts once per case.

**Unit tests** run in memory, without Docker. Run them alone with `dotnet test MeetingRooms.UnitTests`.

| Test class | Covers |
|---|---|
| `FreeSlotFinderTests` | The acceptance example, quarter-hour grid, half-open intervals (back-to-back slots, last slot ending exactly at `to`), bookings across midnight, overlapping, touching and unsorted bookings merged, bookings reaching outside the window clipped, `now` inside or after the window, other UTC offsets, invalid durations and windows |
| `SlotCountingTests` | Counting slots per gap and listing them lazily agree with the slot finder: gaps shorter than or exactly as long as the meeting, off-grid gap starts and ends, `now` inside a gap, a 30-day window |
| `SlotMergeTests` | Each sort order with all its tie-breakers, the merge equal to a full sort of 40 random rooms (fixed seed), reading only as far as the caller takes (endless slot streams), later cost groups never read, a room without slots, a single room, no rooms |
| `RoomAvailabilityServiceTests` | With a fake booking repository: the exact rooms and ranges the bookings query receives for a search with results, a search where no room matches, the 1-year cap and a range in the past |
| `BookingPriceTests` | Pro-rata pricing, midpoint rounding, and `Booking.CalculatePrice` giving the same price as a created booking |
| `RoomTests` | The minimum price of 1.00 EUR per hour, free rooms without a price, the shortest booking in the cheapest paid room costing more than 0 |

**Integration tests** need Docker; you do not need `docker compose`.
- Each test class starts its own PostgreSQL 17 container with Testcontainers, raised to `max_connections=300` for the concurrency tests. The exceptions are `MultiInstanceBookingTests` and `RoomLockTests`: they share one container through a collection fixture (`SharedDatabaseFixture`) that runs two API hosts on it. Both hosts run in the test process; `scripts/concurrency-test.sh` checks two separate processes.
- `WebApplicationFactory<Program>` runs the API in Development, so migrations and seed data are applied.
- Each test uses its own future date, so tests do not affect each other. Availability tests also give each test its own random location. Tests whose alternatives look at other locations instead search for 1000 participants, which no other room seats, and deactivate their rooms when they end.
- The background expiration job is off unless a test turns it on.

**No external APIs.**
- **Exchange rates:** the factory replaces `IExchangeRateProvider` with `FakeExchangeRateProvider`, which returns a fixed rate or throws and counts its calls.
- **Payments:** they use the in-process Mock provider. Webhooks are signed by a test helper, `MockWebhook`, which does not reuse the provider code.
- **Time:** time-dependent tests, including the expiration job's timer, replace `TimeProvider` with `FakeTimeProvider`.

| Test class | Covers |
|---|---|
| `AuthApiTests` | Login success, case-insensitive email, wrong password and unknown email (same `401`), empty password `400`, and that the issued token identifies the user |
| `RoomsApiTests` | Room list and schedule need a token (`401`) and are available to a regular user |
| `RoomAvailabilityApiTests` | Availability search. The acceptance example with end, duration and cost; the blocking rules (pending payment exactly until `PaymentExpiresAt`; expired, cancelled and failed bookings never block); no past slots; bookings across midnight. Filters by seats, location (blank, trimmed, rooms without a location), budget (`0` = free rooms only) and active rooms; a suggested slot booked at the suggested cost. Validation of every parameter, including the date bounds and offsets. Each sort with its tie-breakers, case-insensitive and blank `sort`, `limit` with `totalCount` and `hasMore`, and every alternative rule: the 7-day horizon and the 1-year cap, the 20% budget edge, other locations, caps, never too small. A brute-force check of every sort over 20 rooms and 30 days, and the same three SQL commands for every search, with and without alternatives. `401` without a token. |
| `BookingsApiTests` | Create (`201`, Location, appears in schedule), overlap `409`, back-to-back `201`, cancel frees the slot, owner = current user, `401` without a token, ownership on cancel and on `GET` (other user `403`, owner and admin `200`), unknown id `404` |
| `PaidBookingsApiTests` | Free room is confirmed without a price, paid room is `PendingPayment` with price and expiry, an unpaid booking blocks the slot until it expires, schedule shows only `Confirmed`, cancelling a pending booking frees the slot, double cancel `409` |
| `PaymentsApiTests` | Success webhook confirms, failure webhook fails and frees the slot, duplicate success is a no-op, failure after success is ignored, invalid signature `400` with no change, late success → `Expired` + `RefundRequired`, start payment for another user's booking `403`, starting twice returns the same payment, schedule hides owner and financial fields, dev mock completion (other user `403`, owner and admin `200`) |
| `CurrencyConversionApiTests` | USD at a fixed rate is converted and stored, EUR uses rate 1 without calling the provider, rate is rounded to 6 decimals first (including a midpoint case), occupied slot `409` without calling the provider, amount that does not cover the price `400`, missing amount/currency `400`, provider unavailable `503` with no booking created, unsupported currency `400`, free room ignores amount/currency, invalid amount/currency combinations `400` |
| `ConcurrentBookingsApiTests` | 100 concurrent identical or overlapping requests, on a free and on a paid room, give one `201` and 99 `409`; exact expiry at `PaymentExpiresAt`; `503` on lock timeout; the exclusion constraint |
| `MultiInstanceBookingTests` | The same one-winner guarantee with requests split across two API instances on one database |
| `RoomLockTests` | Rooms are locked independently; a non-owner's cancellation gets `403` without waiting for the room lock |
| `ConcurrentPaymentsApiTests` | Concurrent cancellation and notifications, duplicate and conflicting notifications, payment start racing cancellation, refunds on cancellation |
| `ExpirationJobTests` | The background job stores `Expired` on overdue bookings and cancels their open payments |

The concurrency tests are described in more detail in [section 11](#how-the-guarantees-are-tested).

## 16. Assumptions

- Room prices are in EUR. Payment is always in EUR for exactly `PriceEur`.
- The `amount` and `currency` sent with a paid booking are the payer's declared amount. They are only checked to cover the price. Any excess is not charged, refunded or stored as credit.
- Partial hours are charged pro rata.
- All times are UTC. The schedule date is a UTC day, `[date 00:00, date+1 00:00)`.
- Availability search offers start times on the UTC quarter hour. A meeting is offered only if it fits entirely inside the requested range.
- Bookings in the past are allowed.
- Users and the Admin role come only from the seed data.
- An admin can view and cancel any booking but cannot pay for another user's booking.
- A cancelled or failed booking keeps its row. Only the status changes.

## 17. Known limitations

- **Mock provider only.** There is no real payment provider and no checkout page. Refunds are not executed: `RefundRequired` is only a status, plus a warning in the log.
- **Concurrency limits.** Orphaned provider payments are only logged, connection pools need sizing for heavy contention, and the constraint migration fails on purpose if existing data already overlaps. See [section 11](#limitations).
- **Mock settings are checked late.** The Mock provider validates `CheckoutBaseUrl` and `Secret` when it is first resolved, not at startup. Only `Payments:DefaultProvider` is checked at startup. Both settings exist only in `appsettings.Development.json`.
- **Limited user management.** There is no registration, password change, refresh token or token revocation.
- **Dev secrets in the repository.** The JWT signing key, the mock webhook secret and the connection string are in `appsettings.Development.json`. In production they must come from environment variables or a secret store.
- **Rates are not cached.** Frankfurter rates are reference rates, blended across sources by default, and every paid booking in a non-EUR currency makes one HTTP call.
- **Search results are advisory.** They are read without locks, so a suggested slot can be taken before it is booked; the booking then returns `409`. Later-time alternatives start at or after `to`. A meeting that would start inside the range and end after it is offered neither as a result nor as an alternative.
- **No UI.** The API is explored through Swagger UI.
- **Room management.** Rooms cannot be created, changed or activated through the API. `IsActive` and prices come from the seed data.

## 18. AI usage

How an AI coding assistant was used during development, with the prompts, is described in [docs/AI_USAGE.md](docs/AI_USAGE.md).
