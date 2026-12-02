namespace RoomBooking.PaymentSimulator.Endpoints.Simulation;

/// <summary>
/// Shared logic for demo commands that send a new event for a known payment.
/// </summary>
internal static class PaymentEventDispatcher
{
    public static string NewEventId()
    {
        return $"evt_{Guid.NewGuid():N}";
    }

    public static async Task<IResult> SendNewEventAsync(
        string paymentId,
        string type,
        string status,
        bool invalidSignature,
        PaymentStore store,
        WebhookSender sender,
        CancellationToken cancellationToken
    )
    {
        if(store.Find(paymentId) is not SimulatedPayment payment)
        {
            return Results.NotFound();
        }
        SimulatedEvent webhookEvent = new(NewEventId(), payment.PaymentId, type, DateTimeOffset.UtcNow);
        if(!invalidSignature)
        {
            //A forged delivery is not a real provider event, so it does not change the payment or become redeliverable.
            lock(payment)
            {
                payment.Status = status;
                payment.Events.Add(webhookEvent);
            }
        }
        return Results.Ok(await sender.SendAsync(webhookEvent, invalidSignature, cancellationToken));
    }
}
