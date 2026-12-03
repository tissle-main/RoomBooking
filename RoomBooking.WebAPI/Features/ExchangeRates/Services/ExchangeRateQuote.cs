namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

/// <summary>"1 <paramref name="From"/> = <paramref name="Rate"/> <paramref name="To"/>", observed on <paramref name="Date"/>.</summary>
/// <param name="Date">The date the provider reports for the rate, which may be earlier than today (weekends, holidays).</param>
/// <param name="Source">Where the rate came from, for example <c>Frankfurter:blended</c>.</param>
public sealed record class ExchangeRateQuote(string From, string To, decimal Rate, DateOnly Date, string Source);
