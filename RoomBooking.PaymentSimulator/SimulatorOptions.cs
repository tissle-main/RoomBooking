using System.ComponentModel.DataAnnotations;

namespace RoomBooking.PaymentSimulator;

public sealed class SimulatorOptions
{
    public const string SectionName = "Simulator";

    /// <summary>Absolute URL of the Room Booking webhook endpoint.</summary>
    [Required]
    [Url]
    public string WebhookUrl { get; set; } = "";

    /// <summary>Secret shared with the Room Booking API for HMAC signatures.</summary>
    [Required]
    [MinLength(16)]
    public string WebhookSecret { get; set; } = "";
}
