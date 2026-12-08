// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Fbmcp.Assist;

/// <summary>
/// Each chat turn costs model time (and money for a cloud model), so every signed-in user may send at most
/// <c>RateLimit:ChatPerMinute</c> turns a minute (default 20). Over that: 429 with Retry-After.
/// </summary>
public static class ChatRateLimit
{
    public const string Policy = "chat";

    public static void Add(IServiceCollection services, IConfiguration config)
    {
        int perMinute = Math.Max(1, config.GetValue("RateLimit:ChatPerMinute", 20));
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, _) =>
            {
                ctx.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            o.AddPolicy(Policy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.User.FindFirstValue("sub") ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }
}
