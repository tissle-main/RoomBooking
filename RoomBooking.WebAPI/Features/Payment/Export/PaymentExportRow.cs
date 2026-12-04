namespace RoomBooking.WebAPI.Features.Payment.Export;

/// <summary>
/// One successful payment in the accounting export: a payment attempt the provider confirmed. <see cref="AmountEur"/> is the amount
/// converted when the attempt was created (<c>Round(Amount * ExchangeRate, 2)</c>), not recalculated at export time.
/// <see cref="ExchangeRate"/> and <see cref="AmountEur"/> are <c>null</c> for an older payment in another currency than EUR, made
/// before rates were stored: its amount in EUR is unknown, not zero.
/// <see cref="IsLate"/> means the payment was confirmed when the booking's payment hold had already ended: the booking was not
/// confirmed and the money has to be refunded.
/// </summary>
public sealed record class PaymentExportRow(
    Guid PaymentId,
    string ProviderPaymentId,
    Guid BookingId,
    DateTime ConfirmedAtUtc,
    decimal Amount,
    string Currency,
    decimal? ExchangeRate,
    decimal? AmountEur,
    bool IsLate
);
