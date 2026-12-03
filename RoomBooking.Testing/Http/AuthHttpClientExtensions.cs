using System.Net.Http.Json;
using RoomBooking.Data.Entities.Users;
using RoomBooking.WebAPI.Features.Auth.Handlers.LoginUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.RegisterUser;
using RoomBooking.WebAPI.Features.Auth.Handlers.GenerateTokens;
using RoomBooking.WebAPI.Features.Auth.Handlers.RefreshAccessToken;

namespace RoomBooking.Testing;

/// <summary>Calls the auth endpoints. The <c>AndRead</c> variants also read the body of a successful response.</summary>
public static class AuthHttpClientExtensions
{
    public static async ValueTask<HttpResponseMessage> SendRegisterUserAsync(
        this HttpClient httpClient,
        RegisterUserCommand command,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PostAsJsonAsync(RegisterUserEndpoint.UrlPath, command, cancellationToken);
    }

    public static async ValueTask<HttpResponseMessage> SendLoginUserAsync(
        this HttpClient httpClient,
        LoginUserCommand command,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PostAsJsonAsync(LoginUserEndpoint.UrlPath, command, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, LoginUserResponse? Response)> SendLoginUserAndReadAsync(
        this HttpClient httpClient,
        LoginUserCommand command,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendLoginUserAsync(command, cancellationToken);
        return (message, await message.ReadIfSuccessAsync<LoginUserResponse>(cancellationToken));
    }

    public static async ValueTask<HttpResponseMessage> SendGenerateTokensAsync(
        this HttpClient httpClient,
        UserEntity user,
        CancellationToken cancellationToken
    )
    {
        return await httpClient.PostAsJsonAsync(GenerateTokensEndpoint.UrlPath, user, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, GenerateTokensResponse? Response)> SendGenerateTokensAndReadAsync(
        this HttpClient httpClient,
        UserEntity user,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendGenerateTokensAsync(user, cancellationToken);
        return (message, await message.ReadIfSuccessAsync<GenerateTokensResponse>(cancellationToken));
    }

    public static async ValueTask<HttpResponseMessage> SendRefreshAccessTokenAsync(this HttpClient httpClient, CancellationToken cancellationToken)
    {
        return await httpClient.PutAsync(RefreshAccessTokenEndpoint.UrlPath, content: null, cancellationToken);
    }
    public static async ValueTask<(HttpResponseMessage Message, RefreshAccessTokenResponse? Response)> SendRefreshAccessTokenAndReadAsync(
        this HttpClient httpClient,
        CancellationToken cancellationToken
    )
    {
        HttpResponseMessage message = await httpClient.SendRefreshAccessTokenAsync(cancellationToken);
        return (message, await message.ReadIfSuccessAsync<RefreshAccessTokenResponse>(cancellationToken));
    }
}
