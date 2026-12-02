using ErrorOr;

namespace RoomBooking.WebAPI.Features.Email;

public static class EmailErrors
{
    public const string SmtpNotConfiguredErrorCode = "Email.SmtpNotConfigured";
    public const string DeliveryFailedErrorCode = "Email.DeliveryFailed";

    public static Error SmtpNotConfigured()
    {
        return Error.Failure(SmtpNotConfiguredErrorCode, "SMTP is not configured.");
    }

    public static Error DeliveryFailed(string message)
    {
        return Error.Failure(DeliveryFailedErrorCode, message);
    }
}
