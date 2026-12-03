using ErrorOr;

namespace RoomBooking.WebAPI.Features.ExchangeRates.Services;

public interface ICurrencyConverter
{
    /// <summary>
    /// Converts <paramref name="amount"/> in <paramref name="from"/> to <paramref name="to"/> at the current rate.
    /// When both currencies are the same the amount is returned as is, without asking the rate provider.
    /// </summary>
    public abstract ValueTask<ErrorOr<CurrencyConversion>> ConvertAsync(decimal amount, string from, string to, CancellationToken cancellationToken);
}
