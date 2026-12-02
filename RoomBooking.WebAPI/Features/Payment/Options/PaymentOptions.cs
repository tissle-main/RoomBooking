using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Payment.Options;

public sealed class PaymentOptions
{
    public const string SectionName = "Payment";

    public PaymentProvider Provider { get; set; } = PaymentProvider.Simulator;

    [Required]
    [MinLength(16)]
    public string WebhookSecret { get; set; } = "";

    [Range(1, 3600)]
    public int WebhookToleranceSeconds { get; set; } = 300;

    public string SimulatorBaseUrl { get; set; } = "https+http://roombooking-paymentsim";
}
