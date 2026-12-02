using System.Collections.Concurrent;

namespace RoomBooking.PaymentSimulator;

/// <summary>
/// In-memory provider state. It lives as long as the simulator process, so the Room Booking API can be restarted
/// and the same events can still be redelivered.
/// </summary>
public sealed class PaymentStore
{
    private readonly ConcurrentDictionary<string, SimulatedPayment> thisPayments = new();
    private readonly ConcurrentDictionary<string, string> thisIdempotencyKeys = new();

    public SimulatedPayment Create(string? idempotencyKey, string reference, decimal amount, string currency)
    {
        if(!string.IsNullOrWhiteSpace(idempotencyKey)
           && thisIdempotencyKeys.TryGetValue(idempotencyKey, out string? existingId)
           && thisPayments.TryGetValue(existingId, out SimulatedPayment? existing))
        {
            return existing;
        }

        SimulatedPayment payment = new()
        {
            PaymentId = $"pay_{Guid.NewGuid():N}",
            Reference = reference,
            Amount = amount,
            Currency = currency,
            CreatedAt = DateTimeOffset.UtcNow
        };
        thisPayments[payment.PaymentId] = payment;
        if(!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            thisIdempotencyKeys[idempotencyKey] = payment.PaymentId;
        }
        return payment;
    }

    public IEnumerable<SimulatedPayment> GetAll()
    {
        return thisPayments.Values.OrderByDescending(p => p.CreatedAt);
    }

    /// <summary>Finds a payment by id; <c>latest</c> selects the most recently created one.</summary>
    public SimulatedPayment? Find(string paymentId)
    {
        if(paymentId == "latest")
        {
            return GetAll().FirstOrDefault();
        }
        return thisPayments.GetValueOrDefault(paymentId);
    }
}
