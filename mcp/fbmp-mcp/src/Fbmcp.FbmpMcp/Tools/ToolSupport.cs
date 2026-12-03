// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbmp;
using ModelContextProtocol;

namespace Fbmcp.FbmpMcp.Tools;

internal static class ToolSupport
{
    /// <summary>
    /// Runs a tool body and turns the errors a caller can act on (bad arguments, paths, fbmp's refusals, a missing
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
        catch (FbmpException e) when (e.Status is FbmpStatus.LicenseMissing or FbmpStatus.LicenseInvalid or FbmpStatus.LicenseExpired)
        {
            throw new McpException(FbmpEngine.LicenseMessage(e.Status), e);
        }
        catch (FbmpException e)
        {
            throw new McpException($"fbmp failed: {e.Message} ({e.Status}).", e);
        }
        catch (InvalidOperationException e)
        {
            // A license problem, or a library that failed to load or has the wrong version.
            throw new McpException(e.Message, e);
        }
        catch (DllNotFoundException e)
        {
            throw new McpException($"{e.Message} Build libfbmp (scripts/build-native.sh in fbmp-mcp) and build or publish again, or start with --fbmp-library.", e);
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
