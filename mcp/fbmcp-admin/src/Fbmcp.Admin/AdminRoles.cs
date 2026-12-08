// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Security.Claims;
using System.Text.Json;

namespace Fbmcp.Admin;

/// <summary>Who may use fbmcp-admin at all: users with fbmcp-c's operator or admin role.</summary>
public static class AdminRoles
{
    public const string Policy = "fbmcp-admin-user";

    private static readonly string[] Roles = ["operator", "admin"];

    /// <summary>True when the token's <c>resource_access.fbmcp-c.roles</c> holds operator or admin.</summary>
    public static bool Allowed(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        foreach (Claim claim in user.FindAll("resource_access"))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(claim.Value);
                if (doc.RootElement.TryGetProperty("fbmcp-c", out JsonElement c)
                    && c.TryGetProperty("roles", out JsonElement roles) && roles.ValueKind == JsonValueKind.Array
                    && roles.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.String && Roles.Contains(r.GetString())))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // Not the shape Keycloak sends: not allowed.
            }
        }
        return false;
    }
}
