-- Control dataset for the accounting payment export (RB-08).
--
-- Export day: 2020-01-15 (UTC). GET /api/payments/export?date=2020-01-15 must return exactly
-- payments-2020-01-15.expected.csv from this folder: two rows, 100 USD -> 80.00 EUR and 20 EUR -> 20.00 EUR,
-- whose amount_eur column sums to 100.00.
--
-- What the other rows check:
--   * the 100 USD payment has a second success with a new event id and a late failure; both were ignored by the webhook,
--     so the payment is still one row;
--   * a declined payment on the same day is not exported;
--   * a pending payment (no confirmation yet) is not exported;
--   * a payment confirmed exactly at 2020-01-16 00:00:00 belongs to 2020-01-16;
--   * a payment confirmed at 2020-01-14 23:59:59.9999999 for a meeting on 2020-01-15 belongs to 2020-01-14:
--     the day of the confirmation counts, not the day of the meeting;
--   * a late payment on 2020-01-17: 50 USD confirmed at 10:20, five minutes after the booking's payment hold ended at 10:15.
--     The webhook recorded the success but did not confirm the booking (it stays PendingPayment without PaymentTime) and asked
--     support to refund it. It is still exported, because the money was received, with late_payment = true:
--     payments-2020-01-17.expected.csv. The support email itself is not part of this dataset.
--
-- The script can be run again: it first deletes its own rows (fixed ids starting with c0000000), so it never touches other data.
-- Run it in DbGate against the application database, or with sqlcmd. Integration tests run this same file.

SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @UserId uniqueidentifier = 'c0000000-0000-0000-0000-000000000001';
DECLARE @RoomId uniqueidentifier = 'c0000000-0000-0000-0001-000000000001';

-- Bookings cascade to their payment attempts, and attempts to their webhook events.
DELETE FROM Bookings WHERE UserId = @UserId OR RoomId = @RoomId;
DELETE FROM AspNetUsers WHERE Id = @UserId;
DELETE FROM Rooms WHERE Id = @RoomId;

