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

Run the commands from the repository root. The tests do not need these secrets: in the `Testing` environment the AppHost passes test-only `Jwt` and `RefreshToken` values from `RoomBooking.AppHost/appsettings.Testing.json` to the Web API. The Web API adds its user secrets last (`Program.cs`), so on a machine that has them they take precedence over those values. User secrets are for local development; use a secure configuration provider for deployed environments. Keep the signing key private and use a strong, randomly generated value.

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

Email configuration is optional. Without an SMTP host and sender address, bookings still work and the outbox retains pending messages until SMTP is configured. Confirmation emails are queued for bookings that need no payment and after a required payment succeeds. Every Web API instance runs the outbox worker on the same table: a worker first claims an email in one statement (`ClaimId`, `ClaimedUntil` 5 minutes ahead, `UPDLOCK, READPAST`), so two instances never send the same email at once, and only the claim's holder records the result. Sending is limited to 60 seconds; a worker that stops while sending leaves the claim to expire, and then the email is sent by any worker. Delivery is still at least once: an email sent by a worker that stopped before recording it is sent again.

### Support address

`Email:Support:Address` (AppHost, forwarded to the Web API as `Email__Support__Address`) is where the support team is notified about payments that need a refund (late payments and payments for a taken period). Local runs and tests use `support@example.test`, configured in the AppHost `appsettings.Development.json` and `appsettings.Testing.json`; Mailpit captures these messages too. If no address is configured, the late payment is only logged. All emails — the booking confirmation (`Бронювання підтверджено - {title}`) and both support notifications — are written in Ukrainian and sent as UTF-8. Set a real address for deployed environments:

```powershell
dotnet user-secrets set "Email:Support:Address" "support@example.com" --project .\RoomBooking.AppHost
```

## Payments and the provider simulator

Payment is asynchronous. `POST /api/bookings/pay` creates a payment attempt, registers it with the provider, and answers `202 Accepted` with `attemptId` and `providerPaymentId`. The booking stays in `PendingPayment`. The provider reports the result later at `POST /api/payments/webhook`:

- A booking has at most one `Pending` attempt (a filtered unique index on `PaymentAttempts.BookingId`), so two pay requests sent at once (a double click) start one payment. The attempt id is sent to the provider as the `Idempotency-Key`. If the provider does not answer in time, the request returns `400 Payment.ProviderTimeout`; if the connection breaks, the provider answers with a server error (or 408/409/429) or its answer has no payment id, it returns `400 Payment.ProviderResultUnknown`. In both cases the provider may already have the payment, so the attempt stays `Pending` without a provider payment id; only a clear refusal (another 4xx) marks it failed. Then the next pay request for the booking resends the same attempt with the same key instead of creating a new one, and the provider answers with the payment it already has. A pending attempt that already has a provider payment id returns `409 Payment.InProgress`.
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
- The pay response is unchanged (`attemptId`, `providerPaymentId`, `status`): the conversion is accounting data and is read from `PaymentAttempts`.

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

   After the `202` response, the attempt in the `PaymentAttempts` table (see DbGate) has `AmountTarget` = `100 * ExchangeRate` rounded to cents (`91.98` at `0.91981`), with `ExchangeRate` and `ExchangeRateDate` from Frankfurter. Pay with `"currency": "EUR"` to see `AmountTarget = 100.00` without a call to Frankfurter, or with `"currency": "XYZ"` to get `422`.

To run the Web API with Frankfurter outside the AppHost defaults, set `ExchangeRates__Provider=Frankfurter` (and optionally `ExchangeRates__Frankfurter__Providers=ecb`) in its environment.

## Payment export for accounting

`GET /api/payments/export?date=yyyy-MM-dd` returns a CSV file (`payments-{date}.csv`) with the successful payments confirmed during that UTC day. Only users with the `Accountant` role can call it: other signed-in users get `403`, requests without a token `401`.

- **Which payments.** Payment attempts in status `Succeeded` whose confirmation time (`PaymentAttempts.CompletedAt`) falls in `[date 00:00, date+1 00:00)` UTC. The date of the booked meeting does not matter. A payment confirmed exactly at `00:00:00` belongs to the new day.
- **Confirmation time** is when the API received the first `payment.succeeded` webhook for the attempt. A repeated delivery of the same event, a second success, or a failure after the success does not change it, so each payment is one row. Declined and still pending attempts are not exported.
- Payments that need a refund (late payments and payments for a taken period) are exported too: the money was received, and the refund is a separate operation. Late payments are marked in the `late_payment` column.
- **Order.** By confirmation time, then by `payment_id` as text, so exporting unchanged data again gives the same file byte for byte.
- A day without payments gives a file with the header only.

