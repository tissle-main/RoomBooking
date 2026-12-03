using ErrorOr;
using Mediator;
using FluentValidation;
using FluentValidation.Results;
using RoomBooking.WebAPI.Extensions;

namespace RoomBooking.WebAPI.Behaviors.Validation;

public sealed class ValidationBehavior<TMessage, TErrorOrValue>(IEnumerable<IValidator<TMessage>> thisValidators) : BehaviorBase<TMessage, TErrorOrValue>
    where TMessage : IMessage
    where TErrorOrValue : IErrorOr 
{
    #region Base
    public override async ValueTask<TErrorOrValue> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TErrorOrValue> next,
        CancellationToken cancellationToken
    )
    {
        if(!thisValidators.Any())
        {
            return await next(message, cancellationToken);
        }
        ValidationContext<TMessage> context = new(message);
        ValidationResult[] results = await Task.WhenAll(
            thisValidators.Select(v => v.ValidateAsync(context, cancellationToken))
        );
        //The property name tells the client which field failed; several fields can fail with the same validator code.
        List<Error> failures = results.SelectMany(r => r.Errors)
            .Select(error => Error.Validation(
                error.ErrorCode,
                error.ErrorMessage,
                new Dictionary<string, object> { [ErrorExtensions.PropertyNameMetadataKey] = error.PropertyName }
            ))
            .ToList();
        if(failures.Count != 0)
        {
            return FromErrors(failures);
        }
        return await next(message, cancellationToken);
    }
    #endregion
}