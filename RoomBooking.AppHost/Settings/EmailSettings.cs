namespace RoomBooking.AppHost.Settings;

public sealed class EmailSettings
{
    public SmtpSettings Smtp { get; set; } = new();
    public SupportSettings Support { get; set; } = new();
}
