// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.Json;
using Fbme;
using Fbmp;
using Fbmdr;
using ModelContextProtocol;

namespace Fbmcp.WorkerMcp.Tools;

internal static class ToolSupport
{
    /// <summary>
    /// Runs a tool body and turns the errors a caller can act on (bad arguments, paths, a workflow the libraries refuse,
    /// a missing license or library) into <see cref="McpException"/>, whose message the model sees.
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
        catch (FbmeException e)
        {
            throw new McpException($"fbme failed: {e.Message}", e);
        }
        catch (FbmpException e)
        {
            throw new McpException($"fbmp failed: {e.Message}", e);
        }
        catch (FbmdrException e)
        {
            throw new McpException($"fbmdr failed: {e.Message}", e);
        }
        catch (InvalidOperationException e)
        {
            // Writing that is off, no workflows folder, no license, or a library that failed to load.
            throw new McpException(e.Message, e);
        }
        catch (DllNotFoundException e)
        {
            throw new McpException($"{e.Message} Build the libraries (scripts/build-native.sh in fbmcp-w-mcp) and build or publish again.", e);
        }
        catch (OperationCanceledException e)
        {
            throw new McpException("The call was cancelled.", e);
        }
        catch (IOException e)
        {
            throw new McpException($"Could not read or write a file: {e.Message}", e);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new McpException($"Not allowed to read or write a file: {e.Message}", e);
        }
    }

    public static int Clamp(int value, int min, int max, string name) =>
        value < min || value > max ? throw new ArgumentException($"'{name}' must be from {min} to {max}.") : value;
}
