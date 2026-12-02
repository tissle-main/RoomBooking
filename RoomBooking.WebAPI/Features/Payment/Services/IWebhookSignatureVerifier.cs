namespace RoomBooking.WebAPI.Features.Payment.Services;

public interface IWebhookSignatureVerifier
{
    public abstract bool IsValid(ReadOnlySpan<byte> body, string? timestampHeader, string? signatureHeader);
}