The file is written by the `IPaymentExportWriter` service, registered as `CsvPaymentExportWriter`; another format (for example XLSX) is another implementation of that interface, with its own content type and file extension. The CSV format does not depend on any locale: RFC 4180, UTF-8 without BOM, comma separator, CRLF line ends, a dot as the decimal separator.

| Column | Example | Source |
| --- | --- | --- |
| `payment_id` | `c0000000-0000-0000-0003-000000000001` | `PaymentAttempts.Id` (the `attemptId` of `POST /api/bookings/pay`) |
| `provider_payment_id` | `pay_control_usd_100` | `PaymentAttempts.ProviderPaymentId` |
| `booking_id` | `c0000000-0000-0000-0002-000000000001` | `PaymentAttempts.BookingId` |
| `confirmed_at_utc` | `2020-01-15T09:30:00.0000000Z` | `PaymentAttempts.CompletedAt`, ISO 8601 UTC |
| `amount` | `100.00` | the amount charged, in `currency` |
| `currency` | `USD` | |
| `exchange_rate` | `0.800000000000` | EUR per 1 unit of `currency`, 12 decimals; `unknown` when the rate was never stored (see below) |
| `amount_eur` | `80.00` | `AmountTarget`, fixed when the payment was created; `unknown` when the rate was never stored (see below) |
| `late_payment` | `false` | `true` when the payment was confirmed after the booking's 15-minute payment hold had ended (`Bookings.PendingPaymentExpireAt <= CompletedAt`, the same rule the webhook uses): the booking was not confirmed, support got the `Запізніла оплата бронювання` email, and the money has to be refunded. A payment for a period taken by another booking is not marked here. |

**Payments made before rates were stored.** Migration `AddPaymentCurrencyConversion` gave older attempts a rate of `0` and an amount in EUR of `0.00`, which an export would show as a real amount. Migration `FillLegacyPaymentConversion` fixes them: an older payment in EUR gets the rate `1`, `AmountTarget` = `Amount` and the source `Identity`, as a new one does; for an older payment in another currency the rate of its day is unknown, so its four conversion columns are `NULL` (`ExchangeRateSource IS NULL` marks such a row) and the export writes `unknown` in `exchange_rate` and `amount_eur`. A check constraint keeps the four columns either all filled or all `NULL`. Before summing `amount_eur`, leave out or convert the `unknown` rows yourself.

### Control dataset

`docs/accounting/payment-export-control-dataset.sql` adds a fixed set of payments around the day `2020-01-15`, and `docs/accounting/payments-2020-01-15.expected.csv` is the export that day must give: two rows, 100 USD → 80.00 EUR and 20 EUR → 20.00 EUR, with `amount_eur` summing to `100.00`. The same day also holds a declined payment, a pending one, and a 100 USD payment whose success was delivered twice and then followed by a late failure; none of them adds a row. `2020-01-16` contains only the payment confirmed exactly at midnight, and `2020-01-14` only the one confirmed a tick before midnight for a meeting on the 15th. `2020-01-17` holds a late payment: 50 USD → 40.00 EUR confirmed at 10:20, five minutes after the booking's payment hold ended, so the booking stayed unconfirmed and the row has `late_payment = true`; its export must equal `docs/accounting/payments-2020-01-17.expected.csv`. The script deletes and re-adds only its own rows (ids starting with `c0000000`), so it can be run again. The integration tests (`ExportPaymentsTests`) run this same script and compare the export of both days with their expected files byte for byte.

Try it locally:

1. Start `RoomBooking.AppHost`, open DbGate from the Aspire dashboard, and run the script against the application database.
2. Log in as the accountant (`POST /api/auth/login`, see below) and copy the `accessToken`.
3. Download the export and compare it with the expected file:

   ```powershell
   $token = "<access token>"
   $api = "https://localhost:<web api port>"
   curl.exe -sS -H "Authorization: Bearer $token" -o payments-2020-01-15.csv "$api/api/payments/export?date=2020-01-15"
   ```

   ```powershell
   (Get-FileHash .\payments-2020-01-15.csv).Hash -eq (Get-FileHash .\docs\accounting\payments-2020-01-15.expected.csv).Hash
   ```

   For the late payment, do the same with `date=2020-01-17` and `payments-2020-01-17.expected.csv`.

   The export can also be called from Scalar or Swagger. A missing or malformed `date` returns `400`, a request without a token `401`, a user without the `Accountant` role `403`.

