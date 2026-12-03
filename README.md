# Room Booking

## Run the application

1. Install .NET 11 or later.
2. Install the Aspire CLI: `dotnet tool install -g Aspire.Cli`.
3. Make sure Docker or Podman is running.
4. Configure the Web API's JWT and refresh-token settings (see below).
5. Start the `RoomBooking.AppHost` project.
6. Wait until all resources show `Running`, then open Swagger or Scalar from the Web API resource.

## JWT and refresh-token user secrets

The Web API reads its configuration from the `Jwt` and `RefreshToken` sections. Set these values as user secrets for the Web API project (not the AppHost project):

```powershell
dotnet user-secrets set "Jwt:Issuer" "RoomBooking"
dotnet user-secrets set "Jwt:Audience" "RoomBooking.Client"
dotnet user-secrets set "Jwt:Key" "replace-with-a-random-secret-key-of-at-least-32-characters"
dotnet user-secrets set "Jwt:ExpireMinutes" "15"
dotnet user-secrets set "RefreshToken:ExpireDays" "7"
```

Run the commands from the repository root. User secrets are for local development; use a secure configuration provider for deployed environments. Keep the signing key private and use a strong, randomly generated value.

## Database console

Aspire starts DbGate (`roombooking-dbgate`) next to SQL Server using `CommunityToolkit.Aspire.Hosting.SqlServer.Extensions`. Open it from the Aspire dashboard: the SQL Server connection is configured automatically, so you can browse tables such as `Bookings`, `PaymentAttempts`, and `PaymentWebhookEvents` and run SQL queries in its query editor. Integration tests remove the DbGate resource (`AppFixture.ResourcesToRemove`), so they do not wait for its container.

## Email and SMTP

Aspire starts Mailpit using `CommunityToolkit.Aspire.Hosting.MailPit`. Its web UI is available on port `8025`, and it captures messages locally rather than delivering them externally. SMTP settings belong to the AppHost under `Email:Smtp`; AppHost forwards configured values to the Web API as environment variables. When Aspire provides Mailpit's endpoint, its dynamic host and port override the SMTP `Host` and `Port` values.

For local runs, configure `Email:Smtp:From` and `Email:Smtp:EnableSsl` in `RoomBooking.AppHost/appsettings.Development.json` and `appsettings.Testing.json`. For a real SMTP server, use AppHost user secrets or environment variables instead of committing credentials:

```powershell
dotnet user-secrets set "Email:Smtp:Host" "smtp.example.com" --project .\RoomBooking.AppHost
dotnet user-secrets set "Email:Smtp:Port" "587" --project .\RoomBooking.AppHost
dotnet user-secrets set "Email:Smtp:From" "bookings@example.com" --project .\RoomBooking.AppHost
dotnet user-secrets set "Email:Smtp:Username" "smtp-user" --project .\RoomBooking.AppHost
dotnet user-secrets set "Email:Smtp:Password" "smtp-password" --project .\RoomBooking.AppHost
dotnet user-secrets set "Email:Smtp:EnableSsl" "true" --project .\RoomBooking.AppHost
```

Email configuration is optional. Without an SMTP host and sender address, bookings still work and the outbox retains pending messages until SMTP is configured. Confirmation emails are queued for bookings that need no payment and after a required payment succeeds.

### Support address

`Email:Support:Address` (AppHost, forwarded to the Web API as `Email__Support__Address`) is where the support team is notified about payments that need a refund (late payments and payments for a taken period). Local runs and tests use `support@example.test`, configured in the AppHost `appsettings.Development.json` and `appsettings.Testing.json`; Mailpit captures these messages too. If no address is configured, the late payment is only logged. All emails — the booking confirmation (`Бронювання підтверджено - {title}`) and both support notifications — are written in Ukrainian and sent as UTF-8. Set a real address for deployed environments:

```powershell
dotnet user-secrets set "Email:Support:Address" "support@example.com" --project .\RoomBooking.AppHost
```

## Payments and the provider simulator

Payment is asynchronous. `POST /api/bookings/pay` creates a payment attempt, registers it with the provider, and answers `202 Accepted` with `attemptId` and `providerPaymentId`. The booking stays in `PendingPayment`. The provider reports the result later at `POST /api/payments/webhook`:

