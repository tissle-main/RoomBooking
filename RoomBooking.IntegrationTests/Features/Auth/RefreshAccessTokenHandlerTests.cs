using RoomBooking.Testing;
using System.Net;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Data.Entities.Users;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.Data.Entities.RefreshTokens;
using RoomBooking.WebAPI.Features.Auth.Handlers.RefreshAccessToken;

namespace RoomBooking.IntegrationTests.Features.Auth;

[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class RefreshAccessTokenHandlerTests(AppFixture thisApp)
{
    [Test]
    public async ValueTask Handler_ShouldReplaceRefreshToken(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        (UserEntity user, _) = await thisApp.AddUserAndLoginAsync(cancellationToken);
        RefreshTokenEntity oldRefreshToken = await thisApp.ExecuteDbContextAsync(async db =>
        {
            return await db.RefreshTokens.SingleAsync(cancellationToken);
        });
        thisApp.HttpClient.DefaultRequestHeaders.Add("Cookie", $"{HttpContextExtensions.RefreshTokenKey}={oldRefreshToken.Value}");

        //Act
        (HttpResponseMessage message, RefreshAccessTokenResponse? response) = await thisApp.HttpClient.SendRefreshAccessTokenAndReadAsync(cancellationToken);

        //Assert
        await Assert.That(message.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(response).IsNotNull();
        await Assert.That(response!.User.Email).IsEqualTo(user.Email);
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            RefreshTokenEntity? newRefreshToken = await db.RefreshTokens.SingleOrDefaultAsync(cancellationToken);
            await Assert.That(newRefreshToken).IsNotNull();
            await Assert.That(newRefreshToken!.Id).IsNotEqualTo(oldRefreshToken.Id);
            await Assert.That(newRefreshToken.Value).IsNotEqualTo(oldRefreshToken.Value);
        });
    }

    /// <summary>A refresh token works once: after it was exchanged, a stolen copy of it must not give new tokens.</summary>
    [Test]
    public async ValueTask Handler_ShouldFail_WhenRefreshTokenWasAlreadyUsed(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        string usedToken = await thisApp.ExecuteDbContextAsync(async db =>
            await db.RefreshTokens.Select(token => token.Value).SingleAsync(cancellationToken));
        thisApp.HttpClient.DefaultRequestHeaders.Add("Cookie", $"{HttpContextExtensions.RefreshTokenKey}={usedToken}");
        using HttpResponseMessage firstRefresh = await thisApp.HttpClient.SendRefreshAccessTokenAsync(cancellationToken);
        await Assert.That(firstRefresh.StatusCode).IsEqualTo(HttpStatusCode.OK);

        //Act
        using HttpResponseMessage secondRefresh = await thisApp.HttpClient.SendRefreshAccessTokenAsync(cancellationToken);

        //Assert
        await Assert.That(secondRefresh.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenRefreshTokenNotFound(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        RefreshTokenEntity refreshToken = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RefreshTokenEntity entity = await db.RefreshTokens.SingleAsync(cancellationToken);
            db.RefreshTokens.Remove(entity);
            await db.SaveChangesAsync(cancellationToken);
            return entity;
        });
        thisApp.HttpClient.DefaultRequestHeaders.Add("Cookie", $"{HttpContextExtensions.RefreshTokenKey}={refreshToken.Value}");

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendRefreshAccessTokenAsync(cancellationToken);

        //Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    [Test]
    public async ValueTask Handler_ShouldFail_WhenRefreshTokenExpired(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        RefreshTokenEntity refreshToken = await thisApp.ExecuteDbContextAsync(async db =>
        {
            RefreshTokenEntity entity = await db.RefreshTokens.SingleAsync(cancellationToken);
            entity.ExpiresAt = DateTime.UtcNow.AddDays(-1);
            db.RefreshTokens.Update(entity);
            await db.SaveChangesAsync(cancellationToken);
            return entity;
        });
        thisApp.HttpClient.DefaultRequestHeaders.Add("Cookie", $"{HttpContextExtensions.RefreshTokenKey}={refreshToken.Value}");

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendRefreshAccessTokenAsync(cancellationToken);

        //Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }
}