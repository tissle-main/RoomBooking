# RoomBooking WebAPI — специфікація поточної логіки

> Документ описує поведінку **як вона реалізована в коді** станом на коміт `8427972` (master).
> Це не бажана поведінка, а фактична. Місця, де фактична поведінка виглядає як помилка або прогалина, зібрані окремо в розділі [12. Виявлені прогалини та ризики](#12-виявлені-прогалини-та-ризики).

---

## Зміст

1. [Архітектура і конвеєр запиту](#1-архітектура-і-конвеєр-запиту)
2. [Модель даних](#2-модель-даних)
3. [Формат помилок](#3-формат-помилок)
4. [Автентифікація](#4-автентифікація)
5. [Кімнати](#5-кімнати)
6. [Бронювання](#6-бронювання)
7. [Оплата](#7-оплата)
8. [Webhook платіжного провайдера](#8-webhook-платіжного-провайдера)
9. [Email outbox](#9-email-outbox)
10. [Конфігурація і старт застосунку](#10-конфігурація-і-старт-застосунку)
11. [Зведення інваріантів](#11-зведення-інваріантів)
12. [Виявлені прогалини та ризики](#12-виявлені-прогалини-та-ризики)
13. [Технічні роботи (maintenance windows)](#13-технічні-роботи-maintenance-windows)

---

## 1. Архітектура і конвеєр запиту

- ASP.NET Core Minimal API + Mediator (source-generated, `Scoped`) + ErrorOr + FluentValidation + EF Core (SQL Server) + ASP.NET Identity.
- Функціональність розбита на «фічі» (`FeatureProvider`), які реєструються в такому порядку: Serilog → Auth → EndpointExplorer → Rooms → Bookings → Payment → ExchangeRates → Email → Search ([DIContainer.cs](../RoomBooking.WebAPI/DIContainer.cs)).
- Оркестрація — .NET Aspire (`RoomBooking.AppHost`): SQL Server, Mailpit (SMTP), Meilisearch (пошук кімнат), WebAPI, PaymentSimulator.

### Порядок обробки HTTP-запиту

```
HTTPS redirection
→ Serilog request logging
→ Authentication (JWT Bearer) → Authorization (RequireAuthorization на ендпоінті)
→ Endpoint → IMediator.Send
   → ValidationBehavior     (FluentValidation; помилки → 422)
   → AuthorizedBehavior     (лише для IAuthorizedBehaviorMessage; підтягує UserEntity з БД; немає → 401)
   → Handler
→ ErrorOr → IResult (ToHttpResult)
```

Правила перетворення результату (`ErrorExtensions.ToHttpResult`):

| Результат handler-а | HTTP |
|---|---|
| Успіх, тип значення `Unit` | `204 No Content` |
| Успіх, інше значення | `200 OK` + JSON |
| Помилка | `ProblemDetails` (див. розділ 3) |

Винятки: `POST /api/bookings/pay` повертає `202 Accepted`, `GET .../calendar.ics` і `GET /api/payments/export` повертають файл.

### Поточний час

- Увесь API читає «зараз» лише з `TimeProvider`: у DI зареєстровано `TimeProvider.System` (`TryAddSingleton`, [DIContainer.cs](../RoomBooking.WebAPI/DIContainer.cs)). `DateTime.UtcNow` / `DateTimeOffset.UtcNow` у коді API не використовуються.
- `now` у цій специфікації — це `TimeProvider.GetUtcNow().UtcDateTime` (UTC). Кожен handler бере його **один раз** на початку і використовує для всіх перевірок запиту; окремо читається лише час завершення після виклику провайдера (`attempt.CompletedAt`).
- Через `TimeProvider` працюють: створення, скасування, оплата бронювання та список активних бронювань (межі холду), webhook (`PaymentTime`, `CompletedAt`, `ReceivedAt`, прострочення холду) і перевірка свіжості його підпису, refresh-токени (видача `ExpiresAt` і перевірка при оновленні), `expires` access-токена при видачі (перевірку терміну дії при запиті виконує middleware JwtBearer), фабрики листів (`CreatedAt`, `NextAttemptAt`), `EmailOutboxWorker` (його `PeriodicTimer`, вибір листів і backoff), `DTSTAMP` у `.ics`.
- Тести підміняють годинник на `FakeTimeProvider` (`RoomBooking.Testing.TestClock`) і перевіряють правила часу в точні моменти — наприклад, рівно в момент закінчення холду (`PendingPaymentExpireAt ≤ now` — холд уже прострочено).

### AuthorizedBehavior

- Бере `ClaimsPrincipal` з `HttpContext`, шукає користувача через `UserManager.GetUserAsync` (claim `sub` → NameIdentifier).
- Якщо токен валідний, але користувача в БД немає → `401 Unauthorized`.
- Знайдений `UserEntity` прикріплюється до повідомлення (`message.User`) через `ConditionalWeakTable`.

---

## 2. Модель даних

### 2.1 Сутності

**Room** (`Rooms`)

| Поле | Тип | Обмеження |
|---|---|---|
| `Id` | Guid | PK, UUIDv7 |
| `Name` | string | required, ≤ 100 |
| `IsFree` | bool | required. `true` — бронювання не потребує оплати |
| `Capacity` | int | required, check `CK_Rooms_Capacity`: `≥ 1`. Кімнати, створені до появи поля, отримали `4` |

Ціни у кімнати **немає**.

**RoomEquipment** (`RoomEquipment`) — обладнання кімнати

| Поле | Тип | Обмеження |
|---|---|---|
| `RoomId` | Guid | PK (разом із `Code`), FK → Room, cascade delete |
| `Code` | string ≤ 32 | PK (разом із `RoomId`); ім'я елемента фіксованого enum `RoomEquipmentCode`: `Camera`, `Screen`, `Microphone`, `Whiteboard`, `Speakerphone` |

Кожен код у кімнати щонайбільше один раз.

**Booking** (`Bookings`)

| Поле | Тип | Обмеження / зміст |
|---|---|---|
| `Id` | Guid | PK |
| `Title` | string | required, ≤ 100 |
| `StartTime`, `EndTime` | DateTimeOffset | required; при створенні нормалізуються в UTC |
| `Cancelled` | bool | прапорець скасування (ортогональний до стану оплати) |
| `PaymentState` | enum | `NotRequired=0`, `PendingPayment=1`, `PaymentSucceded=2`, `PaymentFailed=3` |
| `PendingPaymentExpireAt` | DateTime (UTC) | кінець «холду». Для безкоштовних бронювань лишається `0001-01-01` |
| `PaymentTime` | DateTime? | момент підтвердження оплати (час отримання webhook) |
| `RoomId` | Guid | FK → Room, cascade delete, індекс |
| `UserId` | Guid | FK → User, cascade delete |

**PaymentAttempt** (`PaymentAttempts`)

| Поле | Тип | Обмеження / зміст |
|---|---|---|
| `Id` | Guid | PK, UUIDv7. Використовується як `reference` і `Idempotency-Key` у провайдера |
| `BookingId` | Guid | FK → Booking, cascade, індекс; **фільтрований unique index** `IX_PaymentAttempts_BookingId_Pending` (`WHERE [Status] = 0`) — не більше однієї `Pending`-спроби на бронювання |
| `ProviderPaymentId` | string? | ≤ 100, **unique index** (NULL допускається до відповіді провайдера, а також після тайм-ауту провайдера — до відновлення спроби, див. 7.1) |
| `Amount` | decimal(18,2) | required |
| `Currency` | string | required, ≤ 3. Валюта, в якій провайдер списує `Amount` |
| `AmountTarget` | decimal(18,2) | nullable (див. нижче). Облікова сума в EUR (`PaymentAccounting.Currency`), зафіксована при створенні спроби (див. 7.3) |
| `ExchangeRate` | decimal(28,12) | nullable. Курс «1 `Currency` = `ExchangeRate` EUR»; для EUR — `1` |
| `ExchangeRateDate` | date | nullable. Дата курсу з відповіді провайдера курсів (може бути раніше за дату платежу — вихідні, свята); для EUR — дата створення спроби (UTC) |
| `ExchangeRateSource` | string(50) | nullable. `Frankfurter:blended`, `Frankfurter:{providers}`, `Fixed` або `Identity` (EUR). Чотири поля конвертації заповнені всі або жодне (`CK_PaymentAttempts_Conversion_WholeOrNone`). Нова спроба завжди має всі; `NULL` — лише стара спроба не в EUR, створена до збереження курсів: її сума в EUR невідома (міграція `FillLegacyPaymentConversion`; старі спроби в EUR вона заповнила курсом `1`, `AmountTarget = Amount`, джерелом `Identity` і датою створення) |
| `Status` | enum | `Pending=0`, `Succeeded=1`, `Failed=2` |
| `CreatedAt`, `CompletedAt` | DateTime / DateTime? | |
| `FailureReason` | string? | ≤ 1000 |
| `RowVersion` | rowversion | **оптимістична конкурентність** |

**PaymentWebhookEvent** (`PaymentWebhookEvents`)

| Поле | Тип | Обмеження / зміст |
|---|---|---|
| `ProviderEventId` | string | **PK**, ≤ 100 — гарантія ідемпотентності webhook |
| `PaymentAttemptId` | Guid | FK → PaymentAttempt, cascade, індекс |
| `Type` | string | ≤ 50 (`payment.succeeded` / `payment.failed`) |
| `Outcome` | enum | `Applied=0`, `Ignored=1` |
| `ReceivedAt` | DateTime | |

**EmailOutbox** (`EmailOutbox`)

| Поле | Тип | Обмеження |
|---|---|---|
| `Id` | Guid | PK, UUIDv7 |
| `Recipient` | string | ≤ 320 |
| `Subject` | string | ≤ 998 |
| `Body` | string | required |
| `CreatedAt`, `NextAttemptAt` | DateTime | індекс `(SentAt, NextAttemptAt)` |
| `SentAt` | DateTime? | `NULL` = ще не відправлено |
| `Attempts` | int | кількість невдалих спроб |
| `LastError` | string? | ≤ 4000 (обрізається) |
| `ClaimId`, `ClaimedUntil` | Guid?, DateTime? | закріплення за воркером, що зараз надсилає лист (див. 9.2); `NULL` — ніхто не тримає |

**MaintenanceWindow** (`MaintenanceWindows`) — період технічних робіт у кімнаті, імпортований із сервісу служби експлуатації (див. 13)

| Поле | Тип | Обмеження / зміст |
|---|---|---|
| `Id` | Guid | PK |
| `ExternalId` | string | ≤ 200, **unique index** (порівняння без урахування регістру, як у колації БД) — id вікна в зовнішньому сервісі |
| `RoomId` | Guid | FK → Room, cascade. Зв'язок налаштовано лише з боку вікна: у `Room` навігації немає |
| `StartTime`, `EndTime` | DateTimeOffset | UTC; `EndTime > StartTime`. Індекс `(RoomId, StartTime, EndTime)` |
| `ImportedAt` | DateTime (UTC) | час імпорту, який востаннє створив або підтвердив вікно |

**RefreshToken** (`RefreshTokens`)

| Поле | Тип | Обмеження |
|---|---|---|
| `Id` | Guid | PK |
| `Value` | string | ≤ 128, зберігається у відкритому вигляді, **без унікального індексу** |
| `ExpiresAt` | DateTime | |
| `UserId` | Guid | FK → User, cascade |

**User / Role** — стандартні ASP.NET Identity (`IdentityUser<Guid>`, `IdentityRole<Guid>`). `UserName = Email`.

### 2.2 Похідні поняття (обчислюються, не зберігаються)

| Поняття | Визначення |
|---|---|
| **Холд прострочено** | `PaymentState ∈ {PendingPayment, PaymentFailed}` ∧ `PendingPaymentExpireAt ≤ now` |
| **Активне бронювання** (займає слот) | `¬Cancelled` ∧ (`NotRequired` ∨ `PaymentSucceded` ∨ (`PendingPayment` ∧ `PendingPaymentExpireAt > now`)) |
| **Перетин інтервалів** | `A.Start < B.End` ∧ `A.End > B.Start` (напіввідкриті інтервали `[Start, End)`; суміжні бронювання дозволені) |

> Зверніть увагу: `PaymentFailed` **не входить** в «активне», навіть якщо холд ще не прострочений: невдала оплата звільняє період, і його може забронювати інший користувач. Тому повторна оплата і підтвердження success-ом перевіряють, що період не зайняв хтось інший (див. 7.1, 8.3).

Визначення «активного бронювання» одне для створення бронювання, оплати і webhook-а: `BookingQueries.OccupyingPeriod` / `OccupyingPeriodOf` ([BookingQueries.cs](../RoomBooking.WebAPI/Features/Bookings/BookingQueries.cs)); `OccupyingPeriodOf` виключає саме бронювання, що перевіряється.

### 2.3 Машина станів `Booking.PaymentState`

```mermaid
stateDiagram-v2
    [*] --> NotRequired: create (room.IsFree)
    [*] --> PendingPayment: create (!room.IsFree)\nhold = now + 15 хв
    PendingPayment --> PaymentFailed: провайдер не прийняв платіж (pay)\nабо webhook payment.failed
    PaymentFailed --> PendingPayment: новий pay (холд не прострочено,\nперіод не зайнятий іншим)
    PendingPayment --> PaymentSucceded: webhook payment.succeeded\n(¬Cancelled, холд не прострочено,\nперіод не зайнятий іншим)
    PaymentFailed --> PaymentSucceded: webhook payment.succeeded\n(¬Cancelled, холд не прострочено,\nперіод не зайнятий іншим)
    NotRequired --> [*]
    PaymentSucceded --> [*]
```

- `Cancelled` — окремий прапорець, може стати `true` з `NotRequired`, `PaymentSucceded`, а також з `PendingPayment`/`PaymentFailed`, поки холд не прострочено. Повернення з `Cancelled = true` немає.
- Холд **ніколи не продовжується** (нова спроба оплати не зсуває `PendingPaymentExpireAt`).
- Тайм-аут провайдера (`Payment.ProviderTimeout`) і невідомий результат (`Payment.ProviderResultUnknown`: розрив з'єднання, 5xx, 408/409/429, відповідь без id платежу) стан бронювання **не змінюють** — провайдер міг платіж прийняти, бронювання лишається `PendingPayment`.
- Бронювання ніколи не видаляються; прострочені холди лишаються в БД у стані `PendingPayment`/`PaymentFailed`.

### 2.4 Машина станів `PaymentAttempt.Status`

```mermaid
stateDiagram-v2
    [*] --> Pending: pay (до виклику провайдера)
    Pending --> Failed: провайдер відхилив створення\nабо webhook payment.failed
    Pending --> Succeeded: webhook payment.succeeded
    Failed --> Succeeded: webhook payment.succeeded
    Succeeded --> [*]
```

- `Succeeded` — термінальний: повторний success → `Ignored`; failure після success → `Ignored`.
- `Failed → Succeeded` дозволено (success «перемагає» failure).
- Після тайм-ауту провайдера спроба лишається `Pending` без `ProviderPaymentId` (провайдер міг платіж прийняти) і відновлюється наступним pay з тим самим `Idempotency-Key` (див. 7.1).
- Міграція `AddPendingPaymentAttemptIndex` перед створенням унікального індексу переводить зайві `Pending`-спроби одного бронювання (усі, крім найновішої) у `Failed` з `FailureReason = "Superseded by a newer pending attempt of the same booking."`; success для такої спроби webhook усе одно застосує (`Failed → Succeeded`).

---

## 3. Формат помилок

Усі помилки — `application/problem+json` (RFC 7807). До кожного ProblemDetails додається розширення `instance: "<METHOD> <PATH>"`.

### Мапінг типів ErrorOr → HTTP

| ErrorType | HTTP |
|---|---|
| `Failure` | 400 |
| `Validation` | 422 |
| `Conflict` | 409 |
| `NotFound` | 404 |
| `Unauthorized` | 401 |
| `Forbidden` | 403 |
| Custom `503` (`ErrorExtensions.ServiceUnavailableErrorType`) | 503 |
| `Error.Custom` з типом 400–599 | цей статус (502, 504 — помилки сервісу технічних робіт, див. 13) |
| інше | 500 |

### Правила збору кількох помилок

- **Усі помилки — Validation** → `HttpValidationProblemDetails`, статус 422, `errors` — словник `{ <ключ>: [<description>, …] }`:
  - ключ — **ім'я поля** в JSON-нотації (camelCase, кожен сегмент вкладеного шляху: `email`, `period.startTime`). `ValidationBehavior` кладе ім'я властивості FluentValidation у metadata помилки (`PropertyName`);
  - помилка без поля (напр. `Payment.WebhookPayloadInvalid` з handler-а) — ключ = `error.Code`;
  - помилки з однаковим ключем групуються: під полем — усі його повідомлення в порядку правил. Кілька полів з однаковим кодом валідатора (порожні `email` і `password` → двічі `NotEmptyValidator`) дають окремі записи, а не 500.

  Приклад (register з порожніми email і паролем):
  ```json
  { "status": 422, "errors": { "email": ["'Email' must not be empty.", "…"], "password": ["'Password' must not be empty.", "…"] } }
  ```
- **Інакше** → статус/title/detail беруться з першої помилки, решта кладуться в `extensions` під ключами `"0"`, `"1"`, … (кожна — вкладений ProblemDetails).
- Порожній список помилок → `Error.Unexpected` → 500.

### Каталог доменних кодів

| Код | Тип → HTTP | Де виникає |
|---|---|---|
| `Auth.UserExists` | Conflict → 409 | register |
| `Auth.UserNotFound` | NotFound → 404 | login |
| `Auth.InvalidPassword` | Failure → 400 | login |
| `Auth.UserLockedOut` / `Auth.UserNotAllowed` / `Auth.Requires2FA` | Failure → 400 | login (фактично не досяжні — lockout вимкнено, 2FA немає) |
| Identity-коди (`DuplicateUserName`, `PasswordTooShort`…) | Failure → 400 | register |
| `Room.NotFound` | NotFound → 404 | create booking, active bookings |
| `Booking.NotFound` | NotFound → 404 | cancel, pay, calendar |
| `Booking.AccessDenied` | Forbidden → 403 | cancel, pay, calendar |
| `Booking.Overlaps` | Conflict → 409 | create booking |
| `Booking.RoomBusy` | Conflict → 409 | create booking, pay, webhook (кімнату довше за 5 с тримають інші запити; можна повторити) |
| `Booking.CannotBePaid` | Conflict → 409 | pay |
| `Booking.RoomUnderMaintenance` | Conflict → 409 | create booking, pay (період перетинає вікно технічних робіт кімнати) |
| `Booking.SlotTaken` | Conflict → 409 | pay (період зайняв інший після невдалої оплати) |
| `Booking.CannotBeCancelled` | Conflict → 409 | cancel |
| `Booking.CannotBeDownloaded` | Conflict → 409 | calendar |
| `Booking.UserEmailMissing`, `Booking.RoomMissing` | — | оголошені, **не використовуються** |
| `Payment.InProgress` | Conflict → 409 | pay |
| `Payment.ProviderUnavailable` | Failure → 400 | pay |
| `Payment.ProviderTimeout` | Failure → 400 | pay (провайдер не відповів вчасно; повторіть запит, щоб відновити ту саму спробу) |
| `Payment.ProviderResultUnknown` | Failure → 400 | pay (з'єднання обірвалося, провайдер відповів помилкою сервера чи «не зараз», або відповідь без id платежу; повторіть запит, щоб відновити ту саму спробу) |
| `Payment.NotFound` | NotFound → 404 | webhook |
| `Payment.WebhookSignatureInvalid` | Unauthorized → 401 | webhook |
| `Payment.WebhookPayloadInvalid` | Validation → 422 | webhook |
| `Payment.ConcurrentUpdate` | Conflict → 409 | webhook |
| `Payment.AmountOutOfRange` | Validation → 422 | pay (сума в EUR після конвертації не вміщується в `decimal(18,2)`) |
| `ExchangeRate.UnsupportedCurrency` | Validation → 422 (ключ `currency`) | pay (для валюти немає курсу до облікової валюти) |
| `ExchangeRate.ProviderUnavailable` | Failure → 400 | pay (курс не отримано: провайдер курсів недоступний, тайм-аут, неочікувана відповідь) |
| `Maintenance.SourceUnavailable` | Custom → 502 | import (сервіс недоступний або відповів не-2xx) |
| `Maintenance.SourceTimeout` | Custom → 504 | import (немає повної відповіді за `Maintenance:TimeoutSeconds`) |
| `Maintenance.SourceResponseInvalid` | Custom → 502 | import (відповідь не є коректним повним списком; по одній помилці на проблему, до 20) |
| `Maintenance.ImportInProgress` | Conflict → 409 | import (інший імпорт триває довше за 5 с) |
| `Email.SmtpNotConfigured`, `Email.DeliveryFailed` | — | лише внутрішньо, у `EmailOutbox.LastError` |
| `Search.Unavailable` | Custom → 503 | пошук кімнат, перебудова індексу (Meilisearch не відповідає, тайм-аут, індексу `rooms` немає) |
| `UnknownEquipment` | Validation → 422 (ключ `equipment[i]`) | пошук кімнат (невідомий код обладнання) |

> JSON-серіалізація enum-ів — **числами** (`JsonStringEnumConverter` глобально не підключено). Виняток — `RoomEquipmentCode`: пишеться іменем (`"Camera"`), бо атрибут `[JsonConverter]` стоїть на самому enum.

---

## 4. Автентифікація

### 4.1 Загальні правила

- Схема — JWT Bearer, HMAC-SHA256, ключ/issuer/audience/термін — секція `Jwt` (`Issuer`, `Audience`, `Key`, `ExpireMinutes`; усі required, валідація на старті).
- Валідуються issuer, audience, підпис, lifetime; **`ClockSkew = 0`**.
- Claims access-токена: `sub` = UserId, `email`, ролі (`ClaimTypes.Role`). Ролі `Accountant` і `Admin` створюються міграціями; їх отримують лише облікові записи, які створює старт застосунку (див. розділ 10), або ті, кому роль видали в БД.
- Refresh-токен: 128 символів base64 від 128 криптовипадкових байтів; термін — `RefreshToken:ExpireDays`.
- Refresh-токен віддається **лише в cookie** `refresh-token`: `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/api/auth/refresh-token`, `Expires = ExpiresAt`.
- Політика паролів (і Identity, і regex валідатора): мінімум 8 символів, щонайменше одна мала, одна велика літера, одна цифра; regex `^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)[A-Za-z\d]{8,}$` — **дозволені лише латинські літери та цифри**, спецсимволи заборонені.
- Email має бути унікальним (`RequireUniqueEmail`). Lockout при невдалих спробах **вимкнено**.

### 4.2 `POST /api/auth/register` — анонімно

Тіло: `{ "email": string, "password": string }`

| Крок | Перевірка | Результат при порушенні |
|---|---|---|
| 1 | `email` не порожній, валідний email | 422 |
| 2 | `password` не порожній, відповідає regex | 422 (`Password must contain at least 8 characters, …`) |
| 3 | користувача з таким email ще немає | 409 `Auth.UserExists` |
| 4 | `UserManager.CreateAsync` успішний | 400 з Identity-кодами |

Успіх: `204 No Content`. Токени **не** видаються — треба окремо викликати login.

### 4.3 `POST /api/auth/login` — анонімно

Тіло: `{ "email", "password" }` (та сама валідація, що й у register — тобто пароль у неправильному форматі дає 422, а не 400).

1. Користувача не знайдено → `404 Auth.UserNotFound` (повідомлення містить email).
2. `CheckPasswordSignInAsync` (без lockout) неуспішний → `400` (`Auth.InvalidPassword` тощо).
3. Створюється **новий** refresh-токен у БД (попередні токени користувача не чіпаються — кілька сесій паралельно).
4. Генерується access-токен.
5. Refresh-токен ставиться в cookie.

Успіх `200`: `{ "user": { "email" }, "accessToken": string }`.

### 4.4 `PUT /api/auth/refresh-token` — анонімно (за cookie)

1. Немає cookie `refresh-token` → 401.
2. Токен не знайдено в БД або `now > ExpiresAt` → 401.
3. **Ротація**: старий токен видаляється (окремий `SaveChanges`), створюється новий + новий access-токен, cookie перезаписується.

Успіх `200`: `{ "user": { "email" }, "accessToken" }`.

Реюз уже використаного токена → 401 (його просто немає в БД); детекції крадіжки / відкликання всієї сім'ї токенів немає. Logout-ендпоінта немає. Прострочені токени з БД не прибираються.

### 4.5 `POST /api/auth/generate-tokens` — **лише в середовищі `Testing`**, анонімно

Приймає в тілі довільний `UserEntity`, видає для нього токени (refresh у тілі відповіді, не в cookie). Призначено для інтеграційних тестів.

---

## 5. Кімнати

### `GET /api/rooms` — **анонімно**

Повертає всі кімнати з БД без фільтрів і пагінації: `[{ "id", "name", "isFree", "capacity", "equipment": ["Camera", "Screen"] }]` (коди обладнання впорядковані за enum).

Початкові дані (seed на кожному старті): кожна демо-кімната додається, якщо кімнати з такою назвою ще немає, — і в порожню, і в наявну БД; наявні кімнати (зокрема змінені демо-кімнати) не чіпаються.

| Назва | Місць | Обладнання | Оплата |
|---|---|---|---|
| `Room 1` | 4 | — | безкоштовна |
| `Room 2`, `Room 3` | 4 | — | платні |
| `Орбіта` | 10 | Camera, Screen, Microphone | платна |
| `Комета` | 6 | Camera, Screen | платна |
| `Галактика` | 12 | Screen, Whiteboard | платна |
| `Сатурн` | 16 | Camera, Screen, Microphone, Speakerphone | безкоштовна |
| `Зеніт` | 4 | Whiteboard | платна |

Створення/редагування/видалення кімнат через API немає.

### 5.1 `GET /api/rooms/search?name=&minCapacity=&equipment=Camera&equipment=Screen&isFree=` — **анонімно**

Шукає в індексі Meilisearch `rooms`, **не в БД**: результат актуальний на момент останньої перебудови індексу (5.2).

| Параметр | Зміст | Валідація (422) |
|---|---|---|
| `name` | назва кімнати; допускається невелика помилка (типова толерантність Meilisearch: 1 помилка для слів від 5 символів, 2 — від 9). Порожній/відсутній — усі кімнати | ≤ 100 символів |
| `minCapacity` | кімната вміщує щонайменше стільки людей | `≥ 1` |
| `equipment` | код обладнання, параметр повторюється; кімната має мати **кожен** переданий код | лише імена `RoomEquipmentCode`, регістр не важливий; числа не приймаються |
| `isFree` | `true` — лише безкоштовні кімнати, `false` — лише платні; без параметра — і ті, й інші | `true`/`false` (інше значення — 400 від прив'язки параметра) |

Усі задані умови поєднуються через `AND`. Фільтр Meilisearch: `capacity >= N AND equipment = "Camera" AND equipment = "Screen" AND isFree = true` (по одній умові на код, дублікати прибираються; `isFree` — лише якщо параметр передано).

Успіх `200`: `[{ "id", "name", "isFree", "capacity", "equipment" }]` у порядку релевантності, не більше 100.

Meilisearch недоступний (немає з'єднання, `MeilisearchCommunicationError`/`HttpRequestException`, відповідь довша за `Search:RequestTimeout`, індексу `rooms` ще немає, або індекс має застарілі налаштування й відхиляє фільтр — `invalid_search_filter`, напр. `isFree` ще не filterable) → `503 Search.Unavailable`, не 500. Решта API від Meilisearch не залежить: WebAPI стартує без нього (AppHost не чекає на Meilisearch), health-check Meilisearch вимкнено, бронювання й розклад працюють.

Приклад (DoD): `?minCapacity=8&equipment=Camera&equipment=Screen` на демо-даних повертає `Орбіта` (10, Camera+Screen, платна) і `Сатурн` (безкоштовна), але не `Комета` (6 місць) і не `Галактика` (лише Screen); з `&isFree=false` — лише `Орбіта`, з `&isFree=true` — лише `Сатурн`; `?name=Орбта` знаходить `Орбіта`.

### 5.2 `POST /api/search/rooms/rebuild` — JWT, роль `Admin`

Читає всі кімнати з БД і атомарно замінює індекс `rooms`:

1. Створюється тимчасовий індекс `rooms_tmp_<guid>` (свій для кожної перебудови, тож дві одночасні перебудови — два інстанси WebAPI на старті — не заважають одна одній) з налаштуваннями `searchableAttributes: [name]`, `filterableAttributes: [capacity, equipment, isFree]`, типова толерантність до помилок.
2. У нього додаються документи `{ id, name, capacity, equipment: [string], isFree }`; кожна задача Meilisearch очікується (`Search:TaskTimeout`), неуспішна задача — виняток.
3. `swapIndexes(rooms, rooms_tmp_…)`; якщо `rooms` ще немає — swap із `rename: true`. Якщо обраний варіант не вдався (інша перебудова встигла створити/замінити `rooms`), один раз пробується інший.
4. Тимчасовий індекс (тепер зі старими даними) видаляється.

Пошук бачить або старий, або повний новий індекс; змінені кімнати оновлюються, видалені зникають, повторна перебудова не дублює результати.

Успіх `200`: `{ "rooms": <кількість кімнат в індексі> }`. Без токена → 401, без ролі `Admin` → 403, Meilisearch недоступний → `503 Search.Unavailable`.

Інші тригери перебудови:
- команда Aspire `rebuild-search-index` («Rebuild search index») на ресурсі WebAPI: AppHost входить як адміністратор (`Admin:Email` + параметр `admin-password`) і викликає цей ендпоінт; команда є лише коли адміністратора налаштовано;
- `RoomSearchIndexInitializer` (`BackgroundService`) після старту: якщо індексу `rooms` немає **або його `searchableAttributes`/`filterableAttributes` (як множини) відрізняються від очікуваних** — повністю перебудовує його (не лише налаштування: у документах старого індексу може не бути нових полів, як `isFree`); якщо індекс актуальний — не чіпає. Тож індекс, побудований до появи фільтра `isFree`, оновлюється на першому старті нової версії без ручного кроку; до того пошук із `isFree` дає 503. Поки Meilisearch не відповідає, повторює з паузою 2 с → … → 1 хв. Помилки лише логуються, API вони не зупиняють. Періодичної перебудови немає.

---

## 6. Бронювання

Усі ендпоінти цього розділу вимагають JWT (`RequireAuthorization`) і проходять `AuthorizedBehavior`.

### 6.1 `POST /api/bookings/new` — створити бронювання

Тіло: `{ "title": string, "startTime": DateTimeOffset, "endTime": DateTimeOffset, "roomId": Guid }`

**Валідація (422):**
- `title` не порожній, ≤ 100 символів;
- `startTime < endTime`.

Не перевіряється: що початок у майбутньому, максимальна/мінімальна тривалість, кратність слотам, робочі години.

**Логіка** (кроки 1–8 — одна транзакція, див. «Паралельні запити» нижче):
1. Кімнату не знайдено → `404 Room.NotFound`.
2. `UserId` = поточний користувач.
3. `PaymentState = room.IsFree ? NotRequired : PendingPayment`.
4. Для `PendingPayment`: `PendingPaymentExpireAt = now + 15 хв` (константа в коді).
5. `StartTime`/`EndTime` переводяться в UTC.
6. Період перетинає вікно технічних робіт кімнати (`MaintenanceQueries.OverlapsMaintenance`, ті самі напіввідкриті інтервали) → `409 Booking.RoomUnderMaintenance`. Бронювання, що починається рівно в кінці вікна, дозволене.
   Далі — перевірка перетину з **активними** бронюваннями тієї ж кімнати (див. 2.2) → `409 Booking.Overlaps`.
   Скасовані, прострочені холди та `PaymentFailed` слот **не займають**.
7. Для безкоштовної кімнати в тій самій транзакції додається лист «Бронювання підтверджено» в outbox. Якщо в користувача немає email — `InvalidOperationException` → 500.
8. `SaveChanges`, commit.

**Паралельні запити.** Перший запит транзакції бере `UPDLOCK` на рядок кімнати (`SELECT … FROM Rooms WITH (UPDLOCK, ROWLOCK)`), і блокування тримається до commit. Запити на ту саму кімнату — з будь-якого екземпляра API, бо блокування живе в SQL Server — виконуються по черзі: наступний бачить бронювання попереднього і отримує `409 Booking.Overlaps`. Запити на інші кімнати не чекають. З 20 одночасних запитів на один слот проходить рівно один.
Чекати на блокування запит може не довше `LOCK_TIMEOUT` = 5000 мс (`RoomLock.TimeoutMilliseconds`); далі — `409 Booking.RoomBusy`, транзакція відкочується, нічого не зберігається. Звичайне очікування — мілісекунди, тож `RoomBusy` означає перевантажену БД або завислу транзакцію, і клієнт може повторити запит.
Це одне правило для всіх операцій, що займають період (`RoomLock.ExecuteUnderRoomLockAsync`): створення бронювання, повторна оплата (7.1) і success-webhook (8.3) перевіряють і займають період в одній транзакції під блокуванням рядка тієї самої кімнати. Під блокуванням не викликаються зовнішні сервіси (курс валют, провайдер оплати).

Успіх `200` (не 201): `BookingDto` = `{ "id", "title", "startTime", "endTime", "cancelled", "roomId", "userId" }`. Стан оплати та термін холду в DTO **не віддаються**.

**Конкурентність:** див. «Паралельні запити» вище.

### 6.2 `GET /api/bookings/active?roomId={guid}&day={yyyy-MM-dd}` — активні бронювання кімнати за день

1. Кімнату не знайдено → `404 Room.NotFound`.
2. День трактується як **UTC-доба** `[day 00:00Z, day+1 00:00Z)`; береться кожне активне бронювання, що перетинає цю добу.
3. Результат — один масив, відсортований за `startTime`, поліморфний JSON із дискримінатором `$type`:
   - власні бронювання поточного користувача → `{ "$type": "booking", id, title, startTime, endTime, cancelled, roomId, userId }`;
   - чужі → `{ "$type": "bookingPeriod", startTime, endTime }` (без назви, id і власника — приватність);
   - вікна технічних робіт, що перетинають добу → `{ "$type": "maintenancePeriod", startTime, endTime, "reason": "Технічні роботи" }`.

Відсутні/невалідні `roomId` чи `day` → помилка біндингу Minimal API (400, не ProblemDetails з доменним кодом).

### 6.3 `PATCH /api/bookings/{id}` — скасувати бронювання

1. Не знайдено → `404 Booking.NotFound`.
2. Чуже → `403 Booking.AccessDenied`.
3. Холд прострочено (`PendingPayment`/`PaymentFailed` ∧ `PendingPaymentExpireAt ≤ now`) → `409 Booking.CannotBeCancelled`.
4. `Cancelled = true` → `204`.

Особливості:
- Повторне скасування вже скасованого — знову `204` (ідемпотентно).
- Скасування **оплаченого** бронювання дозволене; повернення коштів, лист користувачу чи підтримці **не ініціюються**.
- Скасування під час незавершеної спроби оплати дозволене; спроба лишається `Pending` (див. 8.4 — пізній success).
- Скасування бронювання з минулого дозволене (перевірки часу немає).

### 6.4 `GET /api/bookings/{id}/calendar.ics` — завантажити iCalendar

1. Не знайдено → 404; чуже → 403.
2. Скасоване (`Cancelled`) або неоплачене (`PaymentState ∉ {NotRequired, PaymentSucceded}`, тобто `PendingPayment` чи `PaymentFailed`) → `409 Booking.CannotBeDownloaded`. Як і для оплати й скасування, це «неможливо в поточному стані бронювання», а не помилка запиту.
3. Відповідь: `text/calendar`, файл `booking-{id}.ics`, одна подія `VEVENT`: `UID = booking.Id`, `SUMMARY = title`, `LOCATION = room.Name`, `DTSTART/DTEND` в UTC, `DTSTAMP` (момент створення файлу) = `now` з `TimeProvider` (Ical.Net сам читав би системний годинник).

---

## 7. Оплата

### 7.1 `POST /api/bookings/pay` — ініціювати оплату

Тіло: `{ "bookingId": Guid, "price": decimal, "currency": string }`

**Валідація (422)** — до конвертації і до виклику провайдера: `0.01 ≤ price`, не більше 2 знаків після коми (нулі в кінці не рахуються: `100.50` = `100.5`) і не більше 16 цифр до коми — рівно те, що зберігає `decimal(18,2)`, тож провайдер і бухгалтерія бачать одну й ту саму суму (`100.005` → `422`, а не `100.005` у провайдера і `100.01` у БД); `currency` — рівно 3 великі латинські літери (`^[A-Z]{3}$`). Чи є для валюти курс, перевіряє провайдер курсів (крок 5c, `422 ExchangeRate.UnsupportedCurrency`).

> **Сума і валюта задаються клієнтом** — сервер не має ціни кімнати й ніяк не звіряє суму.

**Логіка** (`now` — див. [«Поточний час»](#поточний-час)):

| # | Перевірка / дія | Результат |
|---|---|---|
| 1 | бронювання існує | інакше `404 Booking.NotFound` |
| 2 | належить користувачу | інакше `403 Booking.AccessDenied` |
| 3 | `¬Cancelled` ∧ `PaymentState ∈ {PendingPayment, PaymentFailed}` ∧ холд не прострочено | інакше `409 Booking.CannotBePaid` |
| 3a | якщо `Pending`-спроби ще немає — конвертація в облікову валюту EUR (див. 7.3): для `EUR` курс не запитується; інакше курс береться у провайдера курсів. Робиться **до** блокування кімнати. Якщо курсу немає, нічого не зберігається і провайдер оплати не викликається | `422 ExchangeRate.UnsupportedCurrency` / `400 ExchangeRate.ProviderUnavailable`; сума в EUR більша за `9 999 999 999 999 999.99` (курс > 1) → `422 Payment.AmountOutOfRange` (поле `price`), нічого не зберігається і провайдер не викликається |
| 3b | **кроки 4–6 — одна транзакція під блокуванням кімнати** (як у 6.1, «Паралельні запити»): бронювання перечитується і крок 3 перевіряється знову | блокування не отримано за 5 с → `409 Booking.RoomBusy`, нічого не зберігається |
| 4 | період бронювання не зайнятий **іншим** активним бронюванням (`OccupyingPeriodOf`, див. 2.2) — після `PaymentFailed` його міг забронювати інший користувач. Під блокуванням створення бронювання на цей період і success-webhook іншого бронювання чекають, тож перевірка і заняття періоду (крок 6) не перетинаються з ними | інакше `409 Booking.SlotTaken`, спроба не створюється |
| 4a | період не перетинає вікно технічних робіт кімнати (вікно могли імпортувати після створення бронювання). Як і крок 4, перевіряється також при відновленні спроби (5b) | інакше `409 Booking.RoomUnderMaintenance`, спроба не створюється |
| 5 | шукається `Pending`-спроба бронювання: | |
| 5a | є, і в неї вже є `ProviderPaymentId` — платіж зареєстровано у провайдера | `409 Payment.InProgress` |
| 5b | є, але без `ProviderPaymentId` — попередній виклик провайдера завершився тайм-аутом, розривом з'єднання чи падінням процесу, або паралельний запит її щойно створив | **відновлення**: крок 7 для цієї спроби (з її `Amount`/`Currency` і зафіксованою `AmountTarget`, не з нового запиту; курс заново не запитується) |
| 5c | немає, але була до блокування (провайдер її тим часом відхилив, курс не отримано) | `409 Payment.InProgress` |
| 6 | створюється `PaymentAttempt{Status=Pending, Amount, Currency}` з полями конвертації кроку 3a (`AmountTarget`, `ExchangeRate`, …), `booking.PaymentState = PendingPayment` (бронювання знову займає період), **SaveChanges**, commit (до виклику провайдера — щоб кожен платіж провайдера можна було відстежити). Паралельні запити одного бронювання чекають один одного на блокуванні кімнати, тож другий знаходить спробу першого (5a/5b). Unique index `IX_PaymentAttempts_BookingId_Pending` лишається другим захистом: його порушення (SQL 2627/2601) відкочує транзакцію → `409 Payment.InProgress` | |
| 7 | після commit, **без** блокування кімнати: виклик провайдера `CreatePaymentAsync(attempt.Id, attempt.Amount, attempt.Currency)`; `attempt.Id` — `Idempotency-Key`, тож повтор для тієї ж спроби повертає той самий платіж провайдера | |
| 8a | результат невідомий — тайм-аут, розрив з'єднання, 5xx, 408/409/429, відповідь без id платежу (провайдер міг платіж прийняти) → спроба лишається `Pending` без `ProviderPaymentId`, бронювання не змінюється, нічого не зберігається | `400 Payment.ProviderTimeout` / `400 Payment.ProviderResultUnknown` |
| 8b | явна відмова провайдера (інший 4xx) → `attempt.Status = Failed`, `CompletedAt`, `FailureReason`; `booking.PaymentState = PaymentFailed`; SaveChanges | `400 Payment.ProviderUnavailable` |
| 8c | успіх → `attempt.ProviderPaymentId = …`; SaveChanges | `202 Accepted` |
| 9 | якщо SaveChanges кроку 8 ловить `DbUpdateConcurrencyException` (`RowVersion`: паралельний запит відновив ту саму спробу і зберіг першим) — спроба перечитується; той самий `ProviderPaymentId` → `202` з ним, інакше — помилка провайдера або `409 Payment.InProgress` | |

Відповідь `202`: `{ "attemptId": Guid, "providerPaymentId": string, "status": 0 }` (`0 = Pending`). Конвертація (7.3) — облікові дані: у відповідь не входить, зберігається лише в `PaymentAttempts`. Остаточний результат приходить пізніше webhook-ом; клієнт **не має ендпоінта**, щоб дізнатися статус оплати/бронювання.

**Паралельні та повторні запити** для одного бронювання:

| Ситуація | Відповіді | Спроб у БД |
|---|---|---|
| Два запити одночасно (подвійне натискання) | `202` з тією самою спробою, або `202` + `409 Payment.InProgress`, якщо другий прийшов, коли платіж уже зареєстровано | 1 |
| Повтор після `202` | `409 Payment.InProgress` | 1 |
| Повтор після `400 Payment.ProviderTimeout`, `400 Payment.ProviderResultUnknown` або обірваного з'єднання клієнта | `202` з **тією самою** спробою і тим самим `Idempotency-Key` | 1 |
| Повтор після `400 Payment.ProviderUnavailable` або webhook `payment.failed` | нова спроба (`202`), якщо холд діє і період ніхто не зайняв | 2 |

Збереження після виклику провайдера робиться з `CancellationToken.None`, щоб не втратити результат при розриві з'єднання. Сам виклик провайдера використовує токен запиту: якщо клієнт обірвав з'єднання, `OperationCanceledException` пробрасується, спроба лишається `Pending` без `ProviderPaymentId` і відновлюється наступним запитом (5b).

### 7.2 Клієнт провайдера (Simulator)

- Провайдер обирається `Payment:Provider` (зараз лише `Simulator`; невідоме значення → виняток на старті).
- `POST {SimulatorBaseUrl}/payments`, тіло `{ "reference": attemptId, "amount", "currency" }`, заголовок `Idempotency-Key: attemptId`.
- HTTP-клієнт проходить стандартний resilience-обробник Aspire ServiceDefaults (`AddStandardResilienceHandler`: повтори, тайм-аут спроби і загальний тайм-аут). Повтори відправляють той самий `Idempotency-Key`.
- Симулятор (`PaymentStore.Create`) закріплює ключ за платежем атомарно (`ConcurrentDictionary.GetOrAdd`): одночасні запити з тим самим `Idempotency-Key` — наприклад, подвійне натискання, що пройшло через два екземпляри API і після блокування кімнати відновлює ту саму спробу, — отримують один `PaymentId`. Запит без ключа щоразу створює новий платіж.
- Явна відмова — 4xx, крім 408/409/429 → `Payment.ProviderUnavailable`, спроба `Failed`.
- Результат невідомий — `HttpRequestException` (розрив з'єднання до або після того, як провайдер зареєстрував платіж; повтор з тим самим ключем безпечний в обох випадках), 5xx, 408/409/429, 2xx без `paymentId` або з тілом, яке не читається (`JsonException`) → `Payment.ProviderResultUnknown`, спроба лишається `Pending` і відновлюється наступним pay з тим самим ключем.
- Тайм-аут — `TimeoutRejectedException` (resilience-обробник) або `OperationCanceledException`/`TaskCanceledException` (`HttpClient.Timeout`), коли токен запиту **не** скасовано → `Payment.ProviderTimeout`. Скасування токена запиту (клієнт обірвав з'єднання) не перехоплюється.
- Помилка десеріалізації (`JsonException`) не перехоплюється → 500.

### 7.3 Конвертація в облікову валюту (EUR)

Клієнт платить у своїй валюті: провайдер оплати отримує `Amount`/`Currency` з запиту. Бухгалтерія веде облік у EUR (`PaymentAccounting.Currency`), тому при створенні спроби (крок 5c/6 у 7.1) сума один раз конвертується в EUR, і результат з усіма вхідними даними зберігається на `PaymentAttempt`.

- **Сервіс конвертації** від EUR не залежить: `ICurrencyConverter.ConvertAsync(amount, from, to)` працює для будь-якої пари; хендлер оплати передає `to = PaymentAccounting.Currency`. Поки облікова валюта завжди EUR, вона на спробі не зберігається. Якщо облік перейде на іншу валюту, це робиться одним релізом: міграція додає колонку `TargetCurrency` і заповнює наявні рядки значенням `EUR` (`defaultValue: "EUR"`), `CurrencyConversion.ApplyTo` її записує, `PayForBookingResponse.From` читає, і лише тоді змінюється `PaymentAccounting.Currency`. Міграції застосовуються на старті API, тож спроба в новій валюті не збережеться без колонки. Далі суми `AmountTarget` треба групувати за `TargetCurrency`.
- **Формула:** `AmountTarget = Round(Amount × ExchangeRate, 2, MidpointRounding.AwayFromZero)` — одна для всіх валют. Курс — «1 `Currency` = `ExchangeRate` EUR». Перед розрахунком курс округлюється до 12 знаків (масштаб колонки), тож перерахунок зі збережених полів (`CurrencyConversion.Recalculate(attempt)`) дає рівно збережену суму. Приклад: 1 EUR = 1,25 USD ⇒ 1 USD = 0,8 EUR, 100 USD → 80,00 EUR.
- **Та сама валюта** (платіж в EUR): `ExchangeRate = 1`, `ExchangeRateSource = Identity`; провайдер курсів **не викликається**.
- **Фіксація:** курс береться лише для нової спроби. Відновлення спроби після тайм-ауту і webhook поля конвертації не змінюють, тож зміна курсу між pay і webhook не впливає на `AmountTarget`.
- **Провайдер курсів** (`IExchangeRateProvider.GetRateAsync(from, to)` → «1 `from` = `Rate` `to`») обирається `ExchangeRates:Provider` (невідоме значення → виняток на старті):
  - `Frankfurter` (за замовчуванням) — `GET {ExchangeRates:Frankfurter:BaseUrl}/v2/rate/{from}/{to}` (база `https://api.frankfurter.dev`), відповідь `{"date","base","quote","rate"}`. Без `ExchangeRates:Frankfurter:Providers` — усереднений курс Frankfurter (`Frankfurter:blended`, підтримує UAH); з ним — `?providers=…` (напр. `ecb`). `404`/`422` → `ExchangeRate.UnsupportedCurrency`; інший не-2xx, `HttpRequestException`, `JsonException`, тайм-аут, відповідь без дати/з курсом ≤ 0/з іншою парою валют → `ExchangeRate.ProviderUnavailable`. HTTP-клієнт проходить стандартний resilience-обробник (повтори, тайм-аути). Frankfurter віддає ~5 значущих цифр (`1 IDR = 0.000050018 EUR`), тому колонка курсу — `decimal(28,12)`.
  - `Fixed` — курси до базової валюти `ExchangeRates:Fixed:BaseCurrency` (def `EUR`) з `ExchangeRates:Fixed:Rates:{CUR}`, для інших пар — крос-курс `Rates[to] / Rates[from]`; дата — `ExchangeRates:Fixed:RateDate`; валюта без курсу → `ExchangeRate.UnsupportedCurrency`. Використовується в автотестах (`USD = 1.25`, `UAH = 50`).
- Курс, що після округлення до 12 знаків дорівнює 0, → `ExchangeRate.ProviderUnavailable`.
- Усереднений курс Frankfurter — розрахунковий, не офіційний фіксинг, і може уточнюватися кілька днів; оскільки курс фіксується на спробі, ці уточнення збережену суму не змінюють.
- Поля конвертації обов'язкові (`NOT NULL`): спроба без курсу не створюється. Міграція `AddPaymentCurrencyConversion` заповнює наявні рядки значеннями за замовчуванням (`0`, `''`, `0001-01-01`) — до стабільного релізу таких спроб у робочих базах немає.

### 7.4 `GET /api/payments/export?date={yyyy-MM-dd}` — CSV успішних платежів за добу UTC

Звіт для бухгалтерії. Доступ: політика `AuthPolicies.Accountant` — автентифікований користувач із роллю `Accountant` (claim ролі в JWT). Без токена → `401`, без ролі → `403`. Роль створює міграція `AddAccountantRole` (`RoleEntityConfiguration`, фіксований id `70c9a82a-7e54-4222-a7ac-38de6fca92b4`); API для видачі ролей немає: її отримує обліковий запис із секції `Accountant` (розділ 10), іншим користувачам її додають у `AspNetUserRoles`. Роль потрапляє в токен під час логіну чи refresh, тож токен, виданий до видачі ролі, отримує `403`. `AuthorizedBehavior` не використовується, бо користувач хендлеру не потрібен.

- **Відбір:** `PaymentAttempt.Status = Succeeded` і `date 00:00 ≤ CompletedAt < date+1 00:00` (UTC, напіввідкритий інтервал: платіж рівно о 00:00:00 належить новій добі). Дата зустрічі (`Booking.StartTime`) не враховується. `CompletedAt` встановлює перший застосований `payment.succeeded` (8.3); повтор події, друга успішна подія і пізня невдача його не змінюють, тож один платіж дає рівно один рядок. `Failed` і `Pending` у звіт не потрапляють. Платежі, що потребують повернення (пізня оплата, оплата за зайнятий період), потрапляють: гроші отримано; пізню оплату позначає колонка `late_payment`.
- **Порядок:** `CompletedAt`, потім `payment_id` як текст (`Id.ToString()`; SQL Server порівнює `uniqueidentifier` з останніх байтів, а не за текстом), тож повторний експорт незмінених даних дає побайтово той самий файл.
- **Формат** задає сервіс `IPaymentExportWriter` (singleton): хендлер повертає рядки в потрібному порядку, а сервіс перетворює їх на файл і задає `ContentType` та розширення імені файлу. Зараз зареєстровано одну реалізацію, `CsvPaymentExportWriter`; інший формат — це нова реалізація інтерфейсу.
- **CSV:** RFC 4180, UTF-8 без BOM, роздільник `,`, кінець рядка CRLF, десяткова крапка, без залежності від локалі. Заголовок є завжди; доба без оплат дає файл лише із заголовком. Колонки: `payment_id` (`PaymentAttempt.Id`), `provider_payment_id`, `booking_id`, `confirmed_at_utc` (`CompletedAt`, `yyyy-MM-ddTHH:mm:ss.fffffffZ`), `amount` (2 знаки), `currency`, `exchange_rate` (12 знаків), `amount_eur` (`AmountTarget`, 2 знаки; для старої спроби з невідомим курсом обидва поля — `unknown`, не число), `late_payment` (`true`/`false`: `Booking.PendingPaymentExpireAt <= CompletedAt` — те саме правило, за яким webhook визнає оплату запізнілою й пише в підтримку; кінець холду задається один раз при створенні бронювання, тож перерахунок зі збережених полів дає ту саму відповідь; оплата за зайнятий період тут не позначається). Поле з `,`, `"` або переносом рядка береться в лапки.
- **Відповідь:** `200`, `text/csv; charset=utf-8`, `Content-Disposition: attachment; filename=payments-{date}.csv`. Без `date` або з некоректною датою → `400` (прив'язка параметра); без токена → `401`; без ролі `Accountant` → `403`.
- Індекс `IX_PaymentAttempts_CompletedAt_Succeeded` (`CompletedAt`, фільтр `[Status] = 1`).
- Контрольний набір даних: `docs/accounting/payment-export-control-dataset.sql` і очікуваний файл `docs/accounting/payments-2020-01-15.expected.csv`.

---

## 8. Webhook платіжного провайдера

### `POST /api/payments/webhook` — анонімно, захищено підписом

### 8.1 Перевірка підпису (до будь-якої десеріалізації)

Тіло читається «як є» (сирі байти). Заголовки:
- `X-Webhook-Timestamp` — unix-секунди (лише цифри);
- `X-Webhook-Signature` — `sha256=<hex>`.

Валідно, якщо одночасно:
1. `Payment:WebhookSecret` не порожній (на старті вимагається ≥ 16 символів);
2. timestamp парситься і не виходить за межі `DateTimeOffset`;
3. `|now − timestamp| ≤ Payment:WebhookToleranceSeconds` (1…3600, за замовчуванням 300) — захист від replay;
4. `HMACSHA256(secret, "{timestamp}.{body}") == hex(signature)` — порівняння за сталий час.

Інакше → `401 Payment.WebhookSignatureInvalid`.

### 8.2 Payload

```json
{ "eventId": "string", "paymentId": "string", "type": "payment.succeeded | payment.failed", "occurredAt": "DateTimeOffset" }
```

- Невалідний JSON / порожнє тіло → `422 Payment.WebhookPayloadInvalid`.
- Валідація: `eventId` 1..100, `paymentId` 1..100, `type` ∈ {`payment.succeeded`, `payment.failed`} → інакше 422.
- `occurredAt` приймається, але **ніде не використовується**; усі рішення базуються на часі отримання (`now`).

### 8.3 Обробка

```mermaid
flowchart TD
    A[event] --> B{eventId уже є в PaymentWebhookEvents?}
    B -- так --> D1[200 Duplicate]
    B -- ні --> C{attempt з ProviderPaymentId = paymentId?}
    C -- ні --> E[404 Payment.NotFound]
    C -- так --> F{type}
    F -- succeeded --> S{attempt.Status == Succeeded?}
    S -- так --> I[Ignored]
    S -- ні --> S2[attempt = Succeeded, CompletedAt=now, FailureReason=null]
    S2 --> S3{CanConfirm: ¬Cancelled ∧ state∈Pending/Failed ∧ холд не прострочено}
    S3 -- так --> T{період зайнятий іншим активним бронюванням?}
    M -- ні --> S4[booking = PaymentSucceded, PaymentTime=now, лист користувачу] --> AP[Applied]
    T -- так --> T2[booking не змінюється; лист підтримці 'Оплата бронювання за зайнятий період' якщо адресу налаштовано] --> AP
    T -- ні --> M{період перетинає вікно технічних робіт?}
    M -- так --> M2[booking не змінюється; лист підтримці 'Оплата бронювання в період технічних робіт' якщо адресу налаштовано] --> AP
    S3 -- ні --> S5{холд прострочено?}
    S5 -- так --> S6[лист підтримці 'Запізніла оплата бронювання' якщо адресу налаштовано] --> AP
    S5 -- ні --> S7[лише warning у лог] --> AP
    F -- failed --> X{attempt.Status == Pending?}
    X -- ні --> I
    X -- так --> X2[attempt = Failed, 'Declined by the payment provider.']
    X2 --> X3{¬Cancelled ∧ booking = PendingPayment?}
    X3 -- так --> X4[booking = PaymentFailed] --> AP
    X3 -- ні --> AP
    AP --> R[запис PaymentWebhookEvent + SaveChanges в одній транзакції]
    I --> R
```

**Блокування кімнати.** Після швидкої перевірки дубліката (без блокування) і пошуку кімнати бронювання за `paymentId` вся обробка — повторна перевірка дубліката, читання спроби й бронювання, рішення і запис події — виконується в одній транзакції під блокуванням рядка кімнати (як у 6.1, «Паралельні запити»). Так success перевіряє період і підтверджує бронювання, поки ні створення бронювання, ні повторна оплата, ні інший webhook на цю кімнату не можуть цей період зайняти. Failure проходить тим самим шляхом: блокування тримається мілісекунди. Блокування не отримано за 5 с → `409 Booking.RoomBusy`, нічого не зберігається, провайдер повторює доставку.

Результат `200`: `{ "eventId", "outcome": 0|1|2 }` (`Applied`, `Ignored`, `Duplicate`).

### 8.4 Гарантії та граничні випадки

| Ситуація | Поведінка |
|---|---|
| Повтор того ж `eventId` | `Duplicate`, нічого не змінюється |
| Паралельна доставка того ж `eventId` | доставки чекають одна одну на блокуванні кімнати; друга бачить записану подію → `Duplicate`. Unique violation PK (SQL 2627/2601) лишається другим захистом: транзакція відкочується → `409 Payment.ConcurrentUpdate`, наступна доставка отримує `Duplicate` |
| Паралельні **різні** події однієї спроби | виконуються по черзі під блокуванням кімнати. Якщо спробу змінив запит поза блокуванням (відновлення оплати зберегло `ProviderPaymentId`) — `RowVersion` → `DbUpdateConcurrencyException` → `409 Payment.ConcurrentUpdate`; провайдер має повторити |
| Success і в ту саму мить створення бронювання / повторна оплата іншого бронювання на той самий період | виконуються по черзі під блокуванням кімнати: хто перший, той займає період; інший отримує `409 Booking.Overlaps` / `409 Booking.SlotTaken`, або success не підтверджує бронювання і пише лист підтримці (рядок нижче) |
| Невідомий `paymentId` (у т.ч. webhook прийшов раніше, ніж збережено `ProviderPaymentId`, або спроба чекає відновлення після тайм-ауту провайдера) | `404`, подія **не** записується → провайдер може повторити; після відновлення спроби (7.1, 5b) платіж знаходиться |
| Повторний success тієї ж спроби (інший eventId) | `Ignored` — другого підтвердження/листа немає |
| Failure після success | `Ignored` |
| Success після failure тієї ж спроби | спроба → `Succeeded`; бронювання підтверджується, якщо `CanConfirm` |
| Success після прострочення холду | спроба `Succeeded`, бронювання **не** підтверджується, лист у підтримку «Запізніла оплата бронювання» (якщо `Email:Support:Address` задано), outcome `Applied` |
| Success, коли період уже зайняв інший (оплата A впала → B забронював → повторна оплата A, або B забронював, поки повторна оплата A чекала результату) | спроба `Succeeded`, бронювання **не** підтверджується (лишається `PendingPayment`/`PaymentFailed`), лист у підтримку «Оплата бронювання за зайнятий період» для повернення коштів (якщо адресу задано), outcome `Applied` |
| Success для скасованого бронювання (холд ще діє) або вже оплаченого іншою спробою | спроба `Succeeded`, бронювання не змінюється, **лише warning у лог** (листа підтримці немає) |
| Failure, коли бронювання вже не `PendingPayment` або скасоване | спроба `Failed`, стан бронювання не змінюється |
| Підтверджено, але немає email користувача чи кімнати | бронювання підтверджується, лист не створюється, warning |

Лист підтримці і лист користувачу додаються в outbox **в тій же транзакції**, що й запис події — тому дубль події не може створити дубль листа.

---

## 9. Email outbox

### 9.1 Які листи створюються

| Подія | Отримувач | Тема |
|---|---|---|
| Створено бронювання безкоштовної кімнати | користувач | `Бронювання підтверджено - {title}` |
| Webhook success підтвердив бронювання | користувач | `Бронювання підтверджено - {title}` |
| Success прийшов після прострочення холду | `Email:Support:Address` | `Запізніла оплата бронювання` (тема з тікета RB-06) |
| Success прийшов, коли період зайняв інший | `Email:Support:Address` | `Оплата бронювання за зайнятий період` |
| Success прийшов для періоду технічних робіт | `Email:Support:Address` | `Оплата бронювання в період технічних робіт` |

- Усі листи — **українською** (теми й тіла); назви кімнати й бронювання вставляються як є.
- Лист користувачу: «Ваше бронювання підтверджено.», далі рядки `Кімната:`, `Період бронювання (UTC): {start} - {end}`, `ID бронювання:`.
- Усі листи підтримці починаються з пояснення, що оплату підтверджено, але бронювання не підтверджено і потрібно повернути кошти (через завершення часу утримання або через те, що інше бронювання зайняло ту саму кімнату й період), далі рядки `ID бронювання:`, `ID спроби оплати:`, `ID платежу в провайдера:`, `Підтвердження отримано (UTC):`.
- Тема листа — один рядок: кожен перенос рядка в `title` (`\r\n`, `\r`, `\n`) замінюється **одним пробілом** (пробіли не схлопуються). Тіло листа не змінюється. Інакше `MailMessage` відкидає тему (`ArgumentException` → `Email.DeliveryFailed`) і лист вічно повторюється в outbox.
- Тіло — plain text; час — UTC у форматі ISO-8601 (`O`).

### 9.2 Воркер (`EmailOutboxWorker`, `BackgroundService`)

- Тік кожні **2 с**; за тік обробляє **рівно один** лист: найстаріший за `CreatedAt` серед `SentAt IS NULL ∧ NextAttemptAt ≤ now ∧ (ClaimedUntil IS NULL ∨ ClaimedUntil ≤ now)`.
- **Закріплення (claim).** Воркер бере лист одним оператором: `UPDATE` найстарішого придатного рядка `WITH (UPDLOCK, READPAST, ROWLOCK)` ставить новий `ClaimId` і `ClaimedUntil = now + 5 хв` і повертає рядок (`OUTPUT inserted.*`). Воркери всіх інстансів API працюють з однією таблицею: рядок, який зараз закріплює інший, пропускається (`READPAST`), а закріплений до `ClaimedUntil` не береться ніким. Надсилання обмежене **60 с** (`SmtpClient.SendMailAsync` власного тайм-ауту не має); перевищення — невдача з повтором.
- **Повернення в чергу.** Воркер, що зупинився під час надсилання, нічого не знімає: після `ClaimedUntil` лист знову придатний для будь-якого воркера.
- Результат записує **лише власник закріплення**: `UPDATE … WHERE Id = @id AND ClaimId = @claimId`, і запис знімає закріплення. Якщо закріплення вже перехопив інший воркер (процес завис довше за 5 хв), нічого не змінюється і пишеться warning.
- Якщо SMTP не налаштований (`Host` або `From` порожні) — воркер нічого не робить, листи накопичуються.
- Успіх → `SentAt = now`, `LastError = null`.
- Невдача → `Attempts++`, `LastError` (обрізано до 4000), `NextAttemptAt = now + min(300, 2^min(Attempts, 8))` с — експоненційний backoff 2, 4, 8, …, 256, далі 300 с.
- **Ліміту спроб немає** — лист повторюється вічно.
- Будь-який виняток ітерації ловиться й логується (щоб не впасти весь хост).
- Семантика доставки — **at-least-once**: два воркери не надсилають один лист одночасно, але якщо лист відправлено, а запис `SentAt` не відбувся (процес упав, БД недоступна), після `ClaimedUntil` його буде відправлено повторно. SMTP не дає способу цього уникнути.

### 9.3 SMTP

`Email:Smtp`: `Host`, `Port` (25), `From`, `Username`, `Password`, `EnableSsl`. Якщо є connection string `mailpit` — `Host`/`Port` беруться з нього (схема має бути `smtp`, інакше виняток на старті). Тема і тіло кодуються в UTF-8 (`SubjectEncoding`, `BodyEncoding`) — для кириличних тем і назв бронювань. Помилки SMTP/формату адреси/IO перетворюються на `Email.DeliveryFailed`.

---

## 10. Конфігурація і старт застосунку

### Секції конфігурації

| Секція | Ключі | Валідація |
|---|---|---|
| `Jwt` | `Issuer`, `Audience`, `Key`, `ExpireMinutes` | required, на старті |
| `RefreshToken` | `ExpireDays` | required, на старті |
| `Payment` | `Provider` (`Simulator`), `WebhookSecret` (≥16), `WebhookToleranceSeconds` (1..3600, def 300), `SimulatorBaseUrl` | DataAnnotations, на старті |
| `ExchangeRates` | `Provider` (`Frankfurter` \| `Fixed`, def `Frankfurter`), `Frankfurter:BaseUrl` (def `https://api.frankfurter.dev`), `Frankfurter:Providers`, `Fixed:BaseCurrency` (def `EUR`, `^[A-Z]{3}$`), `Fixed:Rates:{CUR}`, `Fixed:RateDate` | DataAnnotations, на старті; невідомий `Provider` → виняток |
| `Email:Smtp` | див. 9.3 | без валідації (непрацюючий SMTP = листи не йдуть) |
| `Email:Support` | `Address` | формат email, на старті; порожнє допустимо |
| `Accountant` | `Email`, `Password` — обліковий запис бухгалтера, який створюється на старті | формат email; без обох значень запис не створюється |
| `Maintenance` | `BaseUrl` (адреса сервісу технічних робіт; AppHost передає адресу ресурсу `roombooking-maintenance`), `TimeoutSeconds` (1..300, def 10; у тестах 3) | DataAnnotations, на старті |
| `Admin` | `Email`, `Password` — обліковий запис адміністратора (роль `Admin`), який створюється на старті | формат email; без обох значень запис не створюється |
| `Search` | `RequestTimeout` (def `00:00:05`, 0.1 с..5 хв), `TaskTimeout` (def `00:01:00`, 1 с..1 год) | DataAnnotations, на старті |
| ConnectionStrings | `appdb` (SQL Server), `mailpit`, `roombooking-meilisearch` (`Endpoint=…;MasterKey=…`) | |

Джерела: appsettings, user secrets, змінні середовища від Aspire AppHost (`Payment__WebhookSecret` генерується AppHost-ом, ≥32 символи, і передається і в API, і в симулятор; у `Development` AppHost передає `Accountant__Email` з власного `Accountant:Email` і `Accountant__Password` — згенерований параметр `accountant-password`: 20 символів, лише літери й цифри, щонайменше по одній малій, великій і цифрі; так само `Admin__Email` і `Admin__Password` з параметра `admin-password`). Майстер-ключ Meilisearch — згенерований параметр `meilisearch-master-key`; у `Development` контейнер Meilisearch постійний і з томом даних, у `Testing` (`Search:Persistent = false`) — на одну сесію.

### Послідовність старту

1. Реєстрація сервісів фіч.
2. `Database.Migrate()` — автоматичне застосування міграцій.
3. Seed демо-кімнат (кожна, якої за назвою ще немає, див. розділ 5); потім `AccountantAccountSeeder`: якщо задано `Accountant:Email` і `Accountant:Password`, якщо запису з цим email немає, створює його разом із роллю `Accountant` в одній транзакції. Наявний запис не змінюється ніколи: з роллю — це бухгалтер із попереднього старту; без ролі — email належить звичайному користувачу, його права лишаються як є, у лог пишеться помилка про конфлікт (email і id користувача), старт триває. Наявний запис зберігає свій пароль. Пароль, що не відповідає правилам, зупиняє старт винятком. Після нього так само працює `AdminAccountSeeder` (секція `Admin`, роль `Admin`).
4. Middleware: HTTPS redirect → Serilog request logging → Authentication → Authorization; у `Development` — Swagger UI, OpenAPI (`/openapi/v1.json`), Scalar.
5. Aspire default endpoints (health тощо) + ендпоінти фіч.
6. У фоні — `RoomSearchIndexInitializer` (будує індекс пошуку, якщо його немає або налаштування застарілі; див. 5.2).

### Зведення ендпоінтів

| Метод | Шлях | Auth | Успіх |
|---|---|---|---|
| POST | `/api/auth/register` | — | 204 |
| POST | `/api/auth/login` | — | 200 + cookie |
| PUT | `/api/auth/refresh-token` | cookie | 200 + cookie |
| POST | `/api/auth/generate-tokens` | — (лише `Testing`) | 200 |
| GET | `/api/rooms` | — | 200 |
| GET | `/api/rooms/search?name&minCapacity&equipment&isFree` | — | 200 / 503 |
| POST | `/api/search/rooms/rebuild` | JWT, роль `Admin` | 200 / 503 |
| GET | `/api/bookings/active?roomId&day` | JWT | 200 |
| POST | `/api/bookings/new` | JWT | 200 |
| PATCH | `/api/bookings/{id}` | JWT | 204 |
| POST | `/api/bookings/pay` | JWT | 202 |
| GET | `/api/bookings/{id}/calendar.ics` | JWT | 200 file |
| POST | `/api/payments/webhook` | HMAC-підпис | 200 |
| GET | `/api/payments/export?date` | JWT, роль `Accountant` | 200 file (CSV) |
| POST | `/api/maintenance/import` | JWT, роль `Admin` | 200 |

---

## 11. Зведення інваріантів

Позначки: ✅ — гарантовано кодом/БД; ⚠️ — підтримується лише логікою застосунку і може бути порушено (див. розділ 12).

**Бронювання**
1. ✅ `StartTime < EndTime` (валідатор при створенні).
2. ✅ `Title` непорожній, ≤ 100.
3. ✅ `StartTime`/`EndTime` зберігаються в UTC.
4. ✅ Безкоштовна кімната ⇒ `PaymentState = NotRequired` назавжди; платна ⇒ стартує з `PendingPayment` і холдом 15 хв.
5. ✅ Холд не продовжується.
6. ✅ `Cancelled` монотонний (false → true).
7. ⚠️ Для однієї кімнати немає двох **активних** бронювань, що перетинаються. Створення, повторна оплата і підтвердження success-ом перевіряють перетин за одним визначенням (`BookingQueries`), але без блокування в БД.
8. ✅ `PaymentSucceded` встановлюється лише webhook-ом success для нескасованого бронювання з непростроченим холдом, період якого не зайнятий іншим активним бронюванням.
9. ✅ `PaymentTime ≠ null` ⇔ бронювання підтверджене webhook-ом.
10. ✅ Чужі бронювання видно лише як інтервал часу.
11. ✅ Всі операції над конкретним бронюванням (cancel / pay / calendar) — лише власник.
12. ✅ Календар доступний лише для нескасованих `NotRequired` / `PaymentSucceded`.

**Оплата**
13. ✅ Для бронювання не більше однієї спроби у статусі `Pending` (фільтрований unique index); паралельні pay-запити створюють одну спробу.
14. ✅ Кожна спроба записується в БД до звернення до провайдера; `attempt.Id` — idempotency key. Після тайм-ауту чи обриву спроба відновлюється з тим самим ключем, нова не створюється.
15. ✅ `ProviderPaymentId` унікальний.
16. ✅ `Succeeded` — термінальний статус спроби; failure ніколи не перекриває success.
17. ✅ Кожен `eventId` обробляється не більше одного разу (PK).
18. ✅ Зміни стану спроби, бронювання, лист і запис події — атомарні (одна транзакція `SaveChanges`).
19. ✅ Webhook без валідного підпису і свіжого timestamp не змінює стан.
20. ✅ Success після прострочення холду або для періоду, який зайняв інший, не підтверджує бронювання і (за наявності адреси) створює рівно один лист підтримці.
20b. ✅ Success для періоду, що перетинає вікно технічних робіт, не підтверджує бронювання і (за наявності адреси) створює рівно один лист підтримці.
20a. ✅ `AmountTarget` і курс фіксуються один раз при створенні спроби і далі не змінюються; спроба без курсу не створюється і не передається провайдеру оплати.

**Email**
21. ✅ Лист потрапляє в outbox у тій же транзакції, що й бізнес-зміна (transactional outbox).
22. ⚠️ Кожен лист доставляється хоча б раз (поки SMTP налаштовано). Кілька інстансів API не надсилають той самий лист одночасно (закріплення, 9.2); дубль можливий лише тоді, коли воркер надіслав лист і впав до запису `SentAt`.
23. ✅ Тема листа — один рядок (переноси в `title` замінюються пробілами), тому назва бронювання не блокує доставку.

**Auth**
24. ✅ Email користувача унікальний.
25. ✅ Refresh-токен одноразовий (ротація при кожному використанні).
26. ✅ Access-токен без допуску по часу (`ClockSkew = 0`).

**API**
27. ✅ Помилки валідації завжди дають 422 з окремим записом для кожного поля, навіть якщо кілька полів мають однаковий код валідатора.

---

## 12. Виявлені прогалини та ризики

Знайдено під час аналізу коду; не перевірялось запуском. Відсортовано приблизно за серйозністю.

### Коректність

1. **Сума оплати задається клієнтом** (від `0.01`, 2 знаки після коми). Немає ціни кімнати й звірки суми.
2. ✅ **Гонки на перетин — виправлено (RB-09).** Створення бронювання, повторна оплата і success-webhook перевіряють і займають період в одній транзакції під блокуванням рядка кімнати (6.1, «Паралельні запити»), з будь-якого екземпляра API.
3. **Спроба, яку не відновили.** Після тайм-ауту провайдера чи обриву з'єднання спроба лишається `Pending` без `ProviderPaymentId`, доки користувач не повторить оплату. Якщо провайдер платіж таки прийняв, а повтору немає, його webhook отримує `404` і зрештою перестане повторюватися — гроші списано, а в системі цього не видно. Фонового відновлення чи звірки з провайдером немає.
4. **Success для скасованого бронювання без листа підтримці.** Якщо бронювання скасоване, поки холд ще діяв, або вже оплачене іншою спробою — гроші списано, але сигнал лише в лог. (Для прострочених холдів і зайнятих періодів лист підтримці створюється.)
5. **Скасування оплаченого бронювання** не ініціює повернення і нікого не сповіщає.
6. **Час отримання замість `occurredAt`.** Платіж, успішний у провайдера до кінця холду, але доставлений після (затримка/ретраї webhook), трактується як пізній.
7. **Безкоштовне бронювання користувача без email** → `InvalidOperationException` → 500 (при цьому `Booking.UserEmailMissing` оголошено, але не використано).
8. **Листи, які вже застрягли в outbox** з переносом рядка в темі (створені до виправлення), самі не відправляться — потрібне разове оновлення даних.

### Безпека

9. **Енумерація користувачів**: login повертає 404 `Auth.UserNotFound` з email, а для існуючого — 400 `InvalidPassword`.
10. **Lockout вимкнено** (`lockoutOnFailure: false`) — немає захисту від перебору паролів; rate limiting теж немає.
11. Refresh-токени зберігаються у відкритому вигляді, без унікального індексу на `Value`; немає logout/відкликання, прострочені не чистяться.
12. Політика паролів забороняє спецсимволи (regex `[A-Za-z\d]{8,}`), що послаблює паролі й дивує користувачів.
13. `GET /api/rooms` анонімний (можливо, навмисно).

### Узгодженість / дрібниці

14. Константа холду 15 хв захардкоджена.
15. `Payment.ProviderUnavailable`, `Payment.ProviderTimeout` і `Payment.ProviderResultUnknown` мапляться на 400, хоча це помилки залежності (502/503/504 точніше).
16. Створення бронювання повертає 200 замість 201.
17. Enum-и в JSON — числа (`status: 0`, `outcome: 1`) — неочевидно для клієнтів.
18. Немає ендпоінтів «мої бронювання» і «статус оплати/бронювання» — після `202` клієнт не може дізнатися результат, крім як через `GET /active` (де `PaymentFailed` просто зникне).
19. `BookingDto.cancelled` у `/active` завжди `false` (скасовані відфільтровані).
20. Outbox: один лист за 2 с (~30/хв), без ліміту спроб, без claim-блокування для кількох інстансів.
21. Невикористані коди помилок: `Booking.UserEmailMissing`, `Booking.RoomMissing`; недосяжні: `Auth.UserLockedOut`, `Auth.Requires2FA`.

---

## 13. Технічні роботи (maintenance windows)

Служба експлуатації публікує періоди, коли кімната закрита на ремонт. RoomBooking імпортує їх **повним списком**, показує в розкладі (6.2) і враховує при створенні бронювання (6.1), оплаті (7.1, крок 4a) і підтвердженні оплати webhook-ом (8.3).

### 13.1 Джерело

`GET {Maintenance:BaseUrl}/maintenance-windows` → JSON-масив усіх актуальних вікон:

```json
[
  { "externalId": "FAC-1", "roomId": "0e7c0f45-5d1f-4f43-9a1d-0a5b1e0c2d11", "start": "2030-01-01T10:00:00Z", "end": "2030-01-01T11:00:00Z" }
]
```

Локально й у тестах це ресурс Aspire `roombooking-maintenance` — WireMock.Net (`WireMock.Net.Aspire`). Відповідь задають JSON-мапінги в `RoomBooking.AppHost/WireMock/maintenance` (WireMock читає їх при старті; після правки файлу натисніть команду **Reload mappings** (`reload-mappings`) ресурсу `roombooking-maintenance` або перезапустіть ресурс — Docker Desktop на Windows не передає в контейнер сповіщень про зміну файлів, тож самі вони не підхоплюються. Команда також скидає мапінги, задані через admin API). За замовчуванням мапінг повертає порожній список, бо id кімнат генеруються в кожній БД свої: щоб показати вікно, підставте `roomId` з `GET /api/rooms` у мапінг або задайте мапінг через admin API WireMock (`POST /__admin/mappings`). Інтеграційні тести керують відповіддю саме через admin API (`WireMock.Net.RestClient`).

### 13.2 `POST /api/maintenance/import` — JWT, роль `Admin`

Без тіла. Політика `AuthPolicies.Admin` (та сама, що в 5.2): анонімно → `401`, без ролі → `403`. Роль перевіряється за claim-ом токена (роль з'являється з наступним входом). Фонового чи періодичного імпорту немає: імпорт запускає адміністратор цим ендпоінтом або командою Aspire `import-maintenance` («Import maintenance windows») на ресурсі Web API. Як і `rebuild-search-index`, вона нічого не питає: AppHost входить як адміністратор, створений на старті (`Admin:Email` + параметр `admin-password`), і викликає цей ендпоінт; у дашборді видно відповідь імпорту. Команда є лише коли адміністратора налаштовано.

**Логіка:**

1. **Отримання — без блокувань і без транзакції.** Клієнт `MaintenanceClient` має єдиний ліміт — `HttpClient.Timeout = Maintenance:TimeoutSeconds` на всю відповідь разом із тілом. Стандартний resilience handler із ServiceDefaults для цього клієнта прибрано (`RemoveAllResilienceHandlers`): його повтори, тайм-аут спроби 10 с і загальний 30 с інакше приховували б або розтягували цей ліміт. Імпорт не повторюється автоматично.
   - тайм-аут → `504 Maintenance.SourceTimeout`; помилка з'єднання або не-2xx → `502 Maintenance.SourceUnavailable`.
2. **Валідація всієї відповіді** (`MaintenanceResponseParser`): тіло — JSON-масив об'єктів; `externalId` — непорожній рядок ≤ 200; `roomId` — Guid; `start`/`end` — ISO 8601 **з явним зсувом, рівним нулю** (`Z` або `+00:00`; час без зсуву чи з іншим зсувом відхиляється); `end > start`; `externalId` унікальні без урахування регістру; інші властивості ігноруються; порожній масив допустимий (видаляє всі вікна). Потім — що всі `roomId` існують. **Будь-яка** проблема відхиляє весь імпорт → `502 Maintenance.SourceResponseInvalid` (по помилці на проблему, до 20).
3. **Застосування — одна транзакція** (`RoomLock.ExecuteUnderRoomLocksAsync`): спершу application lock `RoomBooking.MaintenanceImport` (імпорти йдуть по одному; не отримано за 5 с → `409 Maintenance.ImportInProgress`), потім `UPDLOCK` рядків **усіх кімнат зі списку** по одній у порядку сортування id у SQL Server (те саме блокування, що беруть створення бронювання, оплата і webhook; 5 с → `409 Booking.RoomBusy`). Під блокуваннями: upsert за `ExternalId` (кімната, початок, кінець, `ImportedAt = now`), видалення вікон, яких немає в списку, `SaveChanges`, commit. Кімнати, вікна яких лише видаляються, не блокуються: видалення лише звільняє період.
4. **Конфлікти.** Підтверджені бронювання (`NotRequired` або `PaymentSucceded`, не скасовані), що перетинають будь-яке імпортоване вікно, **не змінюються**, їхні id повертаються в `conflictingBookingIds`. Бронювання, що чекають оплати, не звітуються: їм відмовляє оплата (7.1, 4a) або webhook (8.3).

Будь-яка помилка на кроках 1–3 нічого не змінює в БД: лишається розклад останнього успішного імпорту.

Відповідь `200`:

```json
{ "imported": 2, "created": 1, "updated": 1, "deleted": 0, "conflictingBookingIds": ["…"] }
```

`updated` рахує збережені вікна, у яких змінилися кімната чи період; `deleted` — вікна, яких не стало в списку (їхні періоди знову доступні).

### 13.3 Вплив на інші операції

| Операція | Поведінка при перетині з вікном |
|---|---|
| `GET /api/bookings/active` | вікно в масиві як `maintenancePeriod` з `reason = "Технічні роботи"` |
| `POST /api/bookings/new` | `409 Booking.RoomUnderMaintenance` (під блокуванням кімнати) |
| `POST /api/bookings/pay` | `409 Booking.RoomUnderMaintenance`, спроба не створюється і не відновлюється |
| webhook success | бронювання не підтверджується, спроба — `Succeeded`, лист підтримці `Оплата бронювання в період технічних робіт` (потрібне повернення коштів) |

Межі вікна — напіввідкритий інтервал `[start, end)`: при вікні 10:00–11:00 бронювання 10:30–10:45 отримує `409`, а з 11:00 — створюється.
