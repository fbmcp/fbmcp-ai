// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fbmcp.Assist.Chat;

/// <summary>One dashboard vertical (a domain): its prompt module and starter questions.</summary>
internal sealed record Vertical(string Preset, string Title, string Module, IReadOnlyList<string> Starters);

/// <summary>
/// The verticals the chat knows. Each domain's module and starters live in fbmcp-ai's domain pack
/// (<c>domains/&lt;id&gt;/domain.json</c> and <c>domains/&lt;id&gt;/assistant/prompt.md</c>) and are compiled into this
/// assembly as resources (see the .csproj), so the domain owns its words and the service reads no files at run time.
/// A module is short on purpose: it names the vertical's words, what people usually want to know, and which tiles fit.
/// The installation adds its own notes in daph (Administration > AI prompts); they come after the module and cannot replace
/// the rules. <c>general</c> is not a domain: it is the chat's own fallback for mixed dashboards.
/// </summary>
internal static class Verticals
{
    private const string Prefix = "domains/";

    private static readonly Vertical General = new("general", "General",
        """
        The user's dashboard mixes data from several workflows. Find the workflow that fits each question with list_workflows, and name it in the answer.
        """,
        ["What needs attention right now?", "Give me an overview of my data", "What changed the most this week?"]);

    /// <summary>
    /// The user's own houses. Not a dashboard: its module (<c>domains/real-estate/assistant/houses.md</c>) is the whole
    /// set of rules, and its tools are the houses' only (<see cref="QueryOptions.HousesMcpUrl"/>). Workflows, tiles and the
    /// installation's notes have no part in it.
    /// </summary>
    public static readonly Vertical Houses = LoadHouses(typeof(Verticals).Assembly);

    public static bool IsHouses(string? preset) => preset == Houses.Preset;

    public static readonly IReadOnlyList<Vertical> All = [.. Load(typeof(Verticals).Assembly), General];

    public static Vertical? Find(string? preset) => All.FirstOrDefault(v => string.Equals(v.Preset, preset, StringComparison.Ordinal));

    public static bool IsKnown(string? preset) => preset is not null && Find(preset) is not null;

    /// <summary>The domain packs compiled into <paramref name="assembly"/>, in their <c>order</c>.</summary>
    internal static IReadOnlyList<Vertical> Load(Assembly assembly)
    {
        var packs = new List<(int Order, Vertical Vertical)>();
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith("/domain.json", StringComparison.Ordinal)))
        {
            string dir = name[..^"domain.json".Length];
            DomainPack pack = JsonSerializer.Deserialize(Read(assembly, name), DomainPackJson.Default.DomainPack)
                ?? throw new InvalidOperationException($"{name} is empty.");
            if (pack.Id is not { Length: > 0 } id || dir != Prefix + id + "/" || pack.Title is not { Length: > 0 } title || pack.Starters is not { Count: > 0 } starters)
            {
                throw new InvalidOperationException($"{name} needs an id equal to its folder, a title and starters.");
            }
            string module = Read(assembly, dir + "assistant/prompt.md").Trim();
            packs.Add((pack.Order, new Vertical(id, title, module, starters)));
        }
        return [.. packs.OrderBy(p => p.Order).ThenBy(p => p.Vertical.Preset, StringComparer.Ordinal).Select(p => p.Vertical)];
    }

    private static Vertical LoadHouses(Assembly assembly)
    {
        const string dir = Prefix + "real-estate/";
        DomainPack pack = JsonSerializer.Deserialize(Read(assembly, dir + "domain.json"), DomainPackJson.Default.DomainPack)!;
        return new Vertical("houses", "Your houses", Read(assembly, dir + "assistant/houses.md").Trim(),
            pack.Houses is { Count: > 0 } starters ? starters : throw new InvalidOperationException($"{dir}domain.json needs starters in 'houses'."));
    }

    private static string Read(Assembly assembly, string name)
    {
        using Stream stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The domain pack has no {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>A domain pack's <c>domain.json</c>; the chat reads only these fields.</summary>
/// <param name="Houses">real-estate only: the starters of the chat about the user's own houses.</param>
internal sealed record DomainPack(string? Id, string? Title, int Order, IReadOnlyList<string>? Starters, IReadOnlyList<string>? Houses = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DomainPack))]
internal sealed partial class DomainPackJson : JsonSerializerContext;
