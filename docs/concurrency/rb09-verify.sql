-- RB-09: independent check that no room holds two active bookings for the same moment.
-- Run against the database the Web API uses (appdb for a local run, appdb_tests for the integration tests), e.g. in DbGate.
--
-- "Active" is the same rule as BookingQueries.OccupyingPeriod: not cancelled and either free, paid, or waiting for payment
-- with a hold that has not expired. PaymentState is stored as an int: 0 NotRequired, 1 PendingPayment, 2 PaymentSucceded, 3 PaymentFailed.
-- Periods touch without overlapping when one ends exactly when the other starts (10:00-11:00 and 11:00-12:00).

-- 1. Active bookings per room and period: after the 20-request scenario the room has exactly one row with ActiveBookings = 1.
WITH Active AS (
    SELECT b.Id, b.RoomId, b.StartTime, b.EndTime
    FROM Bookings AS b
    WHERE b.Cancelled = 0
      AND (b.PaymentState IN (0, 2) OR (b.PaymentState = 1 AND b.PendingPaymentExpireAt > SYSUTCDATETIME()))
)
SELECT r.Name AS Room, a.RoomId, a.StartTime, a.EndTime, COUNT(*) AS ActiveBookings
FROM Active AS a
JOIN Rooms AS r ON r.Id = a.RoomId
GROUP BY r.Name, a.RoomId, a.StartTime, a.EndTime
ORDER BY r.Name, a.StartTime;

-- 2. Pairs of active bookings of one room whose periods overlap: must return no rows.
WITH Active AS (
    SELECT b.Id, b.RoomId, b.StartTime, b.EndTime
    FROM Bookings AS b
    WHERE b.Cancelled = 0
      AND (b.PaymentState IN (0, 2) OR (b.PaymentState = 1 AND b.PendingPaymentExpireAt > SYSUTCDATETIME()))
)
SELECT a.RoomId, a.Id AS FirstBooking, a.StartTime AS FirstStart, a.EndTime AS FirstEnd,
       b.Id AS SecondBooking, b.StartTime AS SecondStart, b.EndTime AS SecondEnd
FROM Active AS a
JOIN Active AS b
  ON b.RoomId = a.RoomId
 AND a.Id < b.Id
 AND a.StartTime < b.EndTime
 AND a.EndTime > b.StartTime;
