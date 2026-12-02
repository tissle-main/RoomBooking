using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Payments;

public sealed class PaymentAttemptEntityConfiguration : IEntityTypeConfiguration<PaymentAttemptEntity>
{
    #region IEntityTypeConfiguration<PaymentAttemptEntity>
    public void Configure(EntityTypeBuilder<PaymentAttemptEntity> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.ProviderPaymentId).HasMaxLength(PaymentEntityConstraints.ProviderPaymentIdMaxLength);
        builder.Property(a => a.Amount).IsRequired().HasPrecision(18, 2);
        builder.Property(a => a.Currency).IsRequired().HasMaxLength(PaymentEntityConstraints.CurrencyMaxLength);
        builder.Property(a => a.Status).IsRequired();
        builder.Property(a => a.CreatedAt).IsRequired();
        builder.Property(a => a.FailureReason).HasMaxLength(PaymentEntityConstraints.FailureReasonMaxLength);
        builder.Property(a => a.RowVersion).IsRowVersion();
        builder.HasOne(a => a.Booking).WithMany(b => b.PaymentAttempts).HasForeignKey(a => a.BookingId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(a => a.ProviderPaymentId).IsUnique();
        builder.HasIndex(a => a.BookingId);
    }
    #endregion
}
