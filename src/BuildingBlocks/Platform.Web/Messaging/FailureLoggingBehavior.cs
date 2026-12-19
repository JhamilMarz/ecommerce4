using Mediator;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Results;

namespace Platform.Web.Messaging;

/// <summary>
/// Logs every failed <see cref="Result"/> in one place. Never the message content or the error description:
/// they can carry personal data. Exceptions are logged by the global exception handler.
/// </summary>
internal sealed partial class FailureLoggingBehavior<TMessage, TResponse>(
    TimeProvider time,
    ILogger<FailureLoggingBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
    where TResponse : Result
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var response = await next(message, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
        {
            var elapsed = time.GetElapsedTime(started);
            LogFailure(logger, typeof(TMessage).Name, response.Error.Code, (long)elapsed.TotalMilliseconds);
        }

        return response;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "{MessageType} failed with {ErrorCode} in {ElapsedMilliseconds} ms")]
    private static partial void LogFailure(
        ILogger logger,
        string messageType,
        string errorCode,
        long elapsedMilliseconds);
}
