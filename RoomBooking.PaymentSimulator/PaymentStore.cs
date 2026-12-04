using System.Collections.Concurrent;

namespace RoomBooking.PaymentSimulator;

/// <summary>
/// In-memory provider state. It lives as long as the simulator process, so the Room Booking API can be restarted
/// and the same events can still be redelivered.
/// </summary>
public sealed class PaymentStore
{
    private readonly ConcurrentDictionary<string, SimulatedPayment> thisPayments = new();
    private readonly ConcurrentDictionary<string, SimulatedPayment> thisPaymentsByIdempotencyKey = new();

    /// <summary>
    /// Registers a payment. Requests with the same <paramref name="idempotencyKey"/> get the same payment, also when they arrive at
    /// the same moment (a double click sent through two Web API instances): the key is bound to its payment atomically. Without a key
    /// every request creates a new payment.
    /// </summary>
    public SimulatedPayment Create(string? idempotencyKey, string reference, decimal amount, string currency)
    {
        if(string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Add(New(reference, amount, currency));
        }

        //GetOrAdd may run the factory for several racing requests, but stores and returns one payment to all of them.
        //Only that one is then listed; the payments the other factory calls built are dropped unseen.
        SimulatedPayment payment = thisPaymentsByIdempotencyKey.GetOrAdd(idempotencyKey, _ => New(reference, amount, currency));
        return Add(payment);
    }

    private static SimulatedPayment New(string reference, decimal amount, string currency)
    {
        return new SimulatedPayment
        {
            PaymentId = $"pay_{Guid.NewGuid():N}",
            Reference = reference,
            Amount = amount,
            Currency = currency,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>Lists the payment; a payment already listed (a repeated request with its key) is kept as it is.</summary>
    private SimulatedPayment Add(SimulatedPayment payment)
    {
        return thisPayments.GetOrAdd(payment.PaymentId, payment);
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
