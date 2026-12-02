using System.Text;
using RoomBooking.WebAPI.Features.Payment.Options;
using RoomBooking.WebAPI.Features.Payment.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RoomBooking.UnitTests.Features.Payment;

public sealed class HmacWebhookSignatureVerifierTests
{
    private const string Secret = "unit-test-webhook-secret-0123456789";
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"eventId":"evt_1","paymentId":"pay_1","type":"payment.succeeded","occurredAt":"2030-01-01T12:00:00Z"}""");

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }

    private static HmacWebhookSignatureVerifier CreateVerifier(DateTimeOffset now)
    {
        return new HmacWebhookSignatureVerifier(MsOptions.Create(new PaymentOptions { WebhookSecret = Secret }), new FixedTimeProvider(now));
    }

    private static string Timestamp(DateTimeOffset time)
    {
        return time.ToUnixTimeSeconds().ToString();
    }

    private static string Sign(string secret, string timestamp, byte[] body)
    {
        return PaymentWebhookHeaders.SignaturePrefix
               + Convert.ToHexStringLower(HmacWebhookSignatureVerifier.ComputeSignature(secret, timestamp, body));
    }

    [Test]
    public async ValueTask IsValid_ShouldAcceptCorrectSignature()
    {
        string timestamp = Timestamp(Now);

        bool isValid = CreateVerifier(Now).IsValid(Body, timestamp, Sign(Secret, timestamp, Body));

        await Assert.That(isValid).IsTrue();
    }

    [Test]
    public async ValueTask IsValid_ShouldRejectModifiedBody()
    {
        string timestamp = Timestamp(Now);
        string signature = Sign(Secret, timestamp, Body);
        byte[] modified = [.. Body];
        modified[^2] ^= 1;

        bool isValid = CreateVerifier(Now).IsValid(modified, timestamp, signature);

        await Assert.That(isValid).IsFalse();
    }

    [Test]
    public async ValueTask IsValid_ShouldRejectSignatureWithAnotherSecret()
    {
        string timestamp = Timestamp(Now);

        bool isValid = CreateVerifier(Now).IsValid(Body, timestamp, Sign("another-secret-0123456789", timestamp, Body));

        await Assert.That(isValid).IsFalse();
    }

    [Test]
    public async ValueTask IsValid_ShouldRejectChangedTimestamp()
    {
        string signature = Sign(Secret, Timestamp(Now), Body);

        bool isValid = CreateVerifier(Now).IsValid(Body, Timestamp(Now.AddSeconds(1)), signature);

        await Assert.That(isValid).IsFalse();
    }

    [Test]
    [Arguments(-301)]
    [Arguments(301)]
    public async ValueTask IsValid_ShouldRejectTimestampOutsideTolerance(int offsetSeconds)
    {
        string timestamp = Timestamp(Now.AddSeconds(offsetSeconds));

        bool isValid = CreateVerifier(Now).IsValid(Body, timestamp, Sign(Secret, timestamp, Body));

        await Assert.That(isValid).IsFalse();
    }

    [Test]
    [Arguments(null, "sha256=00")]
    [Arguments("not-a-number", "sha256=00")]
    [Arguments("1893499200", null)]
    [Arguments("1893499200", "md5=00")]
    [Arguments("1893499200", "sha256=not-hex")]
    public async ValueTask IsValid_ShouldRejectMalformedHeaders(string? timestamp, string? signature)
    {
        bool isValid = CreateVerifier(Now).IsValid(Body, timestamp, signature);

        await Assert.That(isValid).IsFalse();
    }
}
