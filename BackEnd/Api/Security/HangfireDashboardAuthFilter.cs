using Hangfire.Dashboard;

namespace Api.Security;

/// <summary>
/// Allow local Development access and require an administrator for remote access.
/// </summary>
public sealed class HangfireDashboardAuthFilter(IHostEnvironment environment, IConfiguration configuration)
    : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        if (environment.IsDevelopment() && new LocalRequestsOnlyAuthorizationFilter().Authorize(context))
            return true;

        var user = context.GetHttpContext().User;
        return configuration.GetValue<bool>("Hangfire:DashboardEnabled") &&
            user.Identity?.IsAuthenticated == true &&
            (user.IsInRole("SuperAdmin") || user.IsInRole("Admin"));
    }
}