- A booking has at most one `Pending` attempt (a filtered unique index on `PaymentAttempts.BookingId`), so two pay requests sent at once (a double click) start one payment. The attempt id is sent to the provider as the `Idempotency-Key`. If the provider does not answer in time, the request returns `400 Payment.ProviderTimeout` and the attempt stays `Pending` without a provider payment id; the next pay request for the booking resends the same attempt with the same key instead of creating a new one, and the provider answers with the payment it already has. A pending attempt that already has a provider payment id returns `409 Payment.InProgress`.
- A booking can be paid only while its 15-minute hold (`PendingPaymentExpireAt`) is active. Paying an expired booking returns `409 Conflict`, because the period is no longer reserved.
- `payment.succeeded` marks the attempt `Succeeded`. If the booking is not cancelled and its hold has not expired, the booking becomes `PaymentSucceded`, `PaymentTime` is set, and the confirmation email is queued. A success that arrives after the hold expired is recorded but does not confirm the booking: the booking stays expired, the customer gets no confirmation, and one email with the subject `Запізніла оплата бронювання` (late booking payment) is queued to the support address. It contains the booking id, the payment attempt id, the provider payment id, and the time the confirmation was received (UTC), so the payment can be found and refunded. The email is queued in the same transaction as the event, so repeated deliveries of the event, or a second success for the same attempt, do not queue another one.
- `payment.failed` marks the attempt `Failed` and the booking `PaymentFailed`. A failure that arrives after a success of the same attempt is recorded and ignored.
- A failed payment releases the period, so another user can book it while the first hold is still active. A retried payment of the first booking then returns `409 Booking.SlotTaken`. If the period is taken after the retry has started, its success is recorded but does not confirm the booking, and one email with the subject `Оплата бронювання за зайнятий період` (booking payment for a taken period; same details as above) is queued to the support address for a refund.
- Each provider event id is stored in `PaymentWebhookEvents`, so a repeated delivery (even after an API restart) changes nothing. A second success for an already succeeded attempt is also ignored.
- Events with a missing, expired, or invalid signature get `401`. Events for unknown payment ids get `404`. Neither changes any booking.

### Signature

The provider signs `"{timestamp}.{raw body}"` with HMAC-SHA256 using the shared secret and sends:

```
X-Webhook-Timestamp: 1764680000
X-Webhook-Signature: sha256=<lowercase hex>
```

The API recomputes the signature over the raw request bytes, compares it in constant time, and rejects timestamps more than `Payment:WebhookToleranceSeconds` (default 300) away from the current time.

### Configuration

| Key (Web API) | Description |
| --- | --- |
| `Payment:Provider` | Payment implementation. Only `Simulator` (the local provider simulator) is available; the API refuses to start with any other value. |
| `Payment:WebhookSecret` | Shared HMAC secret, at least 16 characters. Required. |
| `Payment:WebhookToleranceSeconds` | Allowed clock difference for webhook timestamps. |
| `Payment:SimulatorBaseUrl` | Simulator address, resolved through Aspire service discovery by default. |

The AppHost sets these values. It forwards `Payment:Provider` from its own configuration (default `Simulator`) and generates the `payment-webhook-secret` parameter once, stores it in the AppHost user secrets, and passes it to both the Web API and the simulator. To use your own value:

```powershell
dotnet user-secrets set "Parameters:payment-webhook-secret" "replace-with-a-random-secret-of-at-least-32-characters" --project .\RoomBooking.AppHost
```

### Simulator commands

The `roombooking-paymentsim` resource listens on `http://localhost:5190`. It keeps payments in memory and only sends a result when you ask it to. Send the commands from either:

- Scalar (`/scalar`) or Swagger UI (`/swagger`) of the simulator, available in Development and linked from the `roombooking-paymentsim` resource in the Aspire dashboard;
- `RoomBooking.PaymentSimulator/payment-sim.http`, runnable from Visual Studio, Rider, or VS Code.

`{paymentId}` is a concrete `providerPaymentId` or `latest` for the most recent payment.

| Command | Request |
| --- | --- |
| List payments | `GET /payments` |
| Success | `POST /sim/payments/{paymentId}/succeed` |
| Failure | `POST /sim/payments/{paymentId}/fail` |
| Redeliver the last event (same event id) | `POST /sim/payments/{paymentId}/redeliver` |
| Late failure after a success | `POST /sim/payments/{paymentId}/late-fail` |
| Invalid signature (API answers `401`) | `POST /sim/payments/{paymentId}/succeed?invalidSignature=true` |
| Unknown payment id (API answers `404`) | `POST /sim/unknown-payment` |

