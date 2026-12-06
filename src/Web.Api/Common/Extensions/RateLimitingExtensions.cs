using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Web.Api.Authentication;
using Web.Api.Common;

namespace Web.Api.Common.Extensions;

internal static class RateLimitingExtensions
{
    internal static IServiceCollection AddRateLimitingInternal(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        FixedWindowRateLimiterOptions global = ReadWindow(configuration, "Global", 100);
        FixedWindowRateLimiterOptions authentication = ReadWindow(configuration, "Authentication", 10);
        FixedWindowRateLimiterOptions submissions = ReadWindow(configuration, "Submissions", 10);
        FixedWindowRateLimiterOptions anonymousRuns = ReadWindow(configuration, "AnonymousRuns", 5);
        FixedWindowRateLimiterOptions signedInRuns = ReadWindow(configuration, "Runs", 20);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // A global fixed-window limiter, partitioned by authenticated user or client IP.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(GetPartitionKey(httpContext), _ => global));

            // A stricter policy for authentication endpoints to slow down brute-force attempts.
            options.AddPolicy(RateLimitingPolicies.Authentication, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(GetPartitionKey(httpContext), _ => authentication));

            // Grading is the expensive path: Submits per user (EP-06).
            options.AddPolicy(RateLimitingPolicies.Submissions, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter($"submissions:{GetPartitionKey(httpContext)}", _ => submissions));

            // Runs: anonymous callers per IP, signed-in callers per user (EP-06).
            options.AddPolicy(RateLimitingPolicies.AnonymousRuns, httpContext =>
                httpContext.User.GetExternalId() is { } externalId
                    ? RateLimitPartition.GetFixedWindowLimiter($"runs:user:{externalId}", _ => signedInRuns)
                    : RateLimitPartition.GetFixedWindowLimiter($"runs:ip:{GetClientIp(httpContext)}", _ => anonymousRuns));
        });

        // Behind Traefik every request comes from the proxy's address; without X-Forwarded-For all anonymous callers
        // would share one per-IP bucket. Only proxies on loopback or private (container) networks are trusted, and
        // only the last hop is taken (the address Traefik saw), so a client can't pick its own partition.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
        });

        return services;
    }

    private static FixedWindowRateLimiterOptions ReadWindow(IConfiguration configuration, string name, int defaultPermitLimit) => new()
    {
        PermitLimit = configuration.GetValue<int?>($"RateLimiting:{name}:PermitLimit") ?? defaultPermitLimit,
        Window = TimeSpan.FromSeconds(configuration.GetValue<int?>($"RateLimiting:{name}:WindowInSeconds") ?? 60)
    };

    private static string GetPartitionKey(HttpContext httpContext) =>
        httpContext.User.GetExternalId() is { } externalId ? $"user:{externalId}" : $"ip:{GetClientIp(httpContext)}";

    private static string GetClientIp(HttpContext httpContext) =>
        httpContext.Connection.RemoteIpAddress?.ToString() ?? IPAddress.None.ToString();
}
