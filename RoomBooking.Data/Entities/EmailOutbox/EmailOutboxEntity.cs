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
    //The claim of the worker that is sending the email: only it may record the result, and only until ClaimedUntil. A worker
    //that stops while sending leaves the claim to expire, and then any worker may take the email again.
    public Guid? ClaimId { get; set; }
    public DateTime? ClaimedUntil { get; set; }
}
