using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.Email.Options;

public sealed class SupportEmailOptions
{
    public const string SectionName = "Email:Support";

    /// <summary>Where notifications for the support team, such as late payments that need a refund, are sent.</summary>
    [EmailAddress]
    public string? Address { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Address);
}
