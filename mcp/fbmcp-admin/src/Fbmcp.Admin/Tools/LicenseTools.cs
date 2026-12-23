// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>The installation's licenses: fbmcp-c's, daph's, and each agent's as it reported them.</summary>
[McpServerToolType]
internal sealed class LicenseTools(OperatorClient api)
{
    [McpServerTool(Name = "list_licenses", Title = "List licenses", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Shows every license: fbmcp-c's and daph's (state, expiry, days left) and each agent's fbmcp-w, fbme, fbmp and fbmdr licenses, and fbma and fbmq, which an agent needs only for workflows that read an API or a database.")]
    public Task<JsonNode?> ListLicenses(CancellationToken ct = default) => Run(() => api.LicensesAsync(ct));

    [McpServerTool(Name = "upload_license", Title = "Upload a license", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Installs a license for fbmcp-c or daph. fbmcp-c checks it before keeping it. Needs the admin role.")]
    public Task<JsonNode?> UploadLicense(
        [Description("fbmcp-c or daph.")] string product,
        [Description("The license text, exactly as delivered.")] string license,
        CancellationToken ct = default) => Run(() =>
    {
        string p = Required(product, "product", "Use fbmcp-c or daph.").ToLowerInvariant();
        if (p is not ("fbmcp-c" or "daph"))
        {
            throw new ArgumentException("'product' is fbmcp-c or daph.");
        }
        return api.PutLicenseAsync(p, Required(license, "license", "Paste the license text."), ct);
    });
}
