// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Assist.Chat;
using Fbmcp.Auth.Identity;
using Fbmcp.Auth.Keys;

namespace Fbmcp.Assist.Llm;

/// <summary>The model settings, changed by an admin in daph.</summary>
internal static partial class SettingsEndpoints
{
    internal sealed record TestResult(bool Ok, string Message);

    internal sealed record ModelList(IReadOnlyList<string> Models);

    /// <summary>The most that a test, and the two questions of a check, can use.</summary>
    private const long TestTokens = 1_000, CheckTokens = 5_000;

    public static void Map(WebApplication app)
    {
        RouteGroupBuilder group = app.MapGroup("/v1/settings").RequireAuthorization(Fbmcp.Auth.Permissions.AiManage);

        group.MapGet("", (ModelSettings settings) => TypedResults.Ok(settings.Describe()));

        group.MapPut("", async (ModelSettingsRequest body, ModelSettings settings, ILoggerFactory logs, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await settings.SaveAsync(body, ct).ConfigureAwait(false));
            }
            catch (ModelSettingsException e)
            {
                return TypedResults.ValidationProblem(e.Errors);
            }
            catch (KeysUnavailableException e)
            {
                return Away(logs, e, "The key service does not answer, so nothing was changed. Try again in a minute.");
            }
        });

        // Switches AI mode off for everyone and wipes the saved key. PUT switches it on again.
        group.MapDelete("", async (ModelSettings settings, ILoggerFactory logs) =>
        {
            try
            {
                return Results.Ok(await settings.DisableAsync().ConfigureAwait(false));
            }
            catch (KeysUnavailableException e)
            {
                return Away(logs, e, "AI mode is off now, but the saved key is not wiped yet, because the key service does not answer. Switch it off again in a minute.");
            }
        });

        group.MapPost("/test", (ModelSettingsRequest body, HttpContext http, ModelSettings settings, UsageLedger usage, ILoggerFactory logs, CancellationToken ct) =>
            TryAsync(body, TestTokens, http, settings, usage, logs, async (candidate, meter) =>
            {
                string reply = await settings.TestAsync(candidate, meter, ct).ConfigureAwait(false);
                return new TestResult(true, reply.Length == 0 ? "The model answered." : $"The model answered: \"{Short(reply)}\"");
            }, why => new TestResult(false, why), ct));

        // Tries the model of a change on a stand-in tool and suggests a profile. Nothing is saved; no data is read.
        group.MapPost("/check", (ModelSettingsRequest body, HttpContext http, ModelSettings settings, UsageLedger usage, ILoggerFactory logs, CancellationToken ct) =>
            TryAsync(body, CheckTokens, http, settings, usage, logs, (candidate, meter) => settings.CheckAsync(candidate, meter, ct),
                why => new ModelCheck([new ModelCheckStep("reach", "Answers", false, why, 0)], "", why), ct));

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

    private static IResult Away(ILoggerFactory logs, KeysUnavailableException e, string what)
    {
        NotKept(logs.CreateLogger("Fbmcp.Assist.Settings"), e);
        return Results.Problem(title: what, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// Asks the model of a change (not saved). It counts towards the installation's month like every other question, and
    /// not towards the admin's own day.
    /// </summary>
    private static async Task<IResult> TryAsync<T>(
        ModelSettingsRequest body, long tokens, HttpContext http, ModelSettings settings, UsageLedger usage, ILoggerFactory logs,
        Func<LlmOptions, TokenMeter, Task<T>> ask, Func<string, T> failed, CancellationToken ct)
    {
        LlmOptions candidate;
        try
        {
            candidate = settings.Apply(body);
        }
        catch (ModelSettingsException e)
        {
            return TypedResults.ValidationProblem(e.Errors);
        }
        (string id, string name) = UsageLedger.Who(http.User);
        Reservation reserved = await usage.ReserveAsync(id, name, candidate.Model, tokens, 0, ct).ConfigureAwait(false);
        if (reserved.Id is not { } reservation) return Results.Ok(failed(UsageLedger.Why(reserved).Text));
        var meter = new TokenMeter(tokens);
        try
        {
            return Results.Ok(await ask(candidate, meter).ConfigureAwait(false));
        }
        catch (Exception e) when (ModelErrors.IsKnown(e))
        {
            TestFailed(logs.CreateLogger("Fbmcp.Assist.Settings"), e);
            return Results.Ok(failed(Explain(e)));
        }
        finally
        {
            await usage.SettleAsync(reservation, meter).ConfigureAwait(false);
        }
    }

    /// <summary>Why the model did not answer, without the key or the request.</summary>
    internal static string Explain(Exception e) => IsInside(e) ? "This address leads into this installation. Only a server outside of it can be used." : ModelErrors.Cause(e) switch
    {
        OperationCanceledException => "The model did not answer within a minute.",
        System.ClientModel.ClientResultException { Status: 401 or 403 } => "The server refused the API key.",
        System.ClientModel.ClientResultException { Status: 404 } => "The server does not know this model or address.",
        System.ClientModel.ClientResultException { Status: > 0 } c => $"The server answered with {c.Status}.",
        HttpRequestException => "The server could not be reached.",
        _ => "The model did not answer.",
    };

    private static bool IsInside(Exception? e) => e is not null && (e is InsideAddressException || IsInside(e.InnerException));

    private static string Short(string text) => text.Length <= 80 ? text : text[..80] + "…";

    [LoggerMessage(Level = LogLevel.Error, Message = "The model settings could not be kept in the key service")]
    private static partial void NotKept(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trying the model settings failed")]
    private static partial void TestFailed(ILogger logger, Exception error);
}
