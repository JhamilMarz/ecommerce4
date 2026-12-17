namespace Platform.SharedKernel.Results;

/// <summary>Outcome of an operation without a value: success or an <see cref="Results.Error"/>.</summary>
public class Result : IFailureFactory<Result>
{
    private static readonly Result _success = new(null);
    private readonly Error? _error;

    private protected Result(Error? failure) => _error = failure;

    public bool IsSuccess => _error is null;

    public bool IsFailure => !IsSuccess;

    public Error Error => _error ?? throw new InvalidOperationException("A successful result has no error.");

    public static Result Success() => _success;

    public static Result Failure(Error failure) => new(failure ?? throw new ArgumentNullException(nameof(failure)));

    public static Result<T> Success<T>(T value) => new(value);

    public static Result<T> Failure<T>(Error failure) => new(failure);

    public static implicit operator Result(Error failure) => Failure(failure);
}

/// <summary>Outcome of an operation: a <typeparamref name="T"/> value or an <see cref="Results.Error"/>.</summary>
public sealed class Result<T> : Result, IFailureFactory<Result<T>>
{
    private readonly T _value;

    internal Result(T value)
        : base(null) => _value = value;

    internal Result(Error failure)
        : base(failure ?? throw new ArgumentNullException(nameof(failure))) => _value = default!;

    public T Value => IsSuccess ? _value : throw new InvalidOperationException("A failed result has no value.");

    static Result<T> IFailureFactory<Result<T>>.Failure(Error failure) => new(failure);

    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(Error failure) => new(failure);
}
