using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;

namespace EnterpriseAdmin.UnitTests;

public sealed class MoneyValidatorTests
{
    [Theory]
    [InlineData("0.01", 0.01)]
    [InlineData("1280.50", 1280.50)]
    [InlineData("100", 100.00)]
    public void ParseAndValidateAmount_ValidDecimalString_Succeeds(string input, decimal expected)
    {
        var result = MoneyValidator.ParseAndValidateAmount(input);
        Assert.Equal(expected, result);
        Assert.Equal(expected.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), MoneyValidator.FormatAmount(result));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-10.00")]
    [InlineData("12.345")]
    [InlineData("100000000.01")]
    [InlineData("abc")]
    public void ParseAndValidateAmount_InvalidInput_Throws400(string input)
    {
        var ex = Assert.Throws<ApiException>(() => MoneyValidator.ParseAndValidateAmount(input));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("VALIDATION_ERROR", ex.Code);
    }

    [Theory]
    [InlineData("CNY")]
    [InlineData("USD")]
    [InlineData("EUR")]
    public void ValidateCurrency_Whitelisted_Succeeds(string currency)
    {
        Assert.Equal(currency, MoneyValidator.ValidateCurrency(currency));
    }

    [Theory]
    [InlineData("")]
    [InlineData("JPY")]
    [InlineData("cny")]
    public void ValidateCurrency_NotWhitelisted_Throws400(string currency)
    {
        var ex = Assert.Throws<ApiException>(() => MoneyValidator.ValidateCurrency(currency));
        Assert.Equal(400, ex.StatusCode);
    }
}
