// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fbmcp.Assist.Llm;

/// <summary>
/// Adds the fields an admin chose, such as <c>{"temperature":0}</c>, to each question. Servers refuse fields they do not
/// know, so nothing is sent unasked.
/// </summary>
internal sealed class ExtraFields(JsonObject fields) : PipelinePolicy
{
    /// <summary>What the assistant sets itself: its limits and tools would not hold if these could be changed.</summary>
    private static readonly string[] Fixed =
    [
        "model", "messages", "n", "stream", "stream_options", "tools", "tool_choice", "parallel_tool_calls", "functions", "function_call",
        "response_format", "max_tokens", "max_completion_tokens",
    ];

    /// <returns>Null: <paramref name="wrong"/> says what is wrong with it.</returns>
    public static JsonObject? Read(string text, out string? wrong)
    {
        ArgumentNullException.ThrowIfNull(text);
        wrong = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }
        JsonObject? o = null;
        try
        {
            o = JsonNode.Parse(text) as JsonObject;
            wrong = o?.Select(f => f.Key).FirstOrDefault(Fixed.Contains) is { } taken ? $"fields without \"{taken}\", which the assistant sets itself" : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            // Said below. One name can also be there twice.
            o = null;
        }
        wrong = o is null ? "a JSON object, such as {\"temperature\":0}" : wrong;
        return wrong is null ? o : null;
    }

    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Request.Content is { } content)
        {
            using var body = new MemoryStream();
            content.WriteTo(body, message.CancellationToken);
            message.Request.Content = With(body);
        }
        ProcessNext(message, pipeline, currentIndex);
    }

    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Request.Content is { } content)
        {
            using var body = new MemoryStream();
            await content.WriteToAsync(body, message.CancellationToken).ConfigureAwait(false);
            message.Request.Content = With(body);
        }
        await ProcessNextAsync(message, pipeline, currentIndex).ConfigureAwait(false);
    }

    private BinaryContent With(MemoryStream body)
    {
        JsonObject question = JsonNode.Parse(body.ToArray())!.AsObject();
        foreach ((string name, JsonNode? value) in fields)
        {
            question[name] = value?.DeepClone();
        }
        return BinaryContent.Create(BinaryData.FromString(question.ToJsonString()));
    }
}
