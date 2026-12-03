namespace RoomBooking.AppHost.Settings;

public sealed class ExchangeRateSettings
{
    /// <summary>Exchange rate source used by the Web API: <c>Frankfurter</c> (default) or <c>Fixed</c>.</summary>
    public string Provider { get; set; } = "Frankfurter";

    /// <summary>Frankfurter address; the Web API uses https://api.frankfurter.dev when it is not set.</summary>
    public string? FrankfurterBaseUrl { get; set; }

    /// <summary>Optional Frankfurter provider keys (for example <c>ecb</c>); empty means the blended rate.</summary>
    public string? FrankfurterProviders { get; set; }

    /// <summary>The currency the fixed rates are given against; the Web API uses EUR when it is not set.</summary>
    public string? FixedBaseCurrency { get; set; }

    /// <summary>Units of each currency per 1 <see cref="FixedBaseCurrency"/> for the <c>Fixed</c> provider.</summary>
    public Dictionary<string, string> FixedRates { get; set; } = [];

    /// <summary>The date reported for fixed rates, in <c>yyyy-MM-dd</c>.</summary>
    public string? FixedRateDate { get; set; }
}
