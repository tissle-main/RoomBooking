namespace RoomBooking.AppHost.Settings;

public sealed class WebApiSettings
{
    /// <summary>
    /// Starts a second Web API process on the same database, so tests can check that the rules hold when requests are spread
    /// over several instances (RB-09: one booking per period, whichever instance takes the request).
    /// </summary>
    public bool SecondInstance { get; set; }
}
