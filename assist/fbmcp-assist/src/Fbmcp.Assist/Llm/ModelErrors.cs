// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Assist.Llm;

/// <summary>The errors of a call to a model, whichever client made it.</summary>
internal static class ModelErrors
{
    /// <summary>Whether this is a model that failed or was not reached, and no fault of this service.</summary>
    public static bool IsKnown(Exception e) =>
        e is OperationCanceledException or HttpRequestException or InvalidOperationException
            or System.ClientModel.ClientResultException or Anthropic.Exceptions.AnthropicException
        || (e is AggregateException a && a.InnerExceptions.All(IsKnown));

    /// <summary>
    /// The error that says why. The OpenAI client reports one error for each of its tries, and wraps the one of a
    /// server it never reached.
    /// </summary>
    public static Exception Cause(Exception e) => e switch
    {
        AggregateException { InnerExceptions: [.., var last] } => Cause(last),
        System.ClientModel.ClientResultException { Status: 0, InnerException: HttpRequestException unreached } => unreached,
        _ => e,
    };
}
