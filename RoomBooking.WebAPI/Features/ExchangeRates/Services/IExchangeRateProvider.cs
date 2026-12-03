using ErrorOr;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

/// <summary>A replaceable source of exchange rates. Implementations are selected by <c>ExchangeRates:Provider</c>.</summary>
public interface IExchangeRateProvider
{
    /// <summary>
    /// Returns how many units of <paramref name="to"/> equal 1 unit of <paramref name="from"/>, or
    /// <see cref="ExchangeRateErrors.UnsupportedCurrency"/> or <see cref="ExchangeRateErrors.ProviderUnavailable"/>.
    /// </summary>
    public abstract ValueTask<ErrorOr<ExchangeRateQuote>> GetRateAsync(string from, string to, CancellationToken cancellationToken);
}
