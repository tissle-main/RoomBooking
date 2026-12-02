namespace RoomBooking.Data.Entities.EmailOutbox;

public sealed class EmailOutboxEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Recipient { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
