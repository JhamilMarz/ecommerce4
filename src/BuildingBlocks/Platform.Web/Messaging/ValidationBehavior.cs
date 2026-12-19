using FluentValidation;
using Mediator;
using Platform.SharedKernel.Results;

namespace Platform.Web.Messaging;

/// <summary>
/// Runs every validator of the message. On failure it returns a <see cref="ValidationError"/> and the handler
/// does not run. Applies to messages that return <see cref="Result"/> or <see cref="Result{T}"/>.
/// </summary>
internal sealed class ValidationBehavior<TMessage, TResponse>(IEnumerable<IValidator<TMessage>> validators)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
    where TResponse : IFailureFactory<TResponse>
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        Dictionary<string, List<string>>? errors = null;

        // One at a time: validators may share a scoped DbContext, which is not thread-safe.
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(message, cancellationToken).ConfigureAwait(false);
            foreach (var failure in result.Errors)
            {
                errors ??= new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var field = ValidationFailureMapper.FieldFor(failure);
                if (!errors.TryGetValue(field, out var codes))
                {
                    errors[field] = codes = [];
                }

                var code = ValidationFailureMapper.CodeFor(failure);
                if (!codes.Contains(code))
                {
                    codes.Add(code);
                }
            }
        }

        return errors is null
            ? await next(message, cancellationToken).ConfigureAwait(false)
            : TResponse.Failure(new ValidationError(
                errors.ToDictionary(e => e.Key, e => (IReadOnlyList<string>)e.Value, StringComparer.Ordinal)));
    }
}
