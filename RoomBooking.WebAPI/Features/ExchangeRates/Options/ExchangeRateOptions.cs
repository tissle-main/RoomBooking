using System.ComponentModel.DataAnnotations;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Options;

public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    public ExchangeRateProviderKind Provider { get; set; } = ExchangeRateProviderKind.Frankfurter;

    public FrankfurterOptions Frankfurter { get; set; } = new();

    public FixedExchangeRateOptions Fixed { get; set; } = new();
}

public sealed class FrankfurterOptions
{
    public const string DefaultBaseUrl = "https://api.frankfurter.dev";

    [Required]
    [Url]
    public string BaseUrl { get; set; } = DefaultBaseUrl;

    /// <summary>
    /// Optional comma-separated Frankfurter provider keys (for example <c>ecb</c>). Empty means the blended rate,
    /// which Frankfurter averages from all its sources and which covers more currencies, UAH included.
    /// </summary>
    public string? Providers { get; set; }
}

public sealed class FixedExchangeRateOptions
{
    /// <summary>The currency the <see cref="Rates"/> are given against.</summary>
    [Required]
    [RegularExpression("^[A-Z]{3}$")]
    public string BaseCurrency { get; set; } = "EUR";

    /// <summary>
    /// Units of each currency per 1 <see cref="BaseCurrency"/>, for example <c>USD = 1.25</c>. A currency that is not listed
    /// (and is not the base) is unsupported.
    /// </summary>
    public Dictionary<string, decimal> Rates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The date reported for every fixed rate.</summary>
    public DateOnly RateDate { get; set; } = new(2026, 1, 1);
}
