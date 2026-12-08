using ErrorOr;
using Microsoft.AspNetCore.Http;

namespace RoomBooking.WebAPI.Features.Maintenance;

public static class MaintenanceErrors
{
    public const string SourceUnavailableErrorCode = "Maintenance.SourceUnavailable";
    public const string SourceTimeoutErrorCode = "Maintenance.SourceTimeout";
    public const string SourceResponseInvalidErrorCode = "Maintenance.SourceResponseInvalid";
    public const string ImportInProgressErrorCode = "Maintenance.ImportInProgress";

    /// <summary>The service could not be reached or answered with an error status; <c>502</c>.</summary>
    public static Error SourceUnavailable(string detail)
    {
        return Error.Custom(StatusCodes.Status502BadGateway, SourceUnavailableErrorCode, $"The maintenance service is unavailable: {detail}. The last imported schedule is kept.");
    }

    /// <summary>The service did not answer within <c>Maintenance:TimeoutSeconds</c>; <c>504</c>.</summary>
    public static Error SourceTimeout(int timeoutSeconds)
    {
        return Error.Custom(StatusCodes.Status504GatewayTimeout, SourceTimeoutErrorCode, $"The maintenance service did not answer within {timeoutSeconds} s. The last imported schedule is kept.");
    }

    /// <summary>The answer is not a valid list of maintenance windows; <c>502</c>. One error per problem found.</summary>
    public static Error SourceResponseInvalid(string detail)
    {
        return Error.Custom(StatusCodes.Status502BadGateway, SourceResponseInvalidErrorCode, $"The maintenance service answered with an invalid list: {detail}. The last imported schedule is kept.");
    }

    public static Error ImportInProgress()
    {
        return Error.Conflict(ImportInProgressErrorCode, "Another import of maintenance windows is in progress. Try again later.");
    }
}
