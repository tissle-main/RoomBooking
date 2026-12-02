namespace RoomBooking.AppHost.Settings;

public sealed class PaymentSettings
{
    /// <summary>Payment implementation used by the Web API. Only <c>Simulator</c> is available.</summary>
    public string Provider { get; set; } = "Simulator";
}