### The Accountant role

**Sign in as the accountant.** In Development the Web API creates an accountant account at startup:

- email: `accountant@example.test` (`Accountant:Email` in `RoomBooking.AppHost/appsettings.Development.json`);
- password: generated once by the AppHost and kept in its user secrets as the `accountant-password` parameter. Read it in the Aspire dashboard (the parameter's value) or with:

  ```powershell
  dotnet user-secrets list --project .\RoomBooking.AppHost
  ```

Then log in with `POST /api/auth/login` (`{ "email": "accountant@example.test", "password": "<accountant-password>" }`) and call the export with the returned `accessToken`. The account is created only if it does not exist yet and keeps its password afterwards; to use a new password, delete the user in DbGate and restart the Web API. Without `Accountant:Email` (for example in the Testing environment) no account and no password parameter are created. To set your own password:

```powershell
dotnet user-secrets set "Parameters:accountant-password" "replace-with-letters-and-digits-1A" --project .\RoomBooking.AppHost
```

The password must meet the login rules: at least 8 characters, letters and digits only, with a lower-case letter, an upper-case letter, and a digit. A password that breaks them stops the Web API at startup with an error that names the rule.

**The role goes only to the account created for the accountant.** The Web API gives the `Accountant` role together with creating the account, in one transaction, and never to an account that already exists. If a regular user registered with the configured address first, that user keeps their rights, no accountant account is created, and every startup logs an error that names the address and the user's id. Configure another `Accountant:Email`, or, if the account really is the accountant's, give it the role as shown below.

Before this rule an existing account with the configured address got the role at startup. To review who holds the role now, run in DbGate:

```sql
SELECT u.Id, u.Email
FROM AspNetUsers u
JOIN AspNetUserRoles ur ON ur.UserId = u.Id
JOIN AspNetRoles r ON r.Id = ur.RoleId AND r.NormalizedName = 'ACCOUNTANT';
```

**Other accountants.** The `Accountant` role is created by a migration (`RoleEntityConfiguration`, fixed id `70c9a82a-7e54-4222-a7ac-38de6fca92b4`), so every database has it. There is no API for giving roles yet; an administrator gives it in the database, for example in DbGate:

```sql
INSERT INTO AspNetUserRoles (UserId, RoleId)
SELECT u.Id, r.Id
FROM AspNetUsers u JOIN AspNetRoles r ON r.NormalizedName = 'ACCOUNTANT'
WHERE u.NormalizedEmail = UPPER('accountant@example.com');
```

Roles travel in the access token, so the user gets the new role with the next login or token refresh; a token issued before the role was given still gets `403`.

## Room search (Meilisearch)

Aspire starts Meilisearch (`CommunityToolkit.Aspire.Hosting.Meilisearch`, resource `roombooking-meilisearch`) with a master key generated once and kept in the AppHost user secrets as `meilisearch-master-key`. In Development the container and its data volume persist between runs; tests get a fresh one per run.

`GET /api/rooms/search?name=Орбта&minCapacity=8&equipment=Camera&equipment=Screen&isFree=false` (anonymous) returns the rooms whose name matches `name` with a small typo allowed, that seat at least `minCapacity` people, have **every** listed equipment code (`Camera`, `Screen`, `Microphone`, `Whiteboard`, `Speakerphone`) and, with `isFree`, are free (`true`) or paid (`false`). Every parameter is optional; they combine with AND. It reads the Meilisearch index, not the database, so it shows the rooms as of the last index rebuild.

The Web API does not wait for Meilisearch and its health check ignores it: when Meilisearch is down, search answers `503` (`Search.Unavailable`), while bookings, the schedule and everything else keep working.

**Rebuilding the index.** The index is built from the database into a temporary index and swapped in atomically, so changed rooms are updated, deleted rooms disappear and results are never duplicated. It is rebuilt:

- at startup, in the background, when Meilisearch has no `rooms` index yet or the index has other searchable/filterable attributes than this version expects, e.g. one built before `isFree` was filterable (retrying until Meilisearch answers);
- with the **Rebuild search index** command on `roombooking-webapi` in the Aspire dashboard;
- with `POST /api/search/rooms/rebuild` as a user with the `Admin` role (`401` without a token, `403` without the role).

There is no periodic rebuild: after changing rooms in the database, rebuild the index.

### The Admin role

The `Admin` role is created by a migration (fixed id `3b1f6d0e-5c2a-4f87-9e41-8d6a2c7b0f13`). In Development the Web API creates an administrator account at startup, the same way as the accountant account above: email `admin@example.test` (`Admin:Email` in the AppHost `appsettings.Development.json`) and the password from the AppHost parameter `admin-password`. The dashboard command signs in with this account, so it exists only when `Admin:Email` is configured. To give the role to someone else, use the SQL above with `'ADMIN'` instead of `'ACCOUNTANT'`.

## Authentication endpoints

| Method | Endpoint | Description |
| --- | --- | --- |
| `POST` | `/api/auth/register` | Creates an account using the submitted email and password. Returns `204 No Content` when successful. |
| `POST` | `/api/auth/login` | Checks the submitted credentials and returns the user and a JWT access token. Also sets a refresh-token cookie. |
| `PUT` | `/api/auth/refresh-token` | Reads the refresh-token cookie, invalidates the old token, and returns a new access token while rotating the refresh-token cookie. |

The refresh token is stored in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie scoped to `/api/auth/refresh-token`. Call the refresh endpoint over HTTPS and retain the cookie between requests. The access token is returned in the response body and should be sent to protected endpoints as a bearer token.

## Concurrent bookings

A room holds at most one active booking for any moment, also when many requests for it arrive at once and when they are spread over several Web API instances. `CreateBooking` checks the period and saves the booking in one transaction that first takes an update lock on the room's row (`UPDLOCK`). The lock lives in SQL Server, so requests for the same room wait for each other whichever instance takes them; requests for other rooms are not blocked. Periods that only touch (10:00–11:00 and 11:00–12:00) do not overlap. A request waits for the room's lock at most 5 seconds (`LOCK_TIMEOUT`); after that it gets `409 Booking.RoomBusy` and may be retried. Normally the wait is a few milliseconds, so this happens only when the database is overloaded or a transaction is stuck.

The same rule covers every operation that takes a period, through one helper (`RoomLock.ExecuteUnderRoomLockAsync`): paying again after a failed payment and a `payment.succeeded` webhook also check the period and take it in one transaction under the lock of the same room. A failed payment releases the period, so without the lock a retried payment or a late success could take it at the same moment as a new booking. Remote calls (the exchange rate and the payment provider) are made outside the lock.

`ConcurrentBookingTests` send 20 requests from 20 users at the same moment, either all to one instance or alternating between two instances on the same database (the AppHost starts the second one when `WebApi:SecondInstance` is `true`, which `appsettings.Testing.json` sets). Other tests race 19 such requests against a retried payment or a success webhook for a booking whose payment failed, and check that the retry and the webhook wait for a room lock held by the test:

```powershell
dotnet run --project .\RoomBooking.IntegrationTests -- --treenode-filter "/*/*/ConcurrentBookingTests/*"
```

The tests clear their database when they finish, so to look at the result in the database yourself, run the same scenario against a running application with [scripts/rb09-race.ps1](scripts/rb09-race.ps1). It registers 20 users, logs them in, sends their requests for one free room at the same moment and prints the answers per instance:

```powershell
$env:WebApi__SecondInstance = 'true'; dotnet run --project .\RoomBooking.AppHost
```

```powershell
.\scripts\rb09-race.ps1 -BaseUrls https://localhost:7128, https://localhost:7129
```

Use https URLs: in Development an http request is redirected to https, and the redirect drops the `Authorization` header. Leave out the second instance (and `-BaseUrls`) to send everything to one instance. Then run [docs/concurrency/rb09-verify.sql](docs/concurrency/rb09-verify.sql) against `appdb` in the database console: it lists active bookings per room and period (the scenario's period has exactly one) and lists overlapping pairs, which must be none.

## Run tests

The solution has separate unit and integration test projects (TUnit on Microsoft.Testing.Platform, so they run with `dotnet run`).

### From a clean clone

Requirements: the .NET SDK from `global.json` (11.0.100 or a later 11.0 feature band) and a running Docker or Podman. No user secrets are needed: the `Testing` configuration of the AppHost (`RoomBooking.AppHost/appsettings.Testing.json`) gives the Web API test-only JWT settings, fixed exchange rates, the local payment simulator and its own Mailpit, so the tests call no public API and no real payment account.

```powershell
git clone https://github.com/tissle-main/RoomBooking.git
```

```powershell
cd RoomBooking
```

```powershell
dotnet build RoomBooking.slnx -c Release
```

```powershell
dotnet run --project .\RoomBooking.UnitTests -c Release --no-build -- --report-trx --results-directory .\TestResults\unit
```

```powershell
dotnet run --project .\RoomBooking.IntegrationTests -c Release --no-build -- --report-trx --results-directory .\TestResults\integration
```

The first integration run downloads the SQL Server and Mailpit images, which takes a few minutes. Each run writes a `.trx` file and an HTML report to the given `--results-directory`; the console shows every failed test with its name, the expected and the actual value. To run one class or one test, add a filter, for example `--treenode-filter "/*/*/LoginUserHandlerTests/*"`.

The integration tests start the Aspire AppHost with the `Testing` launch profile and require Docker or Podman to be running. They clear the database and Mailpit before every test, so `appsettings.Testing.json` keeps them away from local data: they use their own database (`appdb_tests`) in the shared SQL Server container, and their own Mailpit container on ports `8026` (web UI) and `1026` (SMTP), which is removed when the run ends.

The Web API under test uses the `Fixed` exchange rate provider (1 EUR = 1.25 USD = 50 UAH), so payment tests do not depend on Frankfurter. Handler tests use `TestExchangeRateProvider`, whose rates a test can change between calls or make unavailable.

Test data comes from the `RoomBooking.Testing` project: fixed valid values (`TestUsers`, `TestCommands`, `TestBookings`) and `HttpClient` helpers for each endpoint. A test changes only the value it checks, for example `TestCommands.RegisterUser(password: TestUsers.PasswordWithoutDigits)`.

The Web API reads the current time only from `TimeProvider`. Tests in `RoomBooking.IntegrationTests/Handlers` run handlers and the email outbox worker in the test process with a `FakeTimeProvider` (`TestClock`) against the test database, so time rules are checked at exact moments, such as the end of the 15-minute payment hold or the next email retry.

### What a failed test shows

Integration tests check HTTP answers with `ShouldHaveStatusAsync` and webhook deliveries with `ShouldHaveWebhookStatusAsync` (`RoomBooking.IntegrationTests/Assertions/HttpAssertions.cs`). When the status is wrong, the failure names the request and includes what the application returned, for example:

```
failed Handler_ShouldCreateRefreshToken (832ms)
  TUnit.Engine.Exceptions.TestFailedException: [Test Failure] AssertionException: Expected to be equal to Created, because POST /api/auth/login returned 200 OK, response body: {"user":{"email":"user-…@example.test"},"accessToken":"eyJ…"}
  but received OK
```

### Reproduce a red run locally

1. Break a test on purpose, for example in `RoomBooking.IntegrationTests/Features/Auth/LoginUserHandlerTests.cs` change the first assertion of `Handler_ShouldCreateRefreshToken` to `await message.ShouldHaveStatusAsync(HttpStatusCode.Created);`.
2. Run only that class:

   ```powershell
   dotnet run --project .\RoomBooking.IntegrationTests -c Release -- --report-trx --results-directory .\TestResults\integration --treenode-filter "/*/*/LoginUserHandlerTests/*"
   ```

3. The run fails with exit code 2. The console and `TestResults\integration\*.trx` show the test name `Handler_ShouldCreateRefreshToken`, the expected value `Created`, the actual value `OK` and the response body. Undo the change and run again: all tests pass.

## Continuous integration (GitHub Actions)

`.github/workflows/pr-checks.yml` runs on every pull request when it is opened, reopened or gets a new commit, on pushes to `master`, and on demand (`workflow_dispatch`). A new commit cancels the run for the previous one. It has three jobs on `ubuntu-latest`:

| Job | What it does |
| --- | --- |
| `Build` | Restores and builds the whole solution in `Release`. |
| `Unit tests` | Runs `RoomBooking.UnitTests`. |
| `Integration tests` | Runs `RoomBooking.IntegrationTests`. Aspire starts SQL Server and Mailpit in the runner's Docker, plus the Web API and the payment simulator, with the same `Testing` configuration as a local run. |

Where to look when a run is red:

- **The run's Summary page** (open the workflow run from the PR's *Checks* tab, then *Summary*): `dorny/test-reporter` turns the `.trx` files into the `Unit tests report` / `Integration tests report` tables, which list every failed test with its name, the assertion message (expected and actual value, and for HTTP checks the response body) and the stack trace.
- **The job log** shows the same failures in the test step; with `ForwardResourceLogs` the integration log also contains the output of the Web API, the payment simulator and the containers.
- **Artifacts** of the run: `unit-test-results` and `integration-test-results` hold the `.trx` file and the HTML report. When the integration job fails, `integration-test-results/containers` also holds `docker ps -a` and the log of each container (SQL Server, Mailpit).