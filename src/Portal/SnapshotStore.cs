// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;

namespace Aftory.Portal;

/// <summary>What the portal knows about a slot besides the encrypted content: nothing that says whose it is.</summary>
internal sealed record SlotState(DateTimeOffset ExpiresAt, bool Closed, int Opens, DateTimeOffset? LastOpenedAt);

internal enum PutOutcome
{
    Stored,

    /// <summary>Withdrawn or expired: a snapshot sent late never opens the slot again.</summary>
    Closed,
    TooLarge,
}

/// <summary>
/// Encrypted snapshots as files: {slot}.jwe and {slot}.json next to it. One process owns the directory. A closed slot keeps
/// its state for a while, so that the visitor reads "ended" and not "unknown".
/// </summary>
internal sealed class SnapshotStore : IDisposable
{
    /// <summary>How long after its end a slot is still known.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromDays(30);

    private readonly string _root;
    private readonly long _maxBytes;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SnapshotStore(PortalOptions options, TimeProvider time)
    {
        _root = options.DataPath;
        _maxBytes = options.MaxSnapshotBytes;
        _time = time;
        Directory.CreateDirectory(_root);
        // Left by a stop in the middle of an upload.
        foreach (var file in Directory.EnumerateFiles(_root, "*.tmp"))
        {
            File.Delete(file);
        }
    }

    /// <summary>32 lower-case hex characters; the only thing that ever becomes part of a path.</summary>
    public static bool IsSlot(string value) => value.Length == 32 && value.All(char.IsAsciiHexDigitLower);

    public async Task<(PutOutcome Outcome, SlotState? State)> PutAsync(string slot, DateTimeOffset expiresAt, Stream content, CancellationToken ct)
    {
        var temp = Path.Combine(_root, $"{Guid.NewGuid():N}.tmp");
        try
        {
            if (!await SaveAsync(temp, content, ct))
            {
                return (PutOutcome.TooLarge, null);
            }

            await _gate.WaitAsync(ct);
            try
            {
                var state = await ReadAsync(slot);
                if (state is not null && Ended(state))
                {
                    return (PutOutcome.Closed, null);
                }

                // State first: content without an end date must never lie here.
                state = (state ?? new(expiresAt, false, 0, null)) with { ExpiresAt = expiresAt };
                await WriteAsync(slot, state);
                File.Move(temp, ContentPath(slot), overwrite: true);
                return (PutOutcome.Stored, state);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Deletes the content and closes the slot. Also for a slot never seen, so that a late snapshot finds it closed.</summary>
    public async Task<SlotState> CloseAsync(string slot, DateTimeOffset expiresAt, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var state = (await ReadAsync(slot) ?? new(expiresAt, false, 0, null)) with { Closed = true };
            await WriteAsync(slot, state);
            File.Delete(ContentPath(slot));
            return state;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The content of a working slot, counted as opened; no stream when it ended; null when the slot is unknown.</summary>
    public async Task<(Stream? Content, bool Ended)?> OpenAsync(string slot, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (await ReadAsync(slot) is not { } state)
            {
                return null;
            }

            if (Ended(state))
            {
                File.Delete(ContentPath(slot));
                return (null, true);
            }

            if (!File.Exists(ContentPath(slot)))
            {
                return null;
            }

            var content = new FileStream(ContentPath(slot), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, useAsync: true);
            await WriteAsync(slot, state with { Opens = state.Opens == int.MaxValue ? state.Opens : state.Opens + 1, LastOpenedAt = _time.GetUtcNow() });
            return (content, false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deletes the content of slots that ended, and forgets those that ended long ago.</summary>
    public async Task CleanAsync(CancellationToken ct)
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*.json").ToList())
        {
            var slot = Path.GetFileNameWithoutExtension(file);
            if (!IsSlot(slot))
            {
                continue;
            }

            await _gate.WaitAsync(ct);
            try
            {
                if (await ReadAsync(slot) is not { } state || !Ended(state))
                {
                    continue;
                }

                File.Delete(ContentPath(slot));
                if (state.ExpiresAt + Remembered <= _time.GetUtcNow())
                {
                    File.Delete(file);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    public void Dispose() => _gate.Dispose();

    private bool Ended(SlotState state) => state.Closed || state.ExpiresAt <= _time.GetUtcNow();

    private string ContentPath(string slot) => Path.Combine(_root, $"{slot}.jwe");

    private string StatePath(string slot) => Path.Combine(_root, $"{slot}.json");

    private async Task<bool> SaveAsync(string path, Stream content, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        var buffer = new byte[81920];
        long size = 0;
        int read;
        while ((read = await content.ReadAsync(buffer, ct)) > 0)
        {
            size += read;
            if (size > _maxBytes)
            {
                return false;
            }

            await file.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        return true;
    }

    private async Task<SlotState?> ReadAsync(string slot) =>
        File.Exists(StatePath(slot)) ? JsonSerializer.Deserialize<SlotState>(await File.ReadAllBytesAsync(StatePath(slot)), JsonSerializerOptions.Web) : null;

    /// <summary>Not cancellable: a state is written whole or not at all.</summary>
    private async Task WriteAsync(string slot, SlotState state)
    {
        var temp = Path.Combine(_root, $"{Guid.NewGuid():N}.tmp");
        await File.WriteAllBytesAsync(temp, JsonSerializer.SerializeToUtf8Bytes(state, JsonSerializerOptions.Web));
        File.Move(temp, StatePath(slot), overwrite: true);
    }
}

/// <summary>Expired snapshots go within the hour, also when Aftory never calls again.</summary>
internal sealed partial class SnapshotCleaner(SnapshotStore store, TimeProvider time, ILogger<SnapshotCleaner> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        do
        {
            try
            {
                await store.CleanAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Removing expired snapshots failed; retrying in an hour")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
