using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RoomBooking.Data.Entities.EmailOutbox;

public sealed class EmailOutboxEntityConfiguration : IEntityTypeConfiguration<EmailOutboxEntity>
{
    public void Configure(EntityTypeBuilder<EmailOutboxEntity> builder)
    {
        builder.HasKey(email => email.Id);
        builder.Property(email => email.Recipient).IsRequired().HasMaxLength(EmailOutboxEntityConstraints.RecipientMaxLength);
        builder.Property(email => email.Subject).IsRequired().HasMaxLength(EmailOutboxEntityConstraints.SubjectMaxLength);
        builder.Property(email => email.Body).IsRequired();
        builder.Property(email => email.CreatedAt).IsRequired();
        builder.Property(email => email.NextAttemptAt).IsRequired();
        builder.Property(email => email.Attempts).IsRequired();
        builder.Property(email => email.LastError).HasMaxLength(EmailOutboxEntityConstraints.LastErrorMaxLength);
        builder.HasIndex(email => new { email.SentAt, email.NextAttemptAt });
    }
}
