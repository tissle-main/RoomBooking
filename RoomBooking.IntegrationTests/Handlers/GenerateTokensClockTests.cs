using ErrorOr;
using RoomBooking.Data;
using RoomBooking.Testing;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using RoomBooking.Data.Entities.Users;
using RoomBooking.Data.Entities.RefreshTokens;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Auth.Options;
using RoomBooking.WebAPI.Features.Auth.Services;
using RoomBooking.WebAPI.Features.Auth.Handlers.GenerateTokens;

namespace RoomBooking.IntegrationTests.Handlers;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class GenerateTokensClockTests(AppFixture thisApp)
{
    private const int ExpireDays = 7;

    private sealed class FixedOptions<T>(T value) : IOptionsSnapshot<T> where T : class
    {
        public T Value => value;
        public T Get(string? name) => value;
    }

    private sealed class FakeAccessTokenGenerator : IAccessTokenGenerator
    {
        public ValueTask<string> GenerateTokenAsync(UserEntity user, CancellationToken cancellationToken) => ValueTask.FromResult("access-token");
    }

    private sealed class FakeRefreshTokenGenerator : IRefreshTokenGenerator
    {
        public ValueTask<string> GenerateTokenAsync(int length, CancellationToken cancellationToken) => ValueTask.FromResult(Guid.NewGuid().ToString("N"));
    }

    [Test]
    public async ValueTask Handler_ShouldExpireRefreshTokenAfterConfiguredDaysFromNow(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAsync(cancellationToken);
        FakeTimeProvider clock = TestClock.Create();

        //Act
        ErrorOr<GenerateTokensResponse> result;
        await using(AppDbContext db = thisApp.CreateDbContext())
        {
            GenerateTokensHandler handler = new(
                db,
                new FixedOptions<RefreshTokenOptions>(new RefreshTokenOptions { ExpireDays = ExpireDays }),
                new FakeAccessTokenGenerator(),
                new FakeRefreshTokenGenerator(),
                clock
            );
            result = await handler.Handle(new GenerateTokensCommand(user), cancellationToken);
        }

        //Assert
        await Assert.That(result.IsError).IsFalse();
        RefreshTokenEntity token = await thisApp.ExecuteDbContextAsync(async db => await db.RefreshTokens.AsNoTracking().SingleAsync(cancellationToken));
        await Assert.That(token.ExpiresAt).IsEqualTo(clock.UtcNow().AddDays(ExpireDays));
    }
}
