using Microsoft.AspNetCore.Authentication;

namespace EnterpriseAdmin.Api.Common.Extensions;

internal static partial class EnterpriseSignOn
{
    // A deployment with an identity provider can implement this partial method and register
    // an external scheme. Keep the local Identity application cookie as the default scheme.
    internal static void AddEnterpriseSignOn(this AuthenticationBuilder builder, IConfiguration configuration) =>
        ConfigureExternalProvider(builder, configuration);

    static partial void ConfigureExternalProvider(AuthenticationBuilder builder, IConfiguration configuration);
}
