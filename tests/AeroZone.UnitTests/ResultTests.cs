using AeroZone.Application.Common;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class ResultTests
{
    [Fact]
    public void SuccessRetainsTheValue()
    {
        var result = Result<string>.Ok("AeroZone");

        Assert.True(result.IsSuccess);
        Assert.Equal("AeroZone", result.Data);
        Assert.Null(result.Error);
    }

    [Fact]
    public void FailureRetainsTheStructuredError()
    {
        var error = new Error("VAL_REQUIRED", "Thông tin bắt buộc.", "name");

        var result = Result<string>.Fail(error);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Data);
        Assert.Same(error, result.Error);
        Assert.Equal("VAL_REQUIRED", error.Code);
        Assert.Equal("Thông tin bắt buộc.", error.Message);
        Assert.Equal("name", error.Field);
    }

    [Fact]
    public void FailureRequiresAnError()
    {
        Assert.Throws<ArgumentNullException>(() => Result<string>.Fail(null!));
    }

    [Theory]
    [InlineData("", "Message")]
    [InlineData("VAL_REQUIRED", " ")]
    public void ErrorRequiresCodeAndMessage(string code, string message)
    {
        Assert.Throws<ArgumentException>(() => new Error(code, message));
    }
}
