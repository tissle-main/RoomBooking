using RoomBooking.WebAPI.Features.Email.Services;

namespace RoomBooking.UnitTests.Features.Email;

public sealed class EmailOutboxWorkerTests
{
    [Test]
    [Arguments(1, 2)]
    [Arguments(2, 4)]
    [Arguments(3, 8)]
    [Arguments(8, 256)]
    [Arguments(9, 300)]     //512 seconds is over the limit
    [Arguments(100, 300)]
    [Arguments(int.MaxValue, 300)]
    public async ValueTask GetRetryDelay_ShouldDoubleWithEachAttempt_UpToFiveMinutes(int attempts, int expectedSeconds)
    {
        //Act
        TimeSpan delay = EmailOutboxWorker.GetRetryDelay(attempts);

        //Assert
        await Assert.That(delay).IsEqualTo(TimeSpan.FromSeconds(expectedSeconds));
    }
}
