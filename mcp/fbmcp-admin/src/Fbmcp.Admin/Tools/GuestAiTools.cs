// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>
/// The models that read what guests of the houses write: one setting for reviews, and one for messages. They are apart from
/// AI mode, because guests never agreed to anything.
/// </summary>
[McpServerToolType]
internal sealed class GuestAiTools(ReviewAiClient reviews, MessageAiClient messages)
{
    private const string Which = "reviews or messages.", Address = "The base address of an OpenAI-compatible API, for example https://models.example.com/v1.",
        Key = "The API key, if the server needs one.";

    [McpServerTool(Name = "get_guest_ai", Title = "Get the AI for guests' texts", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Whether models read guests' reviews or messages (choice.mode: on or off), and which ones: address, model, the servers that the " +
        "texts go to (hosts), and whether an API key is saved (only its last characters, never the key). model.saved false: they " +
        "come from the settings of the installation.")]
    public Task<JsonNode?> GetGuestAi([Description(Which)] string texts, CancellationToken ct = default) => Run(() => Of(texts).ReadAsync(ct));

    [McpServerTool(Name = "set_guest_ai_model", Title = "Set the AI for guests' texts", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Sets the model that reads guests' reviews or messages. Missing fields keep their value; a new address needs the API key again. " +
        "When texts would go to another server than before, the work is switched off, and only switch_guest_ai switches it on " +
        "again. Try it first with test_guest_ai_model. Confirm with the user first.")]
    public Task<JsonNode?> SetGuestAiModel(
        [Description(Which)] string texts,
        [Description(Address)] string? baseUrl = null,
        [Description("The model name the server knows.")] string? model = null,
        [Description("Only for reviews: the model that writes replies. Empty string: the same one.")] string? replyModel = null,
        [Description(Key + " Empty string removes the saved key. It is stored only in the key service.")] string? apiKey = null,
        [Description("How many questions are under way at the same time, 1 to 256.")] int? parallel = null,
        [Description("Tokens for a model that thinks before it answers, on top of the answer's own.")] int? thinkingTokens = null,
        [Description("The name of the limit on an answer: max_completion_tokens or max_tokens.")] string? limitName = null,
        [Description("A JSON object that is sent along with each question, for example {\"temperature\":0}.")] string? options = null,
        CancellationToken ct = default) =>
        Run(() => Of(texts).SaveAsync(Change(baseUrl, model, replyModel, apiKey, parallel, thinkingTokens, limitName, options), ct));

    [McpServerTool(Name = "test_guest_ai_model", Title = "Try an AI for guests' texts", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Asks the model a made-up question in the shape of the real work, without saving anything and without any guest's text. Same fields as set_guest_ai_model.")]
    public Task<JsonNode?> TestGuestAiModel(
        [Description(Which)] string texts,
        [Description(Address)] string? baseUrl = null,
        [Description("The model name.")] string? model = null,
        [Description("Only for reviews: the model that writes replies.")] string? replyModel = null,
        [Description(Key)] string? apiKey = null,
        [Description("Tokens for a model that thinks before it answers.")] int? thinkingTokens = null,
        [Description("max_completion_tokens or max_tokens.")] string? limitName = null,
        [Description("A JSON object that is sent along.")] string? options = null,
        CancellationToken ct = default) =>
        Run(() => Of(texts).TestAsync(Change(baseUrl, model, replyModel, apiKey, null, thinkingTokens, limitName, options), ct));

    [McpServerTool(Name = "list_guest_ai_models", Title = "List a server's models for guests' texts", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Lists the models that an OpenAI-compatible server offers (empty when it does not say). Nothing is saved.")]
    public Task<JsonNode?> ListGuestAiModels(
        [Description(Which)] string texts,
        [Description(Address)] string? baseUrl = null,
        [Description(Key)] string? apiKey = null,
        CancellationToken ct = default) => Run(() => Of(texts).ModelsAsync(Change(baseUrl, null, null, apiKey, null, null, null, null), ct));

    [McpServerTool(Name = "switch_guest_ai", Title = "Switch the AI for guests' texts on or off", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Switches the work of the models with guests' reviews or messages on or off, for everyone. Before switching on, read get_guest_ai, tell the user " +
        "to which servers (model.hosts) the guests' texts will go, and get a yes. It still reads only the texts of owners who agreed to these servers " +
        "themselves, in the portal.")]
    public Task<JsonNode?> SwitchGuestAi(
        [Description(Which)] string texts,
        [Description("True: on.")] bool on,
        [Description("To switch on: the servers that the user said yes to, as in model.hosts.")] string[]? hosts = null,
        CancellationToken ct = default) =>
        on && hosts is not { Length: > 0 }
            ? throw new McpException("To switch it on, name the servers that the user said yes to (hosts). get_guest_ai lists them as model.hosts.")
            : Run(() => Of(texts).SwitchAsync(on ? hosts : null, ct));

    [McpServerTool(Name = "delete_guest_ai_model", Title = "Delete the saved AI for guests' texts", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Switches the work off and deletes the saved address, model and API key. The model of the installation's settings is used when it is switched on again. Confirm with the user first.")]
    public Task<JsonNode?> DeleteGuestAiModel([Description(Which)] string texts, CancellationToken ct = default) => Run(() => Of(texts).RemoveAsync(ct));

    private GuestAiClient Of(string texts) => texts?.Trim().ToLowerInvariant() switch
    {
        "reviews" => reviews,
        "messages" => messages,
        _ => throw new McpException("texts must be reviews or messages."),
    };

    /// <summary>Only the fields given, so missing ones keep their value.</summary>
    private static JsonObject Change(string? baseUrl, string? model, string? replyModel, string? apiKey, int? parallel, int? thinkingTokens, string? limitName, string? options)
    {
        var change = new JsonObject();
        foreach ((string name, JsonNode? value) in ((string, JsonNode?)[])[
            ("baseUrl", Blank(baseUrl)), ("model", Blank(model)), ("replyModel", replyModel?.Trim()), ("apiKey", apiKey?.Trim()),
            ("parallel", parallel), ("thinkingTokens", thinkingTokens), ("limitName", Blank(limitName)), ("options", options?.Trim())])
        {
            if (value is not null)
            {
                change[name] = value;
            }
        }
        return change;
    }
}