Each command returns the webhook's status code and response, so you can see how the API handled the event.

Demo: create a booking in a paid room, call `/api/bookings/pay`, send `succeed`, restart `roombooking-webapi` from the Aspire dashboard, then send `redeliver` and `late-fail`. The booking stays confirmed, and only one confirmation email is in Mailpit.

## Currency conversion (Frankfurter)

Customers pay in their own currency: the payment provider charges `price` in `currency` exactly as sent to `POST /api/bookings/pay`. Accounting keeps its books in EUR (`PaymentAccounting.Currency`), so when a payment attempt is created the API converts the amount to EUR once and stores on the attempt (`PaymentAttempts`) everything needed to repeat the calculation later:

| Column | Example (100 USD) | Example (100 EUR) |
| --- | --- | --- |
| `Amount`, `Currency` | `100.00`, `USD` | `100.00`, `EUR` |
| `ExchangeRate` (EUR per 1 unit of `Currency`) | `0.800000000000` | `1.000000000000` |
| `ExchangeRateDate` (date of the rate, from the provider) | `2026-12-01` | the day of the attempt (UTC) |
| `ExchangeRateSource` | `Frankfurter:blended` | `Identity` |
| `AmountTarget` (amount in EUR) | `80.00` | `100.00` |

- Formula, the same for every currency: `AmountTarget = Round(Amount * ExchangeRate, 2, MidpointRounding.AwayFromZero)`. The rate is rounded to the stored 12 decimal places before it is used, so `CurrencyConversion.Recalculate(attempt)` repeats the stored result exactly. When the payment is already in EUR the rate is `1` and **no rate is requested**.
- The amount is fixed when the attempt is created. Resuming the attempt after a provider timeout, and the webhook, never touch it, so a rate change between the pay request and the webhook does not change `AmountTarget`.
- Without a rate the attempt is not created and nothing is sent to the payment provider: an unknown currency returns `422` with `errors.currency` (`ExchangeRate.UnsupportedCurrency`), an unreachable rate provider returns `400 ExchangeRate.ProviderUnavailable` with a message to try again later. `currency` must be three upper-case letters (`USD`, `UAH`).
- The pay response also returns `amount`, `currency`, `amountTarget`, `targetCurrency`, `exchangeRate` and `exchangeRateDate`.

The conversion service itself does not depend on EUR: `ICurrencyConverter.ConvertAsync(amount, from, to)` converts between any two currencies, and the pay handler passes `PaymentAccounting.Currency` as the target. The attempt does not store the target currency while it is always EUR. If accounting switches to another currency, do it in one release: add a `TargetCurrency` column to `PaymentAttempts` whose migration fills existing rows with `EUR` (`defaultValue: "EUR"`), write it in `CurrencyConversion.ApplyTo` and read it in `PayForBookingResponse.From`, then change `PaymentAccounting.Currency`. The Web API applies migrations at startup, so no attempt in the new currency is saved without the column. From then on, sum `AmountTarget` per `TargetCurrency`.

### Rate providers

The provider is replaceable (`IExchangeRateProvider.GetRateAsync(from, to)`, which returns "1 `from` = rate `to`") and selected by `ExchangeRates:Provider`; the API refuses to start with an unknown value.

| Setting | Description |
| --- | --- |
| `ExchangeRates:Provider` | `Frankfurter` (default) or `Fixed`. |
| `ExchangeRates:Frankfurter:BaseUrl` | Default `https://api.frankfurter.dev`. Point it to a self-hosted instance (`docker run -d --init -p 8080:8080 lineofflight/frankfurter`) if needed. |
| `ExchangeRates:Frankfurter:Providers` | Empty (default): Frankfurter's blended rate, which covers UAH. Set e.g. `ecb` for the official ECB reference rate only (no UAH). |
| `ExchangeRates:Fixed:BaseCurrency` | The currency the fixed rates are given against. Default `EUR`. |
| `ExchangeRates:Fixed:Rates:{CUR}` | Units of `CUR` per 1 base currency. Other pairs use the cross rate `Rates[to] / Rates[from]`. A currency that is not listed is unsupported. |
| `ExchangeRates:Fixed:RateDate` | The date stored for fixed rates (`yyyy-MM-dd`). |

