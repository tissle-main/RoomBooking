namespace RoomBooking.AppHost.Settings;

public sealed class MailpitSettings
{
    public int HttpPort { get; set; } = 8025;
    public int SmtpPort { get; set; } = 1025;
}
