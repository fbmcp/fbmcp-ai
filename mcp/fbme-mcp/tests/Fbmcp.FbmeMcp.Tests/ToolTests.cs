// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text;
using Fbmcp.FbmeMcp.Tools;
using ModelContextProtocol;

namespace Fbmcp.FbmeMcp.Tests;

public sealed class ToolTests : IDisposable
{
    private const string LogsOnly = """{ "kind": "zip", "folder": "logs", "match": { "extensions": [".log"], "recursive": true } }""";

    private static readonly Dictionary<string, object> Entries = new()
    {
        ["logs/app.log"] = "2024-05-01T12:00:00Z [INFO] started\n2024-05-01T12:00:01Z [ERROR] timeout\n",
        ["logs/sub/db.log"] = "2024-05-01T12:00:02Z [WARN] slow\n",
        ["logs/notes.txt"] = "not a log\n",
        ["readme.txt"] = "hello\n",
    };

    private readonly TestServer _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void List_files_without_extract_lists_everything()
    {
        _s.Zip("a.zip", Entries);
        ListOut r = _s.Tools.ListFiles(["a.zip"]);

        Assert.Equal(4, r.Files);
        Assert.Equal(["logs/app.log", "logs/notes.txt", "logs/sub/db.log", "readme.txt"], r.FileList.Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.All(r.FileList, f => Assert.Equal("a.zip", f.Archive));
        Assert.Equal("Ok", Assert.Single(r.PerArchive).Status);
    }

    [Fact]
    public void List_files_with_extract_lists_what_the_workflow_would_match()
    {
        _s.Zip("a.zip", Entries);
        ListOut r = _s.Tools.ListFiles(["a.zip"], Json.Of(LogsOnly));

        Assert.Equal(["logs/app.log", "logs/sub/db.log"], r.FileList.Select(f => f.Path).Order(StringComparer.Ordinal));
        ExtensionCountOut ext = Assert.Single(r.ByExtension);
        Assert.Equal(2, ext.Files);
    }

    [Fact]
    public void A_folder_of_archives_takes_only_archives_of_the_kind()
    {
        _s.Zip("logs/a.zip", Entries);
        _s.Zip("logs/deep/b.zip", Entries);
        File.WriteAllText(Path.Combine(_s.Root, "logs", "other.txt"), "x");

        ListOut r = _s.Tools.ListFiles(["logs"], Json.Of(LogsOnly));
        Assert.Equal(2, r.Archives);
        Assert.Equal(4, r.Files);
    }

    [Fact]
    public void A_cab_is_read_by_its_extension_and_a_wrong_kind_is_reported()
    {
        _s.Copy("mszip.cab", "x.cab");
        ListOut cab = _s.Tools.ListFiles(["x.cab"]);
        Assert.True(cab.Files > 0);

        ListOut wrong = _s.Tools.ListFiles(["x.cab"], Json.Of("""{ "kind": "zip", "match": { "recursive": true } }"""));
        Assert.Equal(0, wrong.Files);
        Assert.Contains(wrong.Warnings, w => w.Contains("another kind", StringComparison.Ordinal));
        Assert.Equal("SkippedKindMismatch", Assert.Single(wrong.PerArchive).Status);
    }

    [Fact]
    public void Nested_archives_are_listed_with_their_inner_archive()
    {
        byte[] cab = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestArchives", "mszip.cab"));
        _s.Zip("outer.zip", new Dictionary<string, object> { ["inner/data.cab"] = cab });

        ListOut r = _s.Tools.ListFiles(["outer.zip"], Json.Of("""{ "kind": "zipWithCab", "match": { "recursive": true } }"""));
        Assert.True(r.Files > 0);
        Assert.All(r.FileList, f => Assert.Equal("inner/data.cab", f.InnerArchive));
    }

    [Fact]
    public void Read_file_returns_text_and_cuts_at_maxBytes()
    {
        _s.Zip("a.zip", Entries);
        ReadOut whole = _s.Tools.ReadFile("a.zip", "logs/app.log");
        Assert.Equal((string)Entries["logs/app.log"], whole.Text);
        Assert.False(whole.Cut);
        Assert.Equal("utf-8", whole.Encoding);

        ReadOut part = _s.Tools.ReadFile("a.zip", "logs/app.log", maxBytes: 10);
        Assert.True(part.Cut);
        Assert.Equal("2024-05-01", part.Text);
    }

    [Fact]
    public void Read_file_reads_utf16_and_reports_binary()
    {
        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("line one\nline two\n")];
        _s.Zip("a.zip", new Dictionary<string, object> { ["w.log"] = utf16, ["b.bin"] = new byte[] { 1, 0, 2, 0, 3 } });

        ReadOut text = _s.Tools.ReadFile("a.zip", "w.log");
        Assert.Equal("utf-16le", text.Encoding);
        Assert.Equal("line one\nline two\n", text.Text);

        ReadOut bin = _s.Tools.ReadFile("a.zip", "b.bin");
        Assert.True(bin.Binary);
        Assert.Null(bin.Text);
        Assert.Equal("0100020003", bin.HexPreview);
    }

