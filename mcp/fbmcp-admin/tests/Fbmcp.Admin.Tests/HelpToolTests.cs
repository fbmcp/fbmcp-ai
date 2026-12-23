// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json.Nodes;
using Fbmcp.Admin.Tools;
using ModelContextProtocol;
using Xunit.Abstractions;

namespace Fbmcp.Admin.Tests;

public class HelpToolTests(ITestOutputHelper output)
{
    [Fact]
    public void The_overview_names_the_sections_without_the_schema()
    {
        HelpOut help = HelpTools.WorkflowHelp();

        Assert.Contains("rules", help.Sections);
        Assert.DoesNotContain("$schema", help.Sections);
        Assert.Null(help.Schema);
        // Every section is mentioned, so a new one in the schema is not forgotten here.
        Assert.All(help.Sections, s => Assert.Contains(s, help.Guide, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_section_comes_with_all_it_refers_to()
    {
        foreach (string section in HelpTools.WorkflowHelp().Sections)
        {
            JsonNode schema = HelpTools.WorkflowHelp(section).Schema!;

            Assert.NotNull(schema["properties"]![section]);
            foreach (string path in Refs(schema))
            {
                JsonNode? target = schema;
                foreach (string step in path.TrimStart('#', '/').Split('/'))
                {
                    target = target is JsonArray a ? a[int.Parse(step, System.Globalization.CultureInfo.InvariantCulture)] : target?[step];
                }
                Assert.True(target is not null, $"{section}: {path} is not in the answer.");
            }
        }
    }

    [Fact]
    public void An_unknown_section_is_answered_with_the_known_ones() =>
        Assert.Contains("rules", Assert.Throws<McpException>(() => HelpTools.WorkflowHelp("rule")).Message, StringComparison.Ordinal);

    [Fact]
    public void The_schema_is_fbmcp_w_s()
    {
        string? theirs = Sibling("fbmcp-w/docs/schema/workflow.schema.json");
        if (theirs is null)
        {
            output.WriteLine("fbmcp-w not found next to fbmcp-ai (or in FBMCP_SRC): schema not compared.");
            return;
        }
        using var reader = new StreamReader(typeof(HelpTools).Assembly.GetManifestResourceStream("workflow.schema.json")!);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(theirs)), JsonNode.Parse(reader.ReadToEnd())),
            "Copy fbmcp-w/docs/schema/workflow.schema.json to src/Fbmcp.Admin/Schema/, and check the guide in HelpTools.cs.");
    }

    private static IEnumerable<string> Refs(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => p.Key == "$ref" && p.Value is JsonValue ? [p.Value.GetValue<string>()] : Refs(p.Value)),
        JsonArray a => a.SelectMany(Refs),
        _ => [],
    };

    private static string? Sibling(string file)
    {
        string? src = Environment.GetEnvironmentVariable("FBMCP_SRC");
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            string path = Path.Combine(src ?? d.FullName, file);
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }
}
