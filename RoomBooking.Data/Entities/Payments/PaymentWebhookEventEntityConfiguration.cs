using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.Payments;

public sealed class PaymentWebhookEventEntityConfiguration : IEntityTypeConfiguration<PaymentWebhookEventEntity>
{
    #region IEntityTypeConfiguration<PaymentWebhookEventEntity>
    public void Configure(EntityTypeBuilder<PaymentWebhookEventEntity> builder)
    {
        builder.HasKey(e => e.ProviderEventId);
        builder.Property(e => e.ProviderEventId).HasMaxLength(PaymentEntityConstraints.ProviderEventIdMaxLength);
        builder.Property(e => e.Type).IsRequired().HasMaxLength(PaymentEntityConstraints.EventTypeMaxLength);
        builder.Property(e => e.Outcome).IsRequired();
        builder.Property(e => e.ReceivedAt).IsRequired();
        builder.HasOne(e => e.PaymentAttempt).WithMany(a => a.WebhookEvents).HasForeignKey(e => e.PaymentAttemptId).IsRequired().OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => e.PaymentAttemptId);
    }
    #endregion
}
