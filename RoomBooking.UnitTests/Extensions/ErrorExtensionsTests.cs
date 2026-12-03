using ErrorOr;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.UnitTests.Extensions;

public sealed class ErrorExtensionsTests
{
    private static Error FieldError(string code, string description, string propertyName)
    {
        return Error.Validation(code, description, new Dictionary<string, object> { [ErrorExtensions.PropertyNameMetadataKey] = propertyName });
    }

    [Test]
    public async ValueTask ToProblemDetails_ShouldKeyErrorsByField_WhenFieldsShareErrorCode()
    {
        //Arrange
        List<Error> errors =
        [
            FieldError("NotEmptyValidator", "'Email' must not be empty.", "Email"),
            FieldError("NotEmptyValidator", "'Password' must not be empty.", "Password")
        ];

        //Act
        ProblemDetails problem = errors.ToProblemDetails();

        //Assert
        await Assert.That(problem.Status).IsEqualTo(StatusCodes.Status422UnprocessableEntity);
        HttpValidationProblemDetails validation = (HttpValidationProblemDetails)problem;
        await Assert.That(validation.Errors.Keys).IsEquivalentTo(["email", "password"]);
        await Assert.That(validation.Errors["email"]).IsEquivalentTo(["'Email' must not be empty."]);
        await Assert.That(validation.Errors["password"]).IsEquivalentTo(["'Password' must not be empty."]);
    }

    [Test]
    public async ValueTask ToProblemDetails_ShouldCollectAllMessages_WhenFieldFailsSeveralRules()
    {
        //Arrange
        List<Error> errors =
        [
            FieldError("NotEmptyValidator", "'Currency' must not be empty.", "Currency"),
            FieldError("ExactLengthValidator", "'Currency' must be 3 characters in length.", "Currency")
        ];

        //Act
        HttpValidationProblemDetails validation = (HttpValidationProblemDetails)errors.ToProblemDetails();

        //Assert
        await Assert.That(validation.Errors.Keys).IsEquivalentTo(["currency"]);
        await Assert.That(validation.Errors["currency"]).IsEquivalentTo(
            ["'Currency' must not be empty.", "'Currency' must be 3 characters in length."], TUnit.Assertions.Enums.CollectionOrdering.Matching
        );
    }

    [Test]
    public async ValueTask ToProblemDetails_ShouldUseCamelCaseForNestedProperties()
    {
        //Arrange
        List<Error> errors = [FieldError("LessThanValidator", "Start must be before end.", "Period.StartTime")];

        //Act
        HttpValidationProblemDetails validation = (HttpValidationProblemDetails)errors.ToProblemDetails();

        //Assert
        await Assert.That(validation.Errors.Keys).IsEquivalentTo(["period.startTime"]);
    }

    [Test]
    public async ValueTask ToProblemDetails_ShouldKeyByCode_WhenErrorHasNoProperty()
    {
        //Arrange
        List<Error> errors =
        [
            Error.Validation("Payment.WebhookPayloadInvalid", "The body is empty."),
            Error.Validation("Payment.WebhookPayloadInvalid", "The body is not JSON.")
        ];

        //Act
        HttpValidationProblemDetails validation = (HttpValidationProblemDetails)errors.ToProblemDetails();

        //Assert
        await Assert.That(validation.Errors.Keys).IsEquivalentTo(["Payment.WebhookPayloadInvalid"]);
        await Assert.That(validation.Errors["Payment.WebhookPayloadInvalid"]).Count().IsEqualTo(2);
    }
}
