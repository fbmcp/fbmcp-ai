// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

// The "extract" object the tools take, and how it becomes an fbme request. It has the same keys as the "extract"
// section of an fbmcp workflow config, so a section written here works there too, but this server does not depend
// on fbmcp-w: the model and its mapping live here.
using System.Text.Json;
using System.Text.Json.Serialization;
using Fbme;

namespace Fbmcp.FbmeMcp;

[JsonConverter(typeof(JsonStringEnumConverter<ArchiveKind>))]
internal enum ArchiveKind
{
    [JsonStringEnumMemberName("zip")] Zip,
    [JsonStringEnumMemberName("cab")] Cab,
    [JsonStringEnumMemberName("zipWithCab")] ZipWithCab,
    [JsonStringEnumMemberName("cabWithZip")] CabWithZip,
    [JsonStringEnumMemberName("cabWithCab")] CabWithCab,
}

/// <summary>Accepted so a workflow section can be pasted in; each tool picks its own output mode.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExtractStrategy>))]
internal enum ExtractStrategy
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("locations")] Locations,
    [JsonStringEnumMemberName("callback")] Callback,
    [JsonStringEnumMemberName("folder")] Folder,
}

[JsonConverter(typeof(JsonStringEnumConverter<FolderLayout>))]
internal enum FolderLayout
{
    [JsonStringEnumMemberName("perArchive")] PerArchive,
    [JsonStringEnumMemberName("relativeToFolder")] RelativeToFolder,
    [JsonStringEnumMemberName("flat")] Flat,
}

[JsonConverter(typeof(JsonStringEnumConverter<OverwriteMode>))]
internal enum OverwriteMode
{
    [JsonStringEnumMemberName("replace")] Replace,
    [JsonStringEnumMemberName("skip")] Skip,
    [JsonStringEnumMemberName("error")] Error,
    [JsonStringEnumMemberName("rename")] Rename,
}

[JsonConverter(typeof(JsonStringEnumConverter<InnerDetect>))]
internal enum InnerDetect
{
    [JsonStringEnumMemberName("extension")] Extension,
    [JsonStringEnumMemberName("magic")] Magic,
}

[JsonConverter(typeof(JsonStringEnumConverter<InnerZipMode>))]
internal enum InnerZipMode
{
    [JsonStringEnumMemberName("stream")] Stream,
    [JsonStringEnumMemberName("materialize")] Materialize,
}

[JsonConverter(typeof(JsonStringEnumConverter<IoMode>))]
internal enum IoMode
{
    [JsonStringEnumMemberName("auto")] Auto,
    [JsonStringEnumMemberName("read")] Read,
    [JsonStringEnumMemberName("map")] Map,
}

internal sealed record ExtractConfig
{
    public ExtractContextConfig Context { get; set; } = new();
    public ArchiveKind Kind { get; set; } = ArchiveKind.Zip;
    public string? Format { get; set; }
    public string? InnerFormat { get; set; }
    public string? Folder { get; set; }
    public MatchConfig Match { get; set; } = new();
    public NestedConfig Nested { get; set; } = new();
    public ExtractStrategy Strategy { get; set; } = ExtractStrategy.Auto;
    public CallbackConfig Callback { get; set; } = new();
    public FolderOutputConfig FolderOutput { get; set; } = new();
    public IoMode IoMode { get; set; } = IoMode.Auto;
    public HintsConfig Hints { get; set; } = new();
}

/// <summary>Accepted so a workflow section can be pasted in; the server uses one shared fbme context.</summary>
internal sealed record ExtractContextConfig
{
    public int Threads { get; set; }
    public int MaxOpenArchives { get; set; }
    public int MaxActiveArchives { get; set; }
    public int MaxInnerArchives { get; set; }
    public ulong MemoryBudgetMb { get; set; }
    public int MemoryBudgetPercent { get; set; }
    public ulong MaxMemoryBudgetMb { get; set; }
    public int MaxCpuPercent { get; set; }
}

internal sealed record MatchConfig
{
    public IReadOnlyList<string> Extensions { get; set; } = [];
    public IReadOnlyList<string> Globs { get; set; } = [];
    public IReadOnlyList<string> PathGlobs { get; set; } = [];
    public bool Recursive { get; set; }
    public bool CaseSensitive { get; set; }
}

