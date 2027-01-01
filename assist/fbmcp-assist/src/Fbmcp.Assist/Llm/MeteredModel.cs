// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;

namespace Fbmcp.Assist.Llm;

/// <summary>What one answer used so far, over all its calls to the model.</summary>
/// <param name="reserved">The tokens set aside for the answer.</param>
internal sealed class TokenMeter(long reserved)
{
    public long Reserved { get; } = reserved;
    public long Input { get; private set; }
    public long Output { get; private set; }

    /// <summary>The answer used what was set aside for it: it has to end now.</summary>
    public bool Spent => Input + Output >= Reserved;

    public void Add(long input, long output)
    {
        Input += Math.Max(0, input);
        Output += Math.Max(0, output);
    }
}

/// <summary>
/// Counts every call to a model. A call whose use the model does not report, because it was stopped or because its server
/// never says, counts as the most it can have used. A call that the server refused counts nothing.
/// </summary>
internal sealed class MeteredModel(IChatClient inner, TokenMeter meter) : DelegatingChatClient(inner)
{
    /// <summary>When the question sets no limit on the answer.</summary>
    private const int DefaultOutput = 4096;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        List<ChatMessage> asked = [.. messages];
        UsageDetails? used = null;
        bool refused = false;
        try
        {
            ChatResponse answer = await base.GetResponseAsync(asked, options, cancellationToken).ConfigureAwait(false);
            used = answer.Usage;
            return answer;
        }
        catch (Exception e) when (IsRefusal(e))
        {
            refused = true;
            throw;
        }
        finally
        {
            Count(asked, options, used, refused);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        List<ChatMessage> asked = [.. messages];
        UsageDetails? used = null;
        bool refused = false;
        IAsyncEnumerator<ChatResponseUpdate> updates = base.GetStreamingResponseAsync(asked, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                try
                {
                    if (!await updates.MoveNextAsync().ConfigureAwait(false)) break;
                }
                catch (Exception e) when (IsRefusal(e))
                {
                    refused = true;
                    throw;
                }
                foreach (UsageContent u in updates.Current.Contents.OfType<UsageContent>())
                {
                    (used ??= new UsageDetails()).Add(u.Details);
                }
                yield return updates.Current;
            }
        }
        finally
        {
            Count(asked, options, used, refused);
            await updates.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Count(List<ChatMessage> asked, ChatOptions? options, UsageDetails? used, bool refused)
    {
        if (refused) return;
        bool told = (used?.InputTokenCount ?? 0) + (used?.OutputTokenCount ?? 0) > 0;
        meter.Add(told ? used!.InputTokenCount ?? 0 : MostInput(asked, options), told ? used!.OutputTokenCount ?? 0 : options?.MaxOutputTokens ?? DefaultOutput);
    }

    /// <summary>A token is more than two bytes of text, in every language the assistant is asked in.</summary>
    internal static long MostInput(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        long bytes = 0;
        foreach (AIContent c in messages.SelectMany(m => m.Contents))
        {
            bytes += c switch
            {
                TextContent t => Size(t.Text),
                FunctionCallContent f => Size(f.Name) + (f.Arguments?.Sum(a => Size(a.Key) + Size(a.Value?.ToString())) ?? 0),
                FunctionResultContent r => Size(r.Result?.ToString()),
                _ => Size(c.ToString()),
            };
        }
        foreach (AIFunctionDeclaration tool in options?.Tools?.OfType<AIFunctionDeclaration>() ?? [])
        {
            bytes += Size(tool.Name) + Size(tool.Description) + Size(tool.JsonSchema.GetRawText());
        }
        return bytes / 2;

        static long Size(string? text) => text is null ? 0 : Encoding.UTF8.GetByteCount(text);
    }

    /// <summary>The server answered with an error, or was never reached: it wrote nothing.</summary>
    private static bool IsRefusal(Exception e) => e switch
    {
        AggregateException a => a.InnerExceptions.All(IsRefusal), // The OpenAI client's error after its retries.
        System.ClientModel.ClientResultException { Status: >= 400 } => true,
        Anthropic.Exceptions.AnthropicApiException => true,
        HttpRequestException { StatusCode: not null } => true,
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError } => true,
        _ => e.InnerException is HttpRequestException inner && IsRefusal(inner),
    };
}
