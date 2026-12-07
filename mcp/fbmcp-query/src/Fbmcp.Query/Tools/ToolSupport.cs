// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using System.Text.Json;
using Fbmcp.Query.Api;
using Fbmcp.Query.Auth;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Fbmcp.Query.Tools;

/// <summary>The resolved range every answer repeats, so the model and the user see what was asked.</summary>
internal sealed record RangeOut(string From, string To, string Label)
{
    public static RangeOut Of(TimeRange r) => new(TimeRange.Iso(r.From), TimeRange.Iso(r.To), r.Label);
}

internal static class ToolSupport
{
    /// <summary>
    /// Runs a tool body and turns the errors a caller can fix (bad arguments, fbmcp-c's answers, sign-in problems)
    /// into <see cref="McpException"/>, whose message the model sees. Anything else stays a generic error.
    /// </summary>
    public static async Task<T> Run<T>(Func<Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return await body().ConfigureAwait(false);
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (OperatorApiException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (TokenExchangeException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (HttpRequestException e)
        {
            throw new McpException("fbmcp-c or Keycloak could not be reached.", e);
        }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException)
        {
            throw new McpException("fbmcp-c took too long to answer. Try a shorter range or fewer filters.", e);
        }
    }

    public static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>
    /// One workflow id or several separated by commas, as fbmcp-c takes them ("any of them"): trimmed, without blanks
    /// or repeats. Null when none is given.
    /// </summary>
    public static string? Workflows(string? s)
    {
        string[] ids = [.. (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];
        return ids.Length == 0 ? null : string.Join(',', ids);
    }

    public const string WorkflowsHelp = "Workflow id from list_workflows, or several separated by commas (any of them).";

    public static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= max)
        {
            return s ?? "";
        }
        return string.Concat(s.AsSpan(0, max), $"… [{s.Length - max} more characters]");
    }

    public static int Clamp(int value, int min, int max, string name) =>
        value < min || value > max ? throw new ArgumentException($"'{name}' must be from {min} to {max}.") : value;

    /// <summary>Checks an <c>attrs</c> argument: a JSON object of attribute names to exact values.</summary>
    public static string? Attrs(string? attrs)
    {
        string? a = Blank(attrs);
        if (a is null)
        {
            return null;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(a);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("'attrs' must be a JSON object, for example {\"level\":\"12\"}.");
            }
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String)
                {
                    throw new ArgumentException($"'attrs' values must be strings; '{p.Name}' is not.");
                }
            }
        }
        catch (JsonException)
        {
            throw new ArgumentException("'attrs' is not valid JSON. Example: {\"level\":\"12\"}.");
        }
        return a;
    }
}

/// <summary>Links to the same view in the daph portal, so a person can check an answer.</summary>
internal sealed class PortalLinks(IOptions<McpOptions> options)
{
    private readonly Uri? _portal = options.Value.PortalUrl;

    /// <summary>daph's Explore page (once /graphs). <paramref name="workflow"/> may list several ids separated by commas.</summary>
    public string? Graphs(string? workflow, TimeRange range, string? terminal = null, string? text = null, bool rows = false)
    {
        if (_portal is null)
        {
            return null;
        }
        return OperatorClient.Url(Base() + "/explore",
            ("wf", workflow), ("from", TimeRange.Iso(range.From)), ("to", TimeRange.Iso(range.To)),
            ("t", terminal), ("q", text), ("tab", rows ? "rows" : null));
    }

    /// <summary>Explore's flows view with the rule open.</summary>
    public string? Rule(string workflow, string? rule, TimeRange range, string? terminal = null, string? outcome = null)
    {
        if (_portal is null)
        {
            return null;
        }
        return OperatorClient.Url(Base() + "/explore",
            ("wf", workflow), ("from", TimeRange.Iso(range.From)), ("to", TimeRange.Iso(range.To)),
            ("t", terminal), ("view", "flows"), ("rule", rule is null ? null : workflow + ":" + rule), ("outcome", outcome));
    }

    /// <summary>daph's Overview page, where the portal shows the same signals.</summary>
    public string? Overview() => _portal is null ? null : Base() + "/overview";

    /// <summary>A work item under Settings > Runs.</summary>
    public string? Run(string? workId)
    {
        if (_portal is null || string.IsNullOrEmpty(workId))
        {
            return null;
        }
        return new StringBuilder(Base()).Append("/settings/runs/").Append(Uri.EscapeDataString(workId)).ToString();
    }

    private string Base() => _portal!.AbsoluteUri.TrimEnd('/');
}
