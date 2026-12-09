# Meeting Room Booking API

A small ASP.NET Core Web API for booking meeting rooms. It lists rooms, shows a room's daily schedule, creates bookings and cancels them. Booking rules are enforced in the domain layer, and every error is returned as ProblemDetails.

## Architecture

```
MeetingRooms.Api  ──►  MeetingRooms.Domain  ◄──  MeetingRooms.Persistence
        └───────────────────────────────────────────────┘
                  (only for DI registration)
```

| Project | Responsibility |
|---|---|
| **MeetingRooms.Domain** | Entities (`Room`, `Booking`) with their invariants, domain exceptions, repository interfaces and the domain services (`BookingService`, `RoomService`). It has no references to EF Core or ASP.NET Core. |
| **MeetingRooms.Persistence** | EF Core `AppDbContext` for PostgreSQL, entity configurations, seed data, migrations and the repository implementations. |
| **MeetingRooms.Api** | Controllers, request/response DTOs, FluentValidation validators, a global exception handler that returns ProblemDetails, and DI setup. Controllers contain no business rules. |
| **MeetingRooms.IntegrationTests** | End-to-end tests against a real PostgreSQL instance started by Testcontainers. |

Key decisions:
- **Dependency inversion.** Repository interfaces are defined in Domain and implemented with EF Core in Persistence, so the business rules do not depend on data access.
- **Invariants live in the entities.** `Booking.Create(...)` rejects invalid data, and `Booking.Cancel(...)` changes the status in one direction only. Properties have private setters.
- **Rules that need the database live in services.** For example, the overlap check is in `BookingService`.
- The services are in Domain to keep the solution simple. In a larger system they would move to a separate Application layer.

## Tech stack

.NET 10, ASP.NET Core, EF Core with Npgsql, PostgreSQL 17, FluentValidation, OpenAPI with Swagger UI, xUnit, Testcontainers and FluentAssertions.

## Prerequisites

- .NET 10 SDK
- Docker. To run the tests, your user must be able to use Docker without `sudo`.
- Optional: the EF Core CLI (`dotnet tool install --global dotnet-ef`), needed only to run migrations manually.

## Setup and run

1. **Start PostgreSQL**

   ```bash
   docker compose up -d
   ```

   This starts PostgreSQL 17 on `localhost:5432` with database, user and password all set to `meetingrooms`. The matching connection string is in `MeetingRooms.Api/appsettings.Development.json`.

2. **Run the API**

   ```bash
   dotnet run --project MeetingRooms.Api
   ```

   In the Development environment, migrations are applied automatically on startup and the seed rooms are inserted.

   To apply migrations manually instead:

   ```bash
   dotnet ef database update -p MeetingRooms.Persistence -s MeetingRooms.Api
   ```

3. **Open Swagger UI** at `https://localhost:<port>/swagger`. The port is printed in the console. The raw OpenAPI document is at `/openapi/v1.json`.

## API reference

| Method | Route | Description | Responses |
|---|---|---|---|
| `GET` | `/api/rooms` | List all rooms | `200` |
| `GET` | `/api/rooms/{roomId}/bookings?date=YYYY-MM-DD` | Active bookings of a room that overlap the selected UTC day, ordered by start time | `200`, `400`, `404` |
| `GET` | `/api/bookings/{id}` | Get a booking by id, including cancelled ones | `200`, `404` |
| `POST` | `/api/bookings` | Create a booking | `201`, `400`, `404`, `409` |
| `POST` | `/api/bookings/{id}/cancel` | Cancel a booking. The record is kept. | `200`, `404`, `409` |

### Create a booking

```http
POST /api/bookings
Content-Type: application/json

{
  "roomId": 1,
  "title": "Standup",
  "start": "2026-12-10T10:00:00Z",
  "end": "2026-12-10T11:00:00Z"
}
```

`201 Created`, with a `Location: /api/bookings/1` header:

```json
{
  "id": 1,
  "roomId": 1,
  "title": "Standup",
  "start": "2026-12-10T10:00:00+00:00",
  "end": "2026-12-10T11:00:00+00:00",
  "status": "Active",
  "cancelledAt": null
}
```

### Error example (overlap)

