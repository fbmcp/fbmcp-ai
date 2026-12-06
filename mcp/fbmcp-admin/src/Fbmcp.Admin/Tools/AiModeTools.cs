// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Text.Json.Nodes;
using Fbmcp.Admin.Api;
using ModelContextProtocol.Server;
using static Fbmcp.Admin.Tools.ToolSupport;

namespace Fbmcp.Admin.Tools;

/// <summary>
/// daph's AI mode, kept by fbmcp-assist: whether it is on, and the model that answers. AI mode is off until a model is
/// set up. Only fbmcp-c admins can see or change it.
/// </summary>
[McpServerToolType]
internal sealed class AiModeTools(AssistClient assist)
{
    [McpServerTool(Name = "get_ai_mode", Title = "Get AI mode", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Whether daph's AI mode is on (enabled) and which model answers: provider, address, model, whether questions " +
        "leave the installation (cloud), and whether an API key is saved (only its last characters, never the key).")]
    public Task<JsonNode?> GetAiMode(CancellationToken ct = default) => Run(() => assist.SettingsAsync(ct));

    [McpServerTool(Name = "set_ai_model", Title = "Set the AI model", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Sets the model that answers in daph's AI mode. While AI mode is off, this switches it on. It needs a local " +
        "server's address and model name, or an API key. Missing fields keep their value; a new provider or address " +
        "needs the API key again. Try it first with test_ai_model. With a cloud model, questions and the numbers the " +
        "model reads leave the installation: say so to the user.")]
    public Task<JsonNode?> SetAiModel(
        [Description("openai (any OpenAI-compatible server: llama.cpp, Ollama, vLLM, LM Studio, OpenCode, OpenAI) or anthropic (the Claude API).")] string? provider = null,
        [Description("For openai: the server's /v1 address, for example http://localhost:8081/v1. Empty string: OpenAI's own API.")] string? baseUrl = null,
        [Description("The model name the server knows. For anthropic, empty means claude-opus-5-5.")] string? model = null,
        [Description("True when the model runs outside this installation.")] bool? cloud = null,
        [Description("The API key, if the server needs one. Empty string removes the saved key. It is stored only in fbmcp-assist.")] string? apiKey = null,
        CancellationToken ct = default) => Run(() => assist.SaveAsync(Change(provider, baseUrl, model, cloud, apiKey), ct));

    [McpServerTool(Name = "test_ai_model", Title = "Try an AI model", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Asks a model for one word, without saving anything, to see that it answers. Same fields as set_ai_model.")]
    public Task<JsonNode?> TestAiModel(
        [Description("openai or anthropic.")] string? provider = null,
        [Description("For openai: the server's /v1 address.")] string? baseUrl = null,
        [Description("The model name.")] string? model = null,
        [Description("True when the model runs outside this installation.")] bool? cloud = null,
        [Description("The API key, if the server needs one.")] string? apiKey = null,
        CancellationToken ct = default) => Run(() => assist.TestAsync(Change(provider, baseUrl, model, cloud, apiKey), ct));

    [McpServerTool(Name = "list_ai_models", Title = "List a server's models", ReadOnly = true, Idempotent = true, OpenWorld = true)]
    [Description("Lists the models an OpenAI-compatible server offers that can call tools (empty when it does not say). Nothing is saved.")]
    public Task<JsonNode?> ListAiModels(
        [Description("The server's /v1 address, for example http://localhost:11434/v1.")] string? baseUrl = null,
        [Description("The API key, if the server needs one.")] string? apiKey = null,
        CancellationToken ct = default) => Run(() => assist.ModelsAsync(Change("openai", baseUrl, null, null, apiKey), ct));

    [McpServerTool(Name = "switch_ai_off", Title = "Switch AI mode off", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Switches daph's AI mode off for everyone: running answers stop, the connection to the model closes, and the " +
        "saved address, model and API key are deleted. It stays off after a restart, until set_ai_model is called " +
        "with a model and key again. Confirm with the user first.")]
    public Task<JsonNode?> SwitchAiOff(CancellationToken ct = default) => Run(() => assist.SwitchOffAsync(ct));

    /// <summary>A change for fbmcp-assist: only the fields given, so missing ones keep their value.</summary>
    internal static JsonObject Change(string? provider, string? baseUrl, string? model, bool? cloud, string? apiKey)
    {
        var change = new JsonObject();
        if (Blank(provider) is { } p)
        {
            change["provider"] = p.ToLowerInvariant();
        }
        if (baseUrl is not null)
        {
            change["baseUrl"] = baseUrl.Trim();
        }
        if (Blank(model) is { } m)
        {
            change["model"] = m;
        }
        if (cloud is { } c)
        {
            change["cloud"] = c;
        }
        if (apiKey is not null)
        {
            change["apiKey"] = apiKey.Trim();
        }
        return change;
    }
}