The AppHost forwards the `ExchangeRates` section of its own configuration to the Web API. `appsettings.Development.json` uses `Frankfurter`; `appsettings.Testing.json` uses `Fixed` with base `EUR`, `USD = 1.25` and `UAH = 50` (so 1 USD = 0.8 EUR and 1 UAH = 0.02 EUR), so automated tests never call the network and always get the same numbers.

Frankfurter's blended rate is calculated by Frankfurter from many central banks; it is not an official fixing and may be revised for a few days. Because the rate is stored on the attempt, later revisions do not change recorded amounts. Frankfurter returns rates with about five significant digits, which is why the rate column keeps 12 decimal places (`1 IDR = 0.000050018 EUR`).

### Example: run with the real Frankfurter

1. Check the rate the API will get (no API key needed):

   ```powershell
   curl.exe "https://api.frankfurter.dev/v2/rate/USD/EUR"
   # {"date":"2026-12-03","base":"USD","quote":"EUR","rate":0.91981}
   ```

2. Start `RoomBooking.AppHost` (the Development configuration already uses `ExchangeRates:Provider = Frankfurter`).
3. Log in, create a booking in a paid room, and pay for it in USD from Scalar or Swagger:

   ```http
   POST /api/bookings/pay
   Authorization: Bearer <access token>
   Content-Type: application/json

   { "bookingId": "<booking id>", "price": 100, "currency": "USD" }
   ```

   The `202` response contains `amountTarget` = `100 * rate` rounded to cents (`91.98` at `0.91981`), `targetCurrency` = `EUR`, and `exchangeRate` and `exchangeRateDate` from Frankfurter. The same values are in the `PaymentAttempts` table (see DbGate). Pay with `"currency": "EUR"` to see `amountTarget = 100.00` without a call to Frankfurter, or with `"currency": "XYZ"` to get `422`.

To run the Web API with Frankfurter outside the AppHost defaults, set `ExchangeRates__Provider=Frankfurter` (and optionally `ExchangeRates__Frankfurter__Providers=ecb`) in its environment.

## Authentication endpoints

| Method | Endpoint | Description |
| --- | --- | --- |
| `POST` | `/api/auth/register` | Creates an account using the submitted email and password. Returns `204 No Content` when successful. |
| `POST` | `/api/auth/login` | Checks the submitted credentials and returns the user and a JWT access token. Also sets a refresh-token cookie. |
| `PUT` | `/api/auth/refresh-token` | Reads the refresh-token cookie, invalidates the old token, and returns a new access token while rotating the refresh-token cookie. |

The refresh token is stored in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie scoped to `/api/auth/refresh-token`. Call the refresh endpoint over HTTPS and retain the cookie between requests. The access token is returned in the response body and should be sent to protected endpoints as a bearer token.

## Run tests

The solution has separate unit and integration test projects. Run them from the repository root:

```powershell
dotnet run --project .\RoomBooking.UnitTests\RoomBooking.UnitTests.csproj
dotnet run --project .\RoomBooking.IntegrationTests\RoomBooking.IntegrationTests.csproj
```

The integration tests start the Aspire AppHost with the `Testing` launch profile and require Docker or Podman to be running. They clear the database and Mailpit before every test, so `appsettings.Testing.json` keeps them away from local data: they use their own database (`appdb_tests`) in the shared SQL Server container, and their own Mailpit container on ports `8026` (web UI) and `1026` (SMTP), which is removed when the run ends.

The Web API under test uses the `Fixed` exchange rate provider (1 EUR = 1.25 USD = 50 UAH), so payment tests do not depend on Frankfurter. Handler tests use `TestExchangeRateProvider`, whose rates a test can change between calls or make unavailable.

Test data comes from the `RoomBooking.Testing` project: fixed valid values (`TestUsers`, `TestCommands`, `TestBookings`) and `HttpClient` helpers for each endpoint. A test changes only the value it checks, for example `TestCommands.RegisterUser(password: TestUsers.PasswordWithoutDigits)`.

The Web API reads the current time only from `TimeProvider`. Tests in `RoomBooking.IntegrationTests/Handlers` run handlers and the email outbox worker in the test process with a `FakeTimeProvider` (`TestClock`) against the test database, so time rules are checked at exact moments, such as the end of the 15-minute payment hold or the next email retry.