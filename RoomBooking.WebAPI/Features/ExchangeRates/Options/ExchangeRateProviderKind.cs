namespace RoomBooking.WebAPI.Features.ExchangeRates.Options;

/// <summary>Exchange rate source selected by <c>ExchangeRates:Provider</c>.</summary>
public enum ExchangeRateProviderKind
{
    /// <summary>The public Frankfurter API (https://frankfurter.dev).</summary>
    Frankfurter,
    /// <summary>Rates from configuration (<c>ExchangeRates:Fixed:Rates</c>), for automated tests and offline runs.</summary>
    Fixed
}
