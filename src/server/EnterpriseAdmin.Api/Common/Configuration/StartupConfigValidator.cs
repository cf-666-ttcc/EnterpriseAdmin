namespace EnterpriseAdmin.Api.Common.Configuration;

/// <summary>
/// Fail-Fast startup configuration validator.
/// Ensures required database and Data Protection settings are explicitly configured in Production
/// and rejects sample placeholder passwords.
/// </summary>
public static class StartupConfigValidator
{
    private static readonly string[] ForbiddenProdPlaceholders =
    [
        "dev_only_change_me",
        "dev_password_change_me",
        "change_me",
        "changeme",
        "DevSeed!2026",
        "REPLACE_VIA_SECRET_MANAGER"
    ];

    public static void EnsureSeedAllowed(bool isDevelopment)
    {
        if (!isDevelopment)
        {
            throw new InvalidOperationException(
                "Startup Fail-Fast: The '--seed' command is strictly restricted to Development environments.");
        }
    }

    public static void Validate(
        string? connectionString,
        bool isProduction,
        string? dataProtectionKeysDir)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Startup Fail-Fast: ConnectionStrings:DefaultConnection is required.");
        }

        if (!isProduction)
        {
            return;
        }

        foreach (var placeholder in ForbiddenProdPlaceholders)
        {
            if (connectionString.Contains(placeholder, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Startup Fail-Fast: Production connection string must not contain sample placeholder '{placeholder}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(dataProtectionKeysDir))
        {
            throw new InvalidOperationException(
                "Startup Fail-Fast: DATA_PROTECTION_KEYS_DIR (or DataProtection:KeysDirectory) is required in Production for session/antiforgery key persistence.");
        }
    }
}
