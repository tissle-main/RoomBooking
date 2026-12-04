using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Payments;

public sealed class PaymentAttemptEntityConfiguration : IEntityTypeConfiguration<PaymentAttemptEntity>
{
    public const string PendingAttemptPerBookingIndexName = "IX_PaymentAttempts_BookingId_Pending";
    public const string SucceededByCompletedAtIndexName = "IX_PaymentAttempts_CompletedAt_Succeeded";
    public const string ConversionWholeOrNoneCheckName = "CK_PaymentAttempts_Conversion_WholeOrNone";

    #region IEntityTypeConfiguration<PaymentAttemptEntity>
    public void Configure(EntityTypeBuilder<PaymentAttemptEntity> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.ProviderPaymentId).HasMaxLength(PaymentEntityConstraints.ProviderPaymentIdMaxLength);
        builder.Property(a => a.Amount).IsRequired().HasPrecision(PaymentEntityConstraints.AmountPrecision, PaymentEntityConstraints.AmountScale);
        builder.Property(a => a.Currency).IsRequired().HasMaxLength(PaymentEntityConstraints.CurrencyMaxLength);
        builder.Property(a => a.AmountTarget).HasPrecision(PaymentEntityConstraints.AmountPrecision, PaymentEntityConstraints.AmountScale);
        builder.Property(a => a.ExchangeRate).HasPrecision(PaymentEntityConstraints.ExchangeRatePrecision, PaymentEntityConstraints.ExchangeRateScale);
        builder.Property(a => a.ExchangeRateDate);
        builder.Property(a => a.ExchangeRateSource).HasMaxLength(PaymentEntityConstraints.ExchangeRateSourceMaxLength);
        //The conversion is stored whole or, for an older attempt whose rate is unknown, not at all.
        builder.ToTable(table => table.HasCheckConstraint(
            ConversionWholeOrNoneCheckName,
            $"([{nameof(PaymentAttemptEntity.AmountTarget)}] IS NULL AND [{nameof(PaymentAttemptEntity.ExchangeRate)}] IS NULL" +
            $" AND [{nameof(PaymentAttemptEntity.ExchangeRateDate)}] IS NULL AND [{nameof(PaymentAttemptEntity.ExchangeRateSource)}] IS NULL)" +
            $" OR ([{nameof(PaymentAttemptEntity.AmountTarget)}] IS NOT NULL AND [{nameof(PaymentAttemptEntity.ExchangeRate)}] IS NOT NULL" +
            $" AND [{nameof(PaymentAttemptEntity.ExchangeRateDate)}] IS NOT NULL AND [{nameof(PaymentAttemptEntity.ExchangeRateSource)}] IS NOT NULL)"
        ));
        builder.Property(a => a.Status).IsRequired();
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.FailureReason).HasMaxLength(PaymentEntityConstraints.FailureReasonMaxLength);
        builder.Property(a => a.RowVersion).IsRowVersion();
        builder.HasOne(a => a.Booking).WithMany(b => b.PaymentAttempts).HasForeignKey(a => a.BookingId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => a.ProviderPaymentId).IsUnique();
        builder.HasIndex(a => a.BookingId);
        //At most one attempt per booking may wait for the provider, so parallel pay requests cannot start two payments.
        builder.HasIndex(a => a.BookingId, PendingAttemptPerBookingIndexName)
            .IsUnique()
            .HasFilter($"[{nameof(PaymentAttemptEntity.Status)}] = {(int)PaymentAttemptStatus.Pending}");
        //The accounting export reads successful payments by the day they were confirmed.
        builder.HasIndex(a => a.CompletedAt, SucceededByCompletedAtIndexName)
            .HasFilter($"[{nameof(PaymentAttemptEntity.Status)}] = {(int)PaymentAttemptStatus.Succeeded}");
    }
    #endregion
}
