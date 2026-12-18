using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Identity;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

public sealed class DynamicPasswordValidator(IServiceProvider serviceProvider) : IPasswordValidator<ApplicationUser>
{
    public async Task<IdentityResult> ValidateAsync(
        UserManager<ApplicationUser> manager,
        ApplicationUser user,
        string? password)
    {
        var provider = serviceProvider.GetService<ISecurityPolicyProvider>();
        var policy = provider is not null
            ? await provider.GetSnapshotAsync()
            : SecurityPolicySnapshot.Default;

        return Evaluate(password ?? string.Empty, policy);
    }

    public static IdentityResult Evaluate(string password, SecurityPolicySnapshot policy)
    {
        var errors = new List<IdentityError>();

        if (password.Length < policy.PasswordMinLength)
        {
            errors.Add(new IdentityError
            {
                Code = "PasswordTooShort",
                Description = $"密码长度至少为 {policy.PasswordMinLength} 位"
            });
        }

        if (policy.PasswordRequireDigit && !password.Any(char.IsDigit))
        {
            errors.Add(new IdentityError
            {
                Code = "PasswordRequiresDigit",
                Description = "密码必须包含至少一位数字"
            });
        }

        if (policy.PasswordRequireLowercase && !password.Any(char.IsLower))
        {
            errors.Add(new IdentityError
            {
                Code = "PasswordRequiresLower",
                Description = "密码必须包含至少一个小写字母"
            });
        }

        if (policy.PasswordRequireUppercase && !password.Any(char.IsUpper))
        {
            errors.Add(new IdentityError
            {
                Code = "PasswordRequiresUpper",
                Description = "密码必须包含至少一个大写字母"
            });
        }

        if (policy.PasswordRequireNonAlphanumeric && password.All(char.IsLetterOrDigit))
        {
            errors.Add(new IdentityError
            {
                Code = "PasswordRequiresNonAlphanumeric",
                Description = "密码必须包含至少一个特殊字符"
            });
        }

        return errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed(errors.ToArray());
    }
}