internal sealed record NestedConfig
{
    public InnerDetect InnerDetect { get; set; } = InnerDetect.Extension;
    public string? InnerFolder { get; set; }
    public InnerZipMode InnerZipMode { get; set; } = InnerZipMode.Stream;
}

internal sealed record CallbackConfig
{
    public bool Serial { get; set; }
    public bool Chunked { get; set; } = true;
    public ulong ChunkSizeKb { get; set; }
    public bool SkipCrcCheck { get; set; }
}

internal sealed record FolderOutputConfig
{
    public FolderLayout Layout { get; set; } = FolderLayout.PerArchive;
    public OverwriteMode Overwrite { get; set; } = OverwriteMode.Replace;
    public bool SkipTimestamps { get; set; }
    public bool SkipAttributes { get; set; }
    public bool Durable { get; set; }
}

internal sealed record HintsConfig
{
    public ulong ArchiveCount { get; set; }
    public ulong TotalBytes { get; set; }
    public ulong ExpectedEntries { get; set; }
}

/// <summary>Reads the extract object: camelCase keys, comments and trailing commas allowed, unknown keys are errors.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ExtractConfig))]
internal sealed partial class ExtractJsonContext : JsonSerializerContext;

internal static class ExtractMapping
{
    /// <summary>The fbme request for one tool call. Archives, the output mode and the output folder come from the call.</summary>
    public static FbmeRequest ToFbmeRequest(ExtractConfig e, IReadOnlyList<string> archives, FbmeOutputMode output, string? outputDir = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new FbmeRequest
        {
            Archives = archives,
            HintArchiveCount = e.Hints.ArchiveCount,
            HintTotalBytes = e.Hints.TotalBytes,
            HintExpectedEntries = e.Hints.ExpectedEntries,
            Kind = e.Kind switch
            {
                ArchiveKind.Zip => FbmeArchiveKind.Zip,
                ArchiveKind.Cab => FbmeArchiveKind.Cab,
                ArchiveKind.ZipWithCab => FbmeArchiveKind.ZipWithCab,
                ArchiveKind.CabWithZip => FbmeArchiveKind.CabWithZip,
                ArchiveKind.CabWithCab => FbmeArchiveKind.CabWithCab,
                _ => throw new ArgumentOutOfRangeException(nameof(e)),
            },
            Format = NullIfEmpty(e.Format),
            InnerFormat = NullIfEmpty(e.InnerFormat),
            Folder = NullIfEmpty(e.Folder),
            Extensions = e.Match.Extensions,
            Globs = e.Match.Globs,
            PathGlobs = e.Match.PathGlobs,
            Recursive = e.Match.Recursive,
            CaseSensitive = e.Match.CaseSensitive,
            Output = output,
            CallbackSerial = e.Callback.Serial,
            CallbackChunked = e.Callback.Chunked,
            ChunkSize = checked(e.Callback.ChunkSizeKb * 1024),
            SkipCrcCheck = e.Callback.SkipCrcCheck,
            IoMode = e.IoMode switch
            {
                IoMode.Read => FbmeIoMode.Read,
                IoMode.Map => FbmeIoMode.Map,
                _ => FbmeIoMode.Auto,
            },
            OutputDir = outputDir,
            FolderLayout = e.FolderOutput.Layout switch
            {
                FolderLayout.RelativeToFolder => FbmeFolderLayout.RelativeToFolder,
                FolderLayout.Flat => FbmeFolderLayout.Flat,
                _ => FbmeFolderLayout.PerArchive,
            },
            Overwrite = e.FolderOutput.Overwrite switch
            {
                OverwriteMode.Skip => FbmeOverwrite.Skip,
                OverwriteMode.Error => FbmeOverwrite.Error,
                OverwriteMode.Rename => FbmeOverwrite.Rename,
                _ => FbmeOverwrite.Replace,
            },
            SkipTimestamps = e.FolderOutput.SkipTimestamps,
            SkipAttributes = e.FolderOutput.SkipAttributes,
            Durable = e.FolderOutput.Durable,
            InnerDetect = e.Nested.InnerDetect == InnerDetect.Magic ? FbmeInnerDetect.ByMagic : FbmeInnerDetect.ByExtension,
            InnerFolder = e.Nested.InnerFolder,
            InnerZipMode = e.Nested.InnerZipMode == InnerZipMode.Materialize ? FbmeInnerZipMode.Materialize : FbmeInnerZipMode.Stream,
        };
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