    [Fact]
    public void Read_file_finds_names_with_glob_characters_and_reports_missing_ones()
    {
        _s.Zip("a.zip", new Dictionary<string, object> { ["logs/app[1].log"] = "one\n", ["logs/app1.log"] = "two\n" });
        Assert.Equal("one\n", _s.Tools.ReadFile("a.zip", "logs/app[1].log").Text);

        McpException e = Assert.Throws<McpException>(() => _s.Tools.ReadFile("a.zip", "logs/nope.log"));
        Assert.Contains("not found", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Archives_outside_the_roots_are_refused()
    {
        McpException e = Assert.Throws<McpException>(() => _s.Tools.ListFiles(["/etc"]));
        Assert.Contains("outside the folders", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Extract_files_is_off_without_an_output_folder()
    {
        _s.Zip("a.zip", Entries);
        McpException e = Assert.Throws<McpException>(() => _s.Tools.ExtractFiles(["a.zip"]));
        Assert.Contains("--output", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Extract_files_writes_into_the_output_folder_and_never_replaces_by_default()
    {
        using var s = new TestServer(output: true);
        s.Zip("a.zip", Entries);

        ExtractOut first = s.Tools.ExtractFiles(["a.zip"], folder: "run1", extract: Json.Of(LogsOnly));
        Assert.Equal(2, first.Written);
        Assert.Equal(0, first.Failed);
        string[] onDisk = Directory.GetFiles(Path.Combine(s.Guard.Output!, "run1"), "*", SearchOption.AllDirectories);
        Assert.Equal(2, onDisk.Length);
        Assert.All(first.Files, f => Assert.StartsWith("run1/", f.WrittenTo, StringComparison.Ordinal));

        ExtractOut again = s.Tools.ExtractFiles(["a.zip"], folder: "run1", extract: Json.Of(LogsOnly));
        Assert.Equal(0, again.Written);
        Assert.Equal(2, again.Failed);
        // overwrite: error stops at the first existing file; the files after it are cancelled.
        Assert.Contains(again.Files, f => f.Status == "AlreadyExists");
        Assert.All(again.Files, f => Assert.True(f.Status is "AlreadyExists" or "Cancelled", f.Status));
    }

    [Fact]
    public void Extract_files_refuses_too_much_data_and_folders_outside_the_output()
    {
        using var s = new TestServer(output: true);
        s.Zip("a.zip", Entries);

        McpException big = Assert.Throws<McpException>(() => s.Tools.ExtractFiles(["a.zip"], maxTotalBytes: 10));
        Assert.Contains("maxTotalBytes", big.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(s.Guard.Output!, "*", SearchOption.AllDirectories));

        Assert.Throws<McpException>(() => s.Tools.ExtractFiles(["a.zip"], folder: "../escape"));
        Assert.Throws<McpException>(() => s.Tools.ExtractFiles(["a.zip"], folder: "/tmp"));
    }

    [Fact]
    public void A_link_in_the_output_folder_that_leads_outside_is_refused()
    {
        using var s = new TestServer(output: true);
        s.Zip("a.zip", Entries);
        Directory.CreateSymbolicLink(Path.Combine(s.Guard.Output!, "elsewhere"), Path.GetTempPath());

        McpException e = Assert.Throws<McpException>(() => s.Tools.ExtractFiles(["a.zip"], folder: "elsewhere"));
        Assert.Contains("outside the output folder", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_keys_in_extract_are_refused()
    {
        _s.Zip("a.zip", Entries);
        McpException e = Assert.Throws<McpException>(() => _s.Tools.ListFiles(["a.zip"], Json.Of("""{ "kind": "zip", "mach": {} }""")));
        Assert.Contains("mach", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Server_info_reports_the_license_and_folders()
    {
        ServerInfoOut info = _s.Tools.ServerInfo();
        Assert.True(info.License.Usable);
        Assert.Equal(_s.Guard.Roots, info.Roots);
        Assert.False(info.WritingAllowed);
    }

    [Fact]
    public void Escape_glob_brackets_special_characters() =>
        Assert.Equal("a[*]b[?]c[[]d[]]", ArchiveTools.EscapeGlob("a*b?c[d]"));
}
