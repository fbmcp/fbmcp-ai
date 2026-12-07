// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fbmcp.Assist.Auth;
using Fbmcp.Assist.Chat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Fbmcp.Assist.Tools;

/// <summary>The result of fbmcp-c's tile check: the spec with its defaults, or the wrong fields.</summary>
internal sealed record TileCheck(JsonObject? Spec, string? Errors);

/// <summary>Checks tile specs at fbmcp-c (<c>POST /api/v1/tiles/check</c>), as the user. fbmcp-c owns the tile rules.</summary>
internal sealed class TileChecker(HttpClient http, ITokenSource tokens, IOptions<KeycloakOptions> keycloak)
{
    public const string HttpClientName = "fbmcp-c";

    public async Task<TileCheck> CheckAsync(JsonObject spec, string subjectToken, CancellationToken ct)
    {
        string token = await tokens.ForAudienceAsync(subjectToken, keycloak.Value.FbmcpCAudience, ct).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tiles/check") { Content = JsonContent.Create(spec) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await http.SendAsync(request, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return new TileCheck(JsonNode.Parse(body) as JsonObject, null);
        }
        if (response.StatusCode == HttpStatusCode.BadRequest && JsonNode.Parse(body)?["errors"] is JsonObject errors)
        {
            IEnumerable<string> lines = errors.Select(e => $"{(e.Key.Length == 0 ? "spec" : e.Key)}: {string.Join("; ", e.Value!.AsArray().Select(v => v!.GetValue<string>()))}");
            return new TileCheck(null, string.Join("\n", lines));
        }
        throw new HttpRequestException($"fbmcp-c answered the tile check with {(int)response.StatusCode}.", null, response.StatusCode);
    }
}

/// <summary>
/// The model's <c>propose_tile</c> tool. It checks the spec at fbmcp-c; a good spec goes to daph as a <c>tile</c>
/// event, which the user can add to a dashboard. A wrong spec goes back to the model with the wrong fields, to fix.
/// The model never sends numbers: daph reads the tile's data itself.
/// </summary>
internal sealed class ProposeTileFunction(TileChecker checker, AssistTurn turn) : AIFunction
{
    public const string ToolName = "propose_tile";

    public override string Name => ToolName;

    public override string Description =>
        "Shows the user a tile (a number or a chart) under your answer; the user can keep it on their dashboard, where " +
        "it refreshes with new data. Give the kind, a short title (what is counted, without dates), the time range, and " +
        "the same workflow and filters you read the numbers with. The portal reads the tile's data itself: never put " +
        "numbers in the title or note. One call shows one tile: for a question with several parts (\"X per terminal " +
        "and a line graph of Y\"), call it once per part, in the same turn. Returns 'Shown' or the fields to fix.";

    public override JsonElement JsonSchema => TileSchema.Parameters;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var spec = new JsonObject();
        int width = 0; // columns of the 12-column grid; 0 = the default for the kind
        foreach (KeyValuePair<string, object?> a in arguments)
        {
            if (a.Key == "width")
            {
                string? word = a.Value is JsonElement { ValueKind: JsonValueKind.String } e ? e.GetString() : a.Value as string;
                width = TileSchema.Widths.TryGetValue(word ?? "", out int w) ? w : 0;
                continue;
            }
            JsonNode? value = a.Value switch
            {
                null => null,
                JsonElement e => JsonNode.Parse(e.GetRawText()),
                _ => JsonSerializer.SerializeToNode(a.Value),
            };
            // Models often send null for fields they do not use: leave them out, as fbmcp-c refuses fields a kind does not take.
            if (value is not null)
            {
                spec[a.Key] = value;
            }
        }

        OneWorkflowInSet(spec);
        TileCheck check = await checker.CheckAsync(spec, turn.SubjectToken, cancellationToken).ConfigureAwait(false);
        if (check.Spec is null)
        {
            return $"Not shown. Fix these fields and call {ToolName} again:\n{check.Errors}";
        }
        string kind = check.Spec["kind"]?.GetValue<string>() ?? "";
        int finalWidth = width > 0 ? width : kind == "total" ? 4 : 6;
        await turn.TileAsync("t" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(5)), finalWidth, check.Spec, cancellationToken)
            .ConfigureAwait(false);
        return $"Shown: \"{check.Spec["title"]}\". The user sees the chart with its data. Now write the answer: the finding first. " +
            "Use only numbers you read with a data tool.";
    }

    /// <summary>
    /// A set of one workflow is the <c>workflow</c> field: fbmcp-c wants 2 or more in <c>workflows</c>, and models
    /// often send a list of one. Saves a round trip to fix it.
    /// </summary>
    internal static void OneWorkflowInSet(JsonObject spec)
    {
        if (spec["workflows"] is JsonArray { Count: 1 } one && spec["workflow"] is null && one[0] is JsonValue v && v.TryGetValue(out string? id))
        {
            spec.Remove("workflows");
            spec["workflow"] = id;
        }
        else if (spec["workflows"] is JsonArray { Count: 0 })
        {
            spec.Remove("workflows");
        }
    }
}