`409 Conflict`, `Content-Type: application/problem+json`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
  "title": "Booking conflict",
  "status": 409,
  "detail": "Room 1 already has an active booking that overlaps the requested time."
}
```

The `title` and `detail` text above is an example; the exact wording depends on the exception.

## Business rules

- A booking must **end strictly after it starts**.
- **Active bookings for the same room cannot overlap.** Two bookings overlap when `existing.Start < new.End && new.Start < existing.End`.
- **Back-to-back bookings are allowed.** A booking may start exactly when another one ends.
- **Cancelling** a booking sets its status to `Cancelled` and records `CancelledAt`. The row stays in the database, and the time slot becomes free. Cancelling an already cancelled booking returns `409`.
- "Active" means "not cancelled". Bookings in the past are still active.
- **Schedule for a date.** The schedule returns the room's active bookings that overlap any part of that day in UTC, `[date 00:00 UTC, date+1 00:00 UTC)`, ordered by start time. This includes bookings that start the day before or end the day after.
- All times are stored and compared in **UTC**.
- **Inactive rooms** cannot be booked and return `409`. Their schedule can still be viewed.
- The database is **seeded** with sample rooms, each with a name, location and capacity.

## Validation and error handling

- **Request validation.** FluentValidation checks the room id, a non-empty title, that start and end are present, and that end is after start. Invalid requests return `400` with `ValidationProblemDetails`.
- **Domain invariants** are checked again inside the entities, so the rules hold no matter where the domain is called from.
- **A global exception handler** (`IExceptionHandler` + `AddProblemDetails`) maps exceptions to ProblemDetails:

| Exception | Status |
|---|---|
| Validation errors (FluentValidation, domain validation) | `400` |
| `NotFoundException` | `404` |
| `BookingConflictException`, `BookingAlreadyCancelledException`, `RoomUnavailableException` | `409` |
| Anything else | `500`, without leaking internal details |

## Tests

The integration tests use `WebApplicationFactory<Program>` and a real PostgreSQL 17 container started by **Testcontainers**. The factory runs the API in the Development environment, so migrations and seed data are applied, and it points the connection string at the container. Each test uses its own future UTC date, so the tests do not affect each other.

| # | Scenario | Expected |
|---|---|---|
| 1 | Create a valid booking | `201`, and the booking appears in `GET /api/rooms/1/bookings?date=...` |
| 2 | Create a booking that overlaps an active booking | `409` |
| 3 | Create a booking that starts exactly when another ends | `201` |
| 4 | Cancel a booking | It disappears from the schedule, and the same slot can be booked again |

Run them with:

```bash
dotnet test
```

Docker must be running. You do not need to run `docker compose`, because the tests start their own container.

## Known limitations

- **Concurrency.** The overlap check runs in the application, so two simultaneous requests for the same slot could both pass it. A database-level guarantee could use a PostgreSQL exclusion constraint:
  `EXCLUDE USING gist (room_id WITH =, tstzrange(start, "end", '[)') WITH &&) WHERE (status = 'Active')`
  Another option is a `Serializable` transaction with retry.
- No authentication or authorization.
- The optional UI was not implemented because of time constraints. The API can be explored through Swagger UI.
- The development connection string is stored in `appsettings.Development.json`. In production it should come from environment variables or a secret store.
- Rooms cannot be activated or deactivated through the API. `IsActive` comes from the seed data.

## AI usage

An AI coding assistant (Claude Code) was used during implementation. These are the prompts I used:

### Claude Code prompts

**1. Repository interfaces**
```
finish IRoomReppsitory with GetAllAsync andExistsAsync(roomId), add cancelation token

aldo the same IBooking repository with
GetByIdAsync(id)
HasActiveOverlapAsync(roomId, start, end)
GetActiveForRoomInRangeAsync(roomId, from, to) для розкладу
AddAsync(booking)
SaveChangesAsync()
, cancleation token name ct
```

**2. Docker Compose**
```
write docker compose file for postgres
```

**3. Database configurations**
```
write configs for db in persistance
```

**4. Seed data**
```
create a new file seed, make it room1, room2, room3, different place and capacity
```

**5. DI extensions**
```
add persistance and domain layer extensions for di contaner and register
```

**6. Validation**
```
add fluent validation package and create validators, also register them in di container, addValidatorsFromAssembly
```

**7. Exception handling**
```
add exception handler for mapping domain exceptions, also add AddProblemDetails()
```

**8. Integration tests**
```
Add 4 integration tests in MeetingRooms.IntegrationTests using webappfactory, Testcontainers PostgreSql and FluentAssertions.
The factory runs in Development and overrides ConnectionStrings:Default with the container's connection string
Use room Id = 1 and a different future UTC date in each test so tests don't affect each other.

Tests:
1. Valid booking 201 and it appears in GET /api/room/1/bookings?date
2. Overlapping booking 409.
3. Booking that starts exactly when another ends 201.
4. Cancelled booking disappears from the schedule and the same slot can be booked again.

Run `dotnet test` and fix failures until all pass.
```