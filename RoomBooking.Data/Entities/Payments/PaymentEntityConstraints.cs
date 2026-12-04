namespace RoomBooking.Data.Entities.Payments;

public static class PaymentEntityConstraints
{
    public const int ProviderPaymentIdMaxLength = 100;
    public const int ProviderEventIdMaxLength = 100;
    public const int CurrencyMaxLength = 3;
    public const int EventTypeMaxLength = 50;
    public const int FailureReasonMaxLength = 1000;
    public const int ExchangeRateSourceMaxLength = 50;
    //Amounts (Amount and AmountTarget) are stored as decimal(18,2): up to 16 digits before the point and 2 after it.
    public const int AmountPrecision = 18;
    public const int AmountScale = 2;
    //Inverse rates can be tiny (1 IDR = 0.000050018 EUR), so the rate keeps 12 decimal places.
    public const int ExchangeRatePrecision = 28;
    public const int ExchangeRateScale = 12;
}
