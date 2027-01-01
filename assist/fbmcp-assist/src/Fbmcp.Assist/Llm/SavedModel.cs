// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using Fbmcp.Auth.Keys;

namespace Fbmcp.Assist.Llm;

/// <summary>Where the model settings that an admin saved are kept, as one text.</summary>
internal interface ISavedModel
{
    /// <summary>What was saved; null: nothing yet.</summary>
    /// <exception cref="KeysUnavailableException">It cannot be asked now.</exception>
    Task<string?> ReadAsync(CancellationToken ct);

    /// <summary>Keeps it in place of the one before, of which nothing is left.</summary>
    /// <exception cref="KeysUnavailableException">It cannot be kept now.</exception>
    Task WriteAsync(string settings, CancellationToken ct);
}

/// <summary>
/// In the key service, because the API key is among them. All settings are one value, so a key never meets an address that
/// it was not saved for.
/// </summary>
internal sealed class SavedModel(IConfiguration configuration, TimeProvider time) : ISavedModel, IDisposable
{
    private const string Name = "model";

    private readonly KeyStore store = new(KeyStoreOptions.Read(configuration), time);

    public Task<string?> ReadAsync(CancellationToken ct) => store.ReadAsync(Name, ct);

    public Task WriteAsync(string settings, CancellationToken ct) => store.WriteAsync(Name, settings, ct);

    public void Dispose() => store.Dispose();
}

/// <summary>
/// Reads the saved settings before the first question. While the key service does not answer, AI mode stays off: an admin
/// may have switched it off, and only the saved settings say so.
/// </summary>
internal sealed partial class ModelLoader(ModelSettings settings, ILogger<ModelLoader> log) : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!await TryAsync(cancellationToken).ConfigureAwait(false))
        {
            await base.StartAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await Task.Delay(Pause, stoppingToken).ConfigureAwait(false);
        }
        while (!await TryAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task<bool> TryAsync(CancellationToken ct)
    {
        try
        {
            await settings.LoadAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (KeysUnavailableException e)
        {
            LogNotRead(log, e);
            return false;
        }
    }

    [LoggerMessage(1, LogLevel.Error, "The model settings cannot be read from the key service. AI mode is off until they are.")]
    private static partial void LogNotRead(ILogger log, Exception e);
}
