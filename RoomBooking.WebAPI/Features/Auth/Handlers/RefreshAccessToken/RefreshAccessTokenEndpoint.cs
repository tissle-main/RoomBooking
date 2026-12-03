using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Features.Auth.Handlers.GenerateTokens;

namespace RoomBooking.WebAPI.Features.Auth.Handlers.RefreshAccessToken;

public static class RefreshAccessTokenEndpoint
{
    public const string UrlPath = "/api/auth/refresh-token";

    public static async Task<IResult> RefreshAccessToken(
        [FromServices] IMediator mediator,
        CancellationToken cancellationToken
    )
    {
        ErrorOr<RefreshAccessTokenResponse> result = await mediator.Send(new RefreshAccessTokenCommand(), cancellationToken);
        return result.ToHttpResult();
    }
    public static RouteHandlerBuilder AddRefreshAccessTokenProductionProblems(this RouteHandlerBuilder builder)
    {
        builder.ProducesProblem(StatusCodes.Status401Unauthorized);
        return builder.AddGenerateTokensProductionProblems();
    }
    public static void MapRefreshAccessTokenEndpoint(this IEndpointRouteBuilder builder)
    {
        RouteHandlerBuilder route = builder.MapPut(UrlPath, RefreshAccessToken);
        route.WithName(nameof(RefreshAccessToken));
        route.Produces<RefreshAccessTokenResponse>(StatusCodes.Status200OK);
        route.AddRefreshAccessTokenProductionProblems();
    }
}