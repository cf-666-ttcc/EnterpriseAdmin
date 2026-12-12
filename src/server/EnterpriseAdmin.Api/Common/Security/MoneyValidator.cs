using System.Globalization;
using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Common.Security;

/// <summary>
/// Validates decimal money strings and currency whitelist without floating-point arithmetic.
/// </summary>
public static class MoneyValidator
{
    public const decimal MaxAmount = 100_000_000.00m;

    public static readonly IReadOnlySet<string> AllowedCurrencies = new HashSet<string>(StringComparer.Ordinal)
    {
        "CNY",
        "USD",
        "EUR"
    };

    public static decimal ParseAndValidateAmount(string? amountText, string fieldName = "amount")
    {
        if (string.IsNullOrWhiteSpace(amountText))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = ["金额不能为空"]
            });
        }

        var trimmed = amountText.Trim();
        if (!decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = ["金额格式无效，请使用十进制数字字符串"]
            });
        }

        if (parsed <= 0m)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = ["金额必须大于 0"]
            });
        }

        if (parsed > MaxAmount)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = [$"金额不能超过 {MaxAmount:F2}"]
            });
        }

        if (decimal.Round(parsed, 2) != parsed)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = ["金额最多保留两位小数"]
            });
        }

        return parsed;
    }

    public static string ValidateCurrency(string? currency, string fieldName = "currency")
    {
        if (string.IsNullOrWhiteSpace(currency) || !AllowedCurrencies.Contains(currency.Trim()))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                [fieldName] = [$"币种仅支持：{string.Join(", ", AllowedCurrencies)}"]
            });
        }

        return currency.Trim();
    }

    public static string FormatAmount(decimal amount) =>
        amount.ToString("F2", CultureInfo.InvariantCulture);
}
