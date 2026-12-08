using System.Text.Json;
using ErrorOr;
using Mediator;
using Microsoft.AspNetCore.Mvc;

namespace RoomBooking.WebAPI.Extensions;

public static class ErrorExtensions
{
    /// <summary>Metadata key of a validation error that holds the name of the invalid property.</summary>
    public const string PropertyNameMetadataKey = "PropertyName";

    /// <summary>
    /// The custom <see cref="ErrorType"/> (<see cref="Error.Custom"/>) of an error that means a service the request needs is down,
    /// answered with <c>503 Service Unavailable</c>.
    /// </summary>
    public const int ServiceUnavailableErrorType = StatusCodes.Status503ServiceUnavailable;

    /// <summary>
    /// The key of a validation error in the 422 response: the invalid property in JSON naming (<c>email</c>, <c>period.start</c>),
    /// or the error code when the error does not name a property.
    /// </summary>
    private static string GetValidationErrorKey(Error error)
    {
        if(error.Metadata?.GetValueOrDefault(PropertyNameMetadataKey) is string { Length: > 0 } propertyName)
        {
            return string.Join('.', propertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
        }
        return error.Code;
    }

    public static ProblemDetails ToProblemDetails(this Error error)
    {
        return new ProblemDetails()
        {
            Status = error.Type switch
            {
                ErrorType.Failure => StatusCodes.Status400BadRequest,
                ErrorType.Validation => StatusCodes.Status422UnprocessableEntity,
                ErrorType.Conflict => StatusCodes.Status409Conflict,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
                ErrorType.Forbidden => StatusCodes.Status403Forbidden,
                (ErrorType)ServiceUnavailableErrorType => StatusCodes.Status503ServiceUnavailable,
                //A custom error type that is an HTTP error status (Error.Custom(502, ...)) is that status.
                _ when (int)error.Type is >= 400 and <= 599 => (int)error.Type,
                _ => StatusCodes.Status500InternalServerError
            },
            Title = error.Code,
            Detail = error.Description,
        };
    }
    public static ProblemDetails ToProblemDetails(this List<Error>? errors)
    {
        if(errors is null || errors.Count == 0)
        {
            errors = [Error.Unexpected()];
        }
        if(errors.All(error => error.Type is ErrorType.Validation))
        {
            Error validationError = Error.Validation();
            return new HttpValidationProblemDetails()
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = validationError.Code,
                Detail = validationError.Description,
                Errors = errors
                    .GroupBy(GetValidationErrorKey)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray())
            };
        }
        ProblemDetails problemDetails = errors[0].ToProblemDetails();
        problemDetails.Extensions = errors.Skip(1).Select((error, index) =>
        {
            return new KeyValuePair<string, object?>(index.ToString(), error.ToProblemDetails());
        }).ToDictionary();
        return problemDetails;
    }
    public static IResult ToHttpResult<TValue>(this ErrorOr<TValue> errorOrValue)
    {
        if(errorOrValue.IsSuccess)
        {
            return typeof(TValue) == typeof(Unit) ? Results.NoContent() : Results.Ok(errorOrValue.Value);
        }
        return Results.Problem(errorOrValue.Errors.ToProblemDetails());
    }
}