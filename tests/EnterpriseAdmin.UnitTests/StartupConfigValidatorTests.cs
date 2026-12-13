using EnterpriseAdmin.Api.Common.Configuration;

namespace EnterpriseAdmin.UnitTests;

public sealed class StartupConfigValidatorTests
{
    [Fact]
    public void Validate_Throws_WhenConnectionStringMissing()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupConfigValidator.Validate(null, isProduction: false, dataProtectionKeysDir: null));
        Assert.Contains("DefaultConnection", ex.Message);
    }

    [Fact]
    public void Validate_InProduction_RejectsSamplePlaceholderPassword()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupConfigValidator.Validate(
                "Host=db;Database=app;Username=app;Password=dev_password_change_me",
                isProduction: true,
                dataProtectionKeysDir: "/var/keys"));
        Assert.Contains("placeholder", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_InProduction_RequiresDataProtectionKeysDir()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupConfigValidator.Validate(
                "Host=db;Database=app;Username=app;Password=StrongProdSecret#2026",
                isProduction: true,
                dataProtectionKeysDir: null));
        Assert.Contains("DATA_PROTECTION_KEYS_DIR", ex.Message);
    }

    [Fact]
    public void Validate_InProduction_SucceedsWithRealConfig()
    {
        StartupConfigValidator.Validate(
            "Host=db;Database=app;Username=app;Password=StrongProdSecret#2026",
            isProduction: true,
            dataProtectionKeysDir: "/var/keys");
    }

    [Fact]
    public void Validate_InProduction_RejectsEnvExampleChangeMePlaceholder()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            StartupConfigValidator.Validate(
                "Host=db;Database=app;Username=ea_dev_user;Password=CHANGE_ME_LOCAL_DEV_ONLY",
                isProduction: true,
                dataProtectionKeysDir: "/var/keys"));
        Assert.Contains("placeholder", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnsureSeedAllowed_BlocksNonDevelopmentAndAllowsDevelopment()
    {
        StartupConfigValidator.EnsureSeedAllowed(isDevelopment: true);
        Assert.Throws<InvalidOperationException>(() =>
            StartupConfigValidator.EnsureSeedAllowed(isDevelopment: false));
    }
}
