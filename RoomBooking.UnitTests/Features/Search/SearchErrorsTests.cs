using ErrorOr;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;
using RoomBooking.WebAPI.Features.Search;

namespace RoomBooking.UnitTests.Features.Search;

public sealed class SearchErrorsTests
{
    [Test]
    public async ValueTask Unavailable_ShouldBecome503()
    {
        //Act
        ProblemDetails problem = new List<Error> { SearchErrors.Unavailable() }.ToProblemDetails();

        //Assert
        await Assert.That(problem.Status).IsEqualTo(StatusCodes.Status503ServiceUnavailable);
        await Assert.That(problem.Title).IsEqualTo(SearchErrors.UnavailableErrorCode);
    }
}
