namespace Platform.SharedKernel.Results;

/// <summary>Generic codes shared by all modules. Keep in sync with docs/errors.md (checked by a test).</summary>
public static class GeneralErrorCodes
{
    public const string Validation = "GENERAL.VALIDATION";
    public const string Unauthorized = "GENERAL.UNAUTHORIZED";
    public const string Forbidden = "GENERAL.FORBIDDEN";
    public const string NotFound = "GENERAL.NOT_FOUND";
    public const string Conflict = "GENERAL.CONFLICT";
    public const string MethodNotAllowed = "GENERAL.METHOD_NOT_ALLOWED";
    public const string UnsupportedMediaType = "GENERAL.UNSUPPORTED_MEDIA_TYPE";
    public const string RateLimited = "GENERAL.RATE_LIMITED";
    public const string Unexpected = "GENERAL.UNEXPECTED";
}

/// <summary>Field-level codes used in <see cref="ValidationError.Errors"/>. Keep in sync with docs/errors.md (checked by a test).</summary>
public static class ValidationErrorCodes
{
    public const string Required = "VALIDATION.REQUIRED";
    public const string MaxLength = "VALIDATION.MAX_LENGTH";
    public const string InvalidFormat = "VALIDATION.INVALID_FORMAT";
    public const string OutOfRange = "VALIDATION.OUT_OF_RANGE";

    /// <summary>Fallback when a validation rule has no specific code.</summary>
    public const string Invalid = "VALIDATION.INVALID";
}
