# AI usage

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

### Day 2 prompts

**1. User table configuration**
```
Конфігурація User, унікальний індекс на Email, FK Booking.OwnerId → User.
```

**2. Seed users**
```
add new seed:four users and admin@test.com with genereted hash
```

**3. Fix DI so migrations can build the host**
```
оренні міграції будує весь застосунок, а в Development ASP.NET Core перевіряє DI-граф. BookingService тепер вимагає ICurrentUser, якого ще ніхто не зареєстрував, тож хост не збирається, і EF не може отримати DbContext.
```

**4. auth tests**
```
Тести:
4 старі тести з авторизованим клієнтом;
без токена → 401;
чуже скасування → 403, бронювання лишається активним;
адмін скасовує чуже → 200;
OwnerId = поточний користувач.
```

**5. Booking statuses**
```
BookingStatus: PendingPayment, Confirmed, PaymentFailed, Expired, Cancelled (старий Active стає Confirmed).
```

**6. Payment tests**
```
Yes, add the partial unique index on payments (BookingId) WHERE Status = 'Pending' in a new migration. If SaveChanges in StartPaymentAsync fails with a unique violation (PostgresException SqlState 23505), reload the existing Pending payment for the booking and return it. Keep it simple.


Tests (Mock provider, FakeTimeProvider, a helper that builds a signed webhook body):
1. Paid booking -> start payment -> success webhook -> booking Confirmed, in schedule.
2. Failure webhook -> booking PaymentFailed, same slot can be booked again.
3. Duplicate success webhook -> 200, booking still Confirmed, exactly one Payment, unchanged.
4. Failure after success for the same payment -> 200, ignored.
5. Invalid signature -> 400, nothing changes.
6. Late success after PaymentExpiresAt -> booking Expired, payment RefundRequired, not in schedule.
7. Another user starts payment for someone else's booking -> 403.
8. Starting payment twice returns the same ProviderPaymentId.

Run `dotnet build` and `dotnet test` until all pass. Do not touch README.
```

**7. Exchange tests**

Tests (replace IExchangeRateProvider with a fake via ConfigureTestServices; never call the real API in tests):
1. Paid booking with 50 USD at fixed rate 0.9 -> 201, AmountEur 45.00, rate 0.9, original amount/currency stored.
2. Paid booking in EUR -> rate 1, provider not called.
3. Amount that does not cover the price after conversion -> 400.
4. Paid booking without amount/currency -> 400.
5. Rate provider unavailable -> 503, no booking created.
6. Free room ignores amount/currency.
Update existing paid-booking tests to send a sufficient amount.

Run `dotnet build` and `dotnet test` until all pass. Do not touch README.
```
