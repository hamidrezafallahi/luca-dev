using Api.Security;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Validation.AspNetCore;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Api.AgentInterface;

[McpServerToolType]
public sealed class CustomerMcpTools
{
    public sealed record CustomerHealth(bool Ok, string Profile, string[] Scopes, string? Error);
    [McpServerTool(Name = "customer_health", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CustomerHealth))]
    [Description("Check the current delegated customer grant. No personal data, commerce writes or payment capabilities.")]
    public static async Task<CustomerHealth> Health(IHttpContextAccessor accessor, CancellationToken cancellationToken = default)
    {
        var http = accessor.HttpContext;
        CustomerOAuth.Delegation? grant = null;
        if (http != null && http.Request.Path.Value == CustomerOAuth.McpPath)
        {
            var auth = await http.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (auth.Succeeded && auth.Principal != null) grant = await CustomerOAuth.Resolve(http, auth.Principal);
        }
        return grant == null ? new(false, "customer-mcp-v1", [], "denied") :
            new(true, "customer-mcp-v1", grant.Scopes, null);
    }
}
