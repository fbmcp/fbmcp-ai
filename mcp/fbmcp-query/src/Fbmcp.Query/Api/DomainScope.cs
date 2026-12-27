// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Query.Api;

/// <summary>
/// The domain an MCP call came in on: <c>/mcp/{domain}</c> serves one domain's workflows only, <c>/mcp</c> serves them
/// all (null). fbmcp-c decides which domain a workflow belongs to (its <c>preset</c>); <see cref="OperatorClient"/>
/// keeps every call inside it (docs/domains.md).
/// </summary>
internal sealed class DomainScope
{
    public const string RouteKey = "domain";

    /// <summary>The domain whose workflows are about the customer's own systems.</summary>
    public const string Monitoring = "monitoring";

    /// <summary>The domains, as fbmcp-c names them (fbmcp-c docs/features/datasets.md, "The domain").</summary>
    public static readonly IReadOnlyList<string> Known = [Monitoring, "schools", "hotels", "financial", "real-estate"];

    private static readonly object IdsKey = new();
    private readonly Func<string?> _domain;
    private readonly IHttpContextAccessor? _accessor;
    private HashSet<string>? _ids;

    public DomainScope(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
        _domain = () => accessor.HttpContext?.GetRouteValue(RouteKey) as string;
    }

    /// <summary>A fixed domain, for tests.</summary>
    internal DomainScope(string? domain) => _domain = () => domain;

    public static bool IsKnown(string? domain) => domain is not null && Known.Contains(domain, StringComparer.Ordinal);

    /// <summary>
    /// The domain of this call; null on the all-domains endpoint. The route takes known domains only
    /// (<see cref="DomainRouteConstraint"/>); any other value here is refused rather than read as "every domain".
    /// </summary>
    public string? Domain => _domain() switch
    {
        null => null,
        string d when IsKnown(d) => d,
        string d => throw new OperatorApiException(System.Net.HttpStatusCode.NotFound, $"There is no domain '{d}'."),
    };

    /// <summary>The domain's workflow ids, kept for one HTTP request so a tool reads the list once.</summary>
    public HashSet<string>? Ids
    {
        get => _accessor is null ? _ids : _accessor.HttpContext?.Items[IdsKey] as HashSet<string>;
        set
        {
            if (_accessor?.HttpContext is { } ctx)
            {
                ctx.Items[IdsKey] = value;
            }
            else
            {
                _ids = value;
            }
        }
    }
}

/// <summary>The <c>{domain}</c> route value: one of <see cref="DomainScope.Known"/>, case and all (route regexes ignore case).</summary>
internal sealed class DomainRouteConstraint : IRouteConstraint
{
    public const string Name = "fbmcpdomain";

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection) =>
        values.TryGetValue(routeKey, out object? v) && DomainScope.IsKnown(v as string);
}
