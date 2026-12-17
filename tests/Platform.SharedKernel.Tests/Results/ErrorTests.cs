using Platform.SharedKernel.Results;

namespace Platform.SharedKernel.Tests.Results;

public class ErrorTests
{
    public static TheoryData<Func<string, string, Error>, ErrorType> Factories => new()
    {
        { Error.Validation, ErrorType.Validation },
        { Error.Unauthorized, ErrorType.Unauthorized },
        { Error.Forbidden, ErrorType.Forbidden },
        { Error.NotFound, ErrorType.NotFound },
        { Error.Conflict, ErrorType.Conflict },
        { Error.BusinessRule, ErrorType.BusinessRule },
    };

    [Theory]
    [MemberData(nameof(Factories))]
    public void Factory_ValidArguments_SetsCodeDescriptionAndType(Func<string, string, Error> factory, ErrorType expected)
    {
        var error = factory("TEST.CODE", "Test description");

        Assert.Equal("TEST.CODE", error.Code);
        Assert.Equal("Test description", error.Description);
        Assert.Equal(expected, error.Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Factory_BlankCode_Throws(string code) =>
        Assert.ThrowsAny<ArgumentException>(() => Error.NotFound(code, "x"));

    [Fact]
    public void Equality_SameValues_AreEqual() =>
        Assert.Equal(Error.Conflict("A.B", "d"), Error.Conflict("A.B", "d"));

    [Fact]
    public void ErrorType_HasTheSevenDocumentedValues() =>
        Assert.Equal(
            ["Validation", "Unauthorized", "Forbidden", "NotFound", "Conflict", "BusinessRule", "Unexpected"],
            Enum.GetNames<ErrorType>());

    [Fact]
    public void ValidationError_HasGeneralCodeTypeAndFieldCodes()
    {
        var error = new ValidationError(new Dictionary<string, IReadOnlyList<string>>
        {
            ["name"] = [ValidationErrorCodes.Required, ValidationErrorCodes.MaxLength],
        });

        Assert.IsAssignableFrom<Error>(error);
        Assert.Equal(GeneralErrorCodes.Validation, error.Code);
        Assert.Equal(ErrorType.Validation, error.Type);
        Assert.Equal([ValidationErrorCodes.Required, ValidationErrorCodes.MaxLength], error.Errors["name"]);
    }

    [Fact]
    public void ValidationError_SourceChangedAfterCreation_IsNotAffected()
    {
        var codes = new List<string> { ValidationErrorCodes.Required };
        var source = new Dictionary<string, IReadOnlyList<string>> { ["name"] = codes };

        var error = new ValidationError(source);
        codes.Add(ValidationErrorCodes.Invalid);
        source["other"] = [ValidationErrorCodes.Invalid];

        Assert.Single(error.Errors);
        Assert.Equal([ValidationErrorCodes.Required], error.Errors["name"]);
    }
}
