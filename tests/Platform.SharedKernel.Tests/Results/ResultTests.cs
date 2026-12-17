using Platform.SharedKernel.Results;

namespace Platform.SharedKernel.Tests.Results;

public class ResultTests
{
    private static readonly Error _error = Error.NotFound("TEST.NOT_FOUND", "Not found");

    [Fact]
    public void Success_ReadError_Throws()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Throws<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void Failure_ExposesError()
    {
        var result = Result.Failure(_error);

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Same(_error, result.Error);
    }

    [Fact]
    public void Failure_NullError_Throws() =>
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));

    [Fact]
    public void GenericSuccess_ExposesValue_ReadErrorThrows()
    {
        var result = Result.Success(42);

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.Throws<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void GenericFailure_ExposesError_ReadValueThrows()
    {
        var result = Result.Failure<int>(_error);

        Assert.True(result.IsFailure);
        Assert.Same(_error, result.Error);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void GenericFailure_NullError_Throws() =>
        Assert.Throws<ArgumentNullException>(() => Result.Failure<int>(null!));

    [Fact]
    public void ImplicitConversion_FromValue_IsSuccess()
    {
        Result<string> result = "ok";

        Assert.True(result.IsSuccess);
        Assert.Equal("ok", result.Value);
    }

    [Fact]
    public void ImplicitConversion_FromError_IsGenericFailure()
    {
        Result<string> result = _error;

        Assert.True(result.IsFailure);
        Assert.Same(_error, result.Error);
    }

    [Fact]
    public void ImplicitConversion_FromError_IsFailure()
    {
        Result result = _error;

        Assert.True(result.IsFailure);
        Assert.Same(_error, result.Error);
    }

    [Fact]
    public void FailureFactory_GenericResult_CreatesFailureWithoutReflection()
    {
        var result = CreateFailure<Result<int>>(_error);

        Assert.True(result.IsFailure);
        Assert.Same(_error, result.Error);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void FailureFactory_Result_CreatesFailureWithoutReflection()
    {
        var result = CreateFailure<Result>(_error);

        Assert.True(result.IsFailure);
        Assert.Same(_error, result.Error);
    }

    // Same shape as a pipeline behavior: only the generic response type is known.
    private static TResponse CreateFailure<TResponse>(Error error)
        where TResponse : IFailureFactory<TResponse> =>
        TResponse.Failure(error);
}
