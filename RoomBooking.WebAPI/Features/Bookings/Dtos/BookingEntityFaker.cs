using Bogus;
using RoomBooking.Data.Entities.Bookings;

namespace RoomBooking.WebAPI.Features.Bookings.Dtos;

public static class BookingEntityFaker
{
    private static Faker Faker { get; } = new();

    extension(Faker<BookingEntity> thisFaker)
    {
        public Faker<BookingEntity> Valid(Guid roomId = default)
        {
            DateTimeOffset startTime = DateTimeOffset.UtcNow;
            return thisFaker.CustomInstantiator(gen => new BookingEntity()
            {
                Title = gen.Name.FullName(),
                StartTime = startTime.AddMinutes(gen.Random.Int(0, 59)),
                EndTime = startTime.AddHours(1).AddMinutes(gen.Random.Int(0, 59)),
                RoomId = roomId
            });
        }
        public Faker<BookingEntity> WithUserId(Guid userId)
        {
            return thisFaker.RuleFor(b => b.UserId, userId);
        }
        public Faker<BookingEntity> WithBookingPeriod(DateTimeOffset startTime, DateTimeOffset endTime)
        {
            thisFaker.RuleFor(b => b.StartTime, startTime);
            return thisFaker.RuleFor(b => b.EndTime, endTime);
        }
        public Faker<BookingEntity> WithPaymentState(BookingPaymentState paymentState)
        {
            return thisFaker.RuleFor(b => b.PaymentState, paymentState);
        }
        public Faker<BookingEntity> WithPendingPaymentExpiresAt(DateTime expiresAt)
        {
            return thisFaker.RuleFor(b => b.PendingPaymentExpireAt, expiresAt);
        }
        public Faker<BookingEntity> WithEmptyTitle()
        {
            return thisFaker.RuleFor(b => b.Title, string.Empty);
        }
        public Faker<BookingEntity> WithTooLargeTitle()
        {
            return thisFaker.RuleFor(b => b.Title, gen => gen.Random.String2(BookingEntityConstaints.TitleMaxLength + 1));
        }
        public Faker<BookingEntity> WithInvalidBookingPeriod()
        {
            thisFaker.RuleFor(b => b.StartTime, DateTimeOffset.UtcNow);
            return thisFaker.RuleFor(b => b.EndTime, DateTimeOffset.UtcNow.AddHours(-1));
        }
        public Faker<BookingEntity> Cancelled()
        {
            return thisFaker.RuleFor(b => b.Cancelled, true);
        }
    }
}