// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbme;
using ModelContextProtocol;

namespace Fbmcp.FbmeMcp.Tools;

internal static class ToolSupport
{
    /// <summary>
    /// Runs a tool body and turns the errors a caller can act on (bad arguments, paths, fbme's refusals, a missing
    /// license or library) into <see cref="McpException"/>, whose message the model sees.
    /// </summary>
    public static T Run<T>(Func<T> body)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            return body();
        }
        catch (ArgumentException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (JsonException e)
        {
            throw new McpException(e.Message, e);
        }
        catch (FbmeException e) when (e.Status is FbmeStatus.LicenseMissing or FbmeStatus.LicenseInvalid or FbmeStatus.LicenseExpired)
        {
            throw new McpException(FbmeEngine.LicenseMessage(e.Status), e);
        }
        catch (FbmeException e)
        {
            throw new McpException($"fbme failed: {e.Message} ({e.Status}).", e);
        }
        catch (InvalidOperationException e)
        {
            // A license problem, or a library that failed to load or has the wrong version.
            throw new McpException(e.Message, e);
        }
        catch (DllNotFoundException e)
        {
            throw new McpException($"{e.Message} Build libfbme (scripts/build-native.sh in fbme-mcp) and build or publish again, or start with --fbme-library.", e);
        }
        catch (IOException e)
        {
            throw new McpException($"Could not read a file: {e.Message}", e);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new McpException($"Not allowed to read a file: {e.Message}", e);
        }
    }

    public static int Clamp(int value, int min, int max, string name) =>
        value < min || value > max ? throw new ArgumentException($"'{name}' must be from {min} to {max}.") : value;
}
