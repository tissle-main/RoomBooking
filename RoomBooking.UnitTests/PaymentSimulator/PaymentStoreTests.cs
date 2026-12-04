using RoomBooking.PaymentSimulator;

namespace RoomBooking.UnitTests.PaymentSimulator;

public sealed class PaymentStoreTests
{
    private const int ThreadCount = 50;

    /// <summary>
    /// Calls <see cref="PaymentStore.Create"/> from <see cref="ThreadCount"/> threads released together by a barrier, so the
    /// calls overlap as much as the machine allows, and returns every payment they got.
    /// </summary>
    private static SimulatedPayment[] CreateInParallel(PaymentStore store, Func<int, string?> keyFor)
    {
        using Barrier barrier = new(ThreadCount);
        SimulatedPayment[] payments = new SimulatedPayment[ThreadCount];
        Thread[] threads = Enumerable.Range(0, ThreadCount).Select(index => new Thread(() =>
        {
            barrier.SignalAndWait();
            payments[index] = store.Create(keyFor(index), "attempt", 10m, "EUR");
        })).ToArray();
        foreach(Thread thread in threads)
        {
            thread.Start();
        }
        foreach(Thread thread in threads)
        {
            thread.Join();
        }
        return payments;
    }

    [Test]
    [Repeat(20)]
    public async ValueTask Create_ShouldGiveOnePayment_ForParallelRequestsWithSameKey()
    {
        //Arrange
        PaymentStore store = new();

        //Act
        SimulatedPayment[] payments = CreateInParallel(store, _ => "attempt-1");

        //Assert
        await Assert.That(payments.Select(p => p.PaymentId).Distinct().Count()).IsEqualTo(1);
        await Assert.That(store.GetAll().Count()).IsEqualTo(1);
        await Assert.That(store.GetAll().Single()).IsSameReferenceAs(payments[0]);
    }

    [Test]
    public async ValueTask Create_ShouldGiveOnePaymentPerKey_ForParallelRequestsWithDifferentKeys()
    {
        //Arrange
        PaymentStore store = new();

        //Act
        SimulatedPayment[] payments = CreateInParallel(store, index => $"attempt-{index % 5}");

        //Assert
        await Assert.That(payments.Select(p => p.PaymentId).Distinct().Count()).IsEqualTo(5);
        await Assert.That(store.GetAll().Count()).IsEqualTo(5);
    }

    [Test]
    public async ValueTask Create_ShouldGiveNewPaymentEachTime_WithoutKey()
    {
        //Arrange
        PaymentStore store = new();

        //Act
        SimulatedPayment[] payments = CreateInParallel(store, _ => null);

        //Assert
        await Assert.That(payments.Select(p => p.PaymentId).Distinct().Count()).IsEqualTo(ThreadCount);
        await Assert.That(store.GetAll().Count()).IsEqualTo(ThreadCount);
    }

    [Test]
    public async ValueTask Create_ShouldReturnExistingPayment_WhenKeyIsRepeated()
    {
        //Arrange
        PaymentStore store = new();
        SimulatedPayment first = store.Create("attempt-1", "attempt", 10m, "EUR");

        //Act
        SimulatedPayment repeated = store.Create("attempt-1", "attempt", 10m, "EUR");

        //Assert
        await Assert.That(repeated).IsSameReferenceAs(first);
        await Assert.That(store.GetAll().Count()).IsEqualTo(1);
    }
}
