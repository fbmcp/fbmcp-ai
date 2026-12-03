// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Fbmcp.FbmdrMcp;

/// <summary>
/// Where libfbmdr is. The fbmdr binding loads the file in FBMDR_LIBRARY, else <c>runtimes/&lt;rid&gt;/native/</c> next to the
/// server (where the build puts it), else what .NET finds. --fbmdr-library sets FBMDR_LIBRARY.
/// </summary>
internal static class LibraryLocation
{
    public const string EnvironmentVariable = "FBMDR_LIBRARY";

    public static string FileName { get; } =
        OperatingSystem.IsWindows() ? "fbmdr.dll" : OperatingSystem.IsMacOS() ? "libfbmdr.dylib" : "libfbmdr.so";

    /// <summary>Points the binding at a file, or at the file in a folder. Null keeps the default search.</summary>
    public static void Use(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return;
        }
        string full = Path.GetFullPath(configured);
        string file = Directory.Exists(full) ? Path.Combine(full, FileName) : full;
        if (!File.Exists(file))
        {
            throw new ArgumentException($"--fbmdr-library: '{file}' does not exist.");
        }
        Environment.SetEnvironmentVariable(EnvironmentVariable, file);
    }

    /// <summary>The file the binding will load. Throws <see cref="DllNotFoundException"/> with the fix when there is none.</summary>
    public static string Find()
    {
        string? custom = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrEmpty(custom))
        {
            return custom;
        }
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeIdentifier(), "native", FileName),
            Path.Combine(AppContext.BaseDirectory, FileName),
        ];
        return candidates.FirstOrDefault(File.Exists) ?? throw new DllNotFoundException(
            $"libfbmdr was not found next to fbmdr-mcp. Build it (scripts/build-native.sh in fbmdr-mcp) and build or publish " +
            "again, or start with --fbmdr-library.");
    }

    private static string RuntimeIdentifier()
    {
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture other => other.ToString().ToLowerInvariant(),
        };
        return $"{os}-{arch}";
    }
}