INSERT INTO AspNetUsers
    (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, SecurityStamp, ConcurrencyStamp,
     PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
VALUES
    (@UserId, 'accounting-control@example.test', 'ACCOUNTING-CONTROL@EXAMPLE.TEST',
     'accounting-control@example.test', 'ACCOUNTING-CONTROL@EXAMPLE.TEST', 0,
     'CONTROLDATASETSECURITYSTAMP', 'c0000000-0000-0000-0000-000000000001', 0, 0, 0, 0);

INSERT INTO Rooms (Id, Name, IsFree)
VALUES (@RoomId, 'Accounting control room', 0);

-- PaymentState: 1 PendingPayment, 2 PaymentSucceded, 3 PaymentFailed.
INSERT INTO Bookings (Id, Title, StartTime, EndTime, Cancelled, PaymentState, PendingPaymentExpireAt, PaymentTime, RoomId, UserId)
VALUES
    ('c0000000-0000-0000-0002-000000000001', 'Control: 100 USD', '2020-01-25T10:00:00+00:00', '2020-01-25T11:00:00+00:00', 0, 2, '2020-01-15T09:40:00', '2020-01-15T09:30:00', @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000002', 'Control: 20 EUR', '2020-02-01T10:00:00+00:00', '2020-02-01T11:00:00+00:00', 0, 2, '2020-01-16T00:10:00', '2020-01-15T23:59:59.9999999', @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000003', 'Control: declined', '2020-01-26T10:00:00+00:00', '2020-01-26T11:00:00+00:00', 0, 3, '2020-01-15T12:10:00', NULL, @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000004', 'Control: midnight', '2020-01-27T10:00:00+00:00', '2020-01-27T11:00:00+00:00', 0, 2, '2020-01-16T00:10:00', '2020-01-16T00:00:00', @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000005', 'Control: pending', '2020-01-28T10:00:00+00:00', '2020-01-28T11:00:00+00:00', 0, 1, '2020-01-15T15:15:00', NULL, @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000006', 'Control: paid the day before', '2020-01-15T14:00:00+00:00', '2020-01-15T15:00:00+00:00', 0, 2, '2020-01-15T00:05:00', '2020-01-14T23:59:59.9999999', @RoomId, @UserId),
    ('c0000000-0000-0000-0002-000000000007', 'Control: late payment', '2020-01-29T10:00:00+00:00', '2020-01-29T11:00:00+00:00', 0, 1, '2020-01-17T10:15:00', NULL, @RoomId, @UserId);

-- Status: 0 Pending, 1 Succeeded, 2 Failed. ExchangeRate is EUR per 1 unit of Currency; AmountTarget = Round(Amount * ExchangeRate, 2).
INSERT INTO PaymentAttempts
    (Id, BookingId, ProviderPaymentId, Amount, Currency, AmountTarget, ExchangeRate, ExchangeRateDate, ExchangeRateSource,
     Status, CreatedAt, CompletedAt, FailureReason)
VALUES
    ('c0000000-0000-0000-0003-000000000001', 'c0000000-0000-0000-0002-000000000001', 'pay_control_usd_100',
     100.00, 'USD', 80.00, 0.800000000000, '2020-01-14', 'Fixed', 1, '2020-01-15T09:25:00', '2020-01-15T09:30:00', NULL),
    ('c0000000-0000-0000-0003-000000000002', 'c0000000-0000-0000-0002-000000000002', 'pay_control_eur_20',
     20.00, 'EUR', 20.00, 1.000000000000, '2020-01-15', 'Identity', 1, '2020-01-15T23:55:00', '2020-01-15T23:59:59.9999999', NULL),
    ('c0000000-0000-0000-0003-000000000003', 'c0000000-0000-0000-0002-000000000003', 'pay_control_declined',
     50.00, 'USD', 40.00, 0.800000000000, '2020-01-14', 'Fixed', 2, '2020-01-15T11:55:00', '2020-01-15T12:00:00', N'Declined by the payment provider.'),
    ('c0000000-0000-0000-0003-000000000004', 'c0000000-0000-0000-0002-000000000004', 'pay_control_midnight',
     30.00, 'USD', 24.00, 0.800000000000, '2020-01-15', 'Fixed', 1, '2020-01-15T23:55:00', '2020-01-16T00:00:00', NULL),
    ('c0000000-0000-0000-0003-000000000005', 'c0000000-0000-0000-0002-000000000005', 'pay_control_pending',
     500.00, 'UAH', 10.00, 0.020000000000, '2020-01-14', 'Fixed', 0, '2020-01-15T15:00:00', NULL, NULL),
    ('c0000000-0000-0000-0003-000000000006', 'c0000000-0000-0000-0002-000000000006', 'pay_control_day_before',
     10.00, 'EUR', 10.00, 1.000000000000, '2020-01-14', 'Identity', 1, '2020-01-14T23:50:00', '2020-01-14T23:59:59.9999999', NULL),
    ('c0000000-0000-0000-0003-000000000007', 'c0000000-0000-0000-0002-000000000007', 'pay_control_late',
     50.00, 'USD', 40.00, 0.800000000000, '2020-01-16', 'Fixed', 1, '2020-01-17T10:05:00', '2020-01-17T10:20:00', NULL);

-- Outcome: 0 Applied, 1 Ignored.
INSERT INTO PaymentWebhookEvents (ProviderEventId, PaymentAttemptId, Type, Outcome, ReceivedAt)
VALUES
    ('evt_control_usd_100_succeeded', 'c0000000-0000-0000-0003-000000000001', 'payment.succeeded', 0, '2020-01-15T09:30:00'),
    ('evt_control_usd_100_succeeded_again', 'c0000000-0000-0000-0003-000000000001', 'payment.succeeded', 1, '2020-01-15T09:31:00'),
    ('evt_control_usd_100_late_failed', 'c0000000-0000-0000-0003-000000000001', 'payment.failed', 1, '2020-01-15T10:00:00'),
    ('evt_control_eur_20_succeeded', 'c0000000-0000-0000-0003-000000000002', 'payment.succeeded', 0, '2020-01-15T23:59:59.9999999'),
    ('evt_control_declined_failed', 'c0000000-0000-0000-0003-000000000003', 'payment.failed', 0, '2020-01-15T12:00:00'),
    ('evt_control_midnight_succeeded', 'c0000000-0000-0000-0003-000000000004', 'payment.succeeded', 0, '2020-01-16T00:00:00'),
    ('evt_control_day_before_succeeded', 'c0000000-0000-0000-0003-000000000006', 'payment.succeeded', 0, '2020-01-14T23:59:59.9999999'),
    ('evt_control_late_succeeded', 'c0000000-0000-0000-0003-000000000007', 'payment.succeeded', 0, '2020-01-17T10:20:00');

COMMIT TRANSACTION;
