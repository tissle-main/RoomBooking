using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using RoomBooking.WebAPI.Features.Payment.Options;

namespace RoomBooking.WebAPI.Features.Payment.Services;

/// <summary>
/// Checks <c>sha256=hex(HMACSHA256(secret, "{timestamp}.{body}"))</c> and rejects timestamps outside the tolerance window.
/// </summary>
public sealed class HmacWebhookSignatureVerifier(IOptions<PaymentOptions> thisOptions, TimeProvider thisTimeProvider) : IWebhookSignatureVerifier
{
    public static byte[] ComputeSignature(string secret, string timestamp, ReadOnlySpan<byte> body)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
        byte[] data = new byte[prefix.Length + body.Length];
        prefix.CopyTo(data, 0);
        body.CopyTo(data.AsSpan(prefix.Length));
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), data);
    }

    #region IWebhookSignatureVerifier
    public bool IsValid(ReadOnlySpan<byte> body, string? timestampHeader, string? signatureHeader)
    {
        PaymentOptions options = thisOptions.Value;
        if(string.IsNullOrEmpty(options.WebhookSecret)
           || !long.TryParse(timestampHeader, NumberStyles.None, CultureInfo.InvariantCulture, out long unixSeconds)
           || signatureHeader is null
           || !signatureHeader.StartsWith(PaymentWebhookHeaders.SignaturePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if(unixSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return false;
        }
        DateTimeOffset sentAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        if((thisTimeProvider.GetUtcNow() - sentAt).Duration() > TimeSpan.FromSeconds(options.WebhookToleranceSeconds))
        {
            return false;
        }

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(signatureHeader.AsSpan(PaymentWebhookHeaders.SignaturePrefix.Length));
        }
        catch(FormatException)
        {
            return false;
        }

        byte[] actual = ComputeSignature(options.WebhookSecret, timestampHeader!, body);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
    #endregion
}
