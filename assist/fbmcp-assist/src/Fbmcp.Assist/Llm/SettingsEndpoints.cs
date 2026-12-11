// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

namespace Fbmcp.Assist.Llm;

/// <summary>The model settings, changed by an admin in daph's Settings (docs/api.md).</summary>
internal static partial class SettingsEndpoints
{
    internal sealed record TestResult(bool Ok, string Message);

    internal sealed record ModelList(IReadOnlyList<string> Models);

    public static void Map(WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup("/v1/settings").RequireAuthorization(Fbmcp.Auth.AuthPolicies.Admin).RequireCors(Cors.Portal);

        group.MapGet("", (ModelSettings settings) => TypedResults.Ok(settings.Describe()));

        group.MapPut("", (ModelSettingsRequest body, ModelSettings settings) =>
        {
            try
            {
                return Results.Ok(settings.Save(body));
            }
            catch (ModelSettingsException e)
            {
                return TypedResults.ValidationProblem(e.Errors);
            }
        });

        // Switches AI mode off for everyone and wipes the saved key. PUT switches it on again.
        group.MapDelete("", (ModelSettings settings) => TypedResults.Ok(settings.Disable()));

        group.MapPost("/test", async (ModelSettingsRequest body, ModelSettings settings, ILoggerFactory logs, CancellationToken ct) =>
        {
            try
            {
                string reply = await settings.TestAsync(body, ct).ConfigureAwait(false);
                return Results.Ok(new TestResult(true, reply.Length == 0 ? "The model answered." : $"The model answered: \"{Short(reply)}\""));
            }
            catch (ModelSettingsException e)
            {
                return TypedResults.ValidationProblem(e.Errors);
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or InvalidOperationException
                                          or System.ClientModel.ClientResultException or Anthropic.Exceptions.AnthropicException)
            {
                TestFailed(logs.CreateLogger("Fbmcp.Assist.Settings"), e);
                return Results.Ok(new TestResult(false, Explain(e)));
            }
        });

        // Tries the model of a change on a stand-in tool and suggests a profile. Nothing is saved; no data is read.
        group.MapPost("/check", async (ModelSettingsRequest body, ModelSettings settings, ILoggerFactory logs, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await settings.CheckAsync(body, ct).ConfigureAwait(false));
            }
            catch (ModelSettingsException e)
            {
                return TypedResults.ValidationProblem(e.Errors);
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or InvalidOperationException
                                          or System.ClientModel.ClientResultException or Anthropic.Exceptions.AnthropicException)
            {
                TestFailed(logs.CreateLogger("Fbmcp.Assist.Settings"), e);
                return Results.Ok(new ModelCheck([new ModelCheckStep("reach", "Answers", false, Explain(e), 0)], "", Explain(e)));
            }
        });

        group.MapPost("/models", async (ModelSettingsRequest body, ModelSettings settings, ILoggerFactory logs, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(new ModelList(await settings.ModelsAsync(body, ct).ConfigureAwait(false)));
            }
            catch (ModelSettingsException e)
            {
                return TypedResults.ValidationProblem(e.Errors);
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or System.Text.Json.JsonException)
            {
                TestFailed(logs.CreateLogger("Fbmcp.Assist.Settings"), e);
                return Results.Ok(new ModelList([]));
            }
        });
    }

    /// <summary>Why the model did not answer, without the key or the request.</summary>
    internal static string Explain(Exception e) => e switch
    {
        OperationCanceledException => "The model did not answer within a minute.",
        System.ClientModel.ClientResultException { Status: 401 or 403 } => "The server refused the API key.",
        System.ClientModel.ClientResultException { Status: 404 } => "The server does not know this model or address.",
        System.ClientModel.ClientResultException { Status: > 0 } c => $"The server answered with {c.Status}.",
        Anthropic.Exceptions.AnthropicException => "The Claude API refused the request. Check the API key and the model.",
        HttpRequestException => "The server could not be reached.",
        _ => "The model did not answer.",
    };

    private static string Short(string text) => text.Length <= 80 ? text : text[..80] + "…";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trying the model settings failed")]
    private static partial void TestFailed(ILogger logger, Exception error);
}
