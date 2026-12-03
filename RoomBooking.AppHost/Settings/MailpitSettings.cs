namespace RoomBooking.AppHost.Settings;

public sealed class MailpitSettings
{
    public int HttpPort { get; set; } = 8025;
    public int SmtpPort { get; set; } = 1025;
    /// <summary>
    /// Keep the container and its messages between runs. Tests turn this off and use other ports,
    /// so they get their own Mailpit they can clear without touching messages from local runs.
    /// </summary>
    public bool Persistent { get; set; } = true;
}
