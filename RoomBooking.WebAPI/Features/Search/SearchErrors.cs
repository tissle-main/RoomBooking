using ErrorOr;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Features.Search;

public static class SearchErrors
{
    public const string UnavailableErrorCode = "Search.Unavailable";

    /// <summary>
    /// Meilisearch did not answer, answered too late, or has no room index yet. The rest of the API keeps working; the client can
    /// retry later. Mapped to <c>503 Service Unavailable</c>.
    /// </summary>
    public static Error Unavailable()
    {
        return Error.Custom(
            ErrorExtensions.ServiceUnavailableErrorType,
            UnavailableErrorCode,
            "Room search is unavailable right now. Bookings and the schedule still work; try the search again later."
        );
    }
}
