using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace AppleMusicRpc.Services;

public sealed class DiscordRpcClient : IAsyncDisposable
{
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> pending = new();
    private NamedPipeClientStream? pipe;
    private CancellationTokenSource? lifetime;
    public bool IsConnected => pipe?.IsConnected == true;
    public string? Username { get; private set; }
    public string? LastError { get; private set; }
    public int ConfirmedButtonCount { get; private set; }
    public JsonElement? LastAcknowledgedActivity { get; private set; }

    public async Task ConnectAsync(string applicationId, CancellationToken token, string? testPipe = null)
    {
        await lifecycle.WaitAsync(token);
        try
        {
            if (IsConnected) return;
            DisconnectCore();
            for (var index = 0; index < (testPipe is null ? 10 : 1); index++)
            {
                var candidate = new NamedPipeClientStream(".", testPipe ?? $"discord-ipc-{index}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await candidate.ConnectAsync(150, token);
                }
                catch (Exception ex) when (ex is TimeoutException or IOException)
                {
                    candidate.Dispose();
                    continue;
                }
                try
                {
                    using var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    handshakeTimeout.CancelAfter(TimeSpan.FromSeconds(4));
                    await WriteFrameAsync(candidate, 0, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = applicationId }), handshakeTimeout.Token);
                    var ready = await ReadFrameAsync(candidate, handshakeTimeout.Token);
                    using var document = JsonDocument.Parse(ready.Body);
                    if (ready.Opcode != 1 || !document.RootElement.TryGetProperty("evt", out var evt) || evt.GetString() != "READY")
                        throw new IOException("Discord rejected the application connection. Try again later.");
                    Username = document.RootElement.TryGetProperty("data", out var data) && data.TryGetProperty("user", out var user) && user.TryGetProperty("username", out var name)
                        ? name.GetString() : null;
                    pipe = candidate;
                    lifetime = new CancellationTokenSource();
                    LastError = null;
                    _ = ReadLoopAsync(candidate, lifetime.Token);
                    AppLog.Write("Discord RPC connected.");
                    return;
                }
                catch
                {
                    candidate.Dispose();
                    throw;
                }
            }
            throw new IOException("Discord was not found. Open the Discord desktop app.");
        }
        finally { lifecycle.Release(); }
    }

    public async Task SetActivityAsync(Dictionary<string, object?>? activity, CancellationToken token)
    {
        var target = pipe ?? throw new IOException("The Discord connection is closed.");
        var nonce = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[nonce] = completion;
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { cmd = "SET_ACTIVITY", args = new { pid = Environment.ProcessId, activity }, nonce });
            await writes.WaitAsync(token);
            try { await WriteFrameAsync(target, 1, payload, token); }
            finally { writes.Release(); }
            var response = await completion.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            if (response.TryGetProperty("evt", out var evt) && evt.GetString() == "ERROR")
            {
                var message = response.TryGetProperty("data", out var data) && data.TryGetProperty("message", out var error)
                    ? error.GetString() : "Unknown error";
                throw new IOException("Discord: " + message);
            }
            var sent = JsonSerializer.SerializeToElement(activity);
            ConfirmedButtonCount = sent.ValueKind == JsonValueKind.Object && sent.TryGetProperty("buttons", out var buttons) ? buttons.GetArrayLength() : 0;
            LastAcknowledgedActivity = response.TryGetProperty("data", out var acknowledged) ? acknowledged.Clone() : null;
        }
        finally { pending.TryRemove(nonce, out _); }
    }

    private async Task ReadLoopAsync(NamedPipeClientStream target, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var frame = await ReadFrameAsync(target, token);
                if (frame.Opcode == 2) throw new IOException("Discord closed the connection.");
                if (frame.Opcode == 3)
                {
                    await writes.WaitAsync(token);
                    try { await WriteFrameAsync(target, 4, frame.Body, token); }
                    finally { writes.Release(); }
                    continue;
                }
                if (frame.Opcode != 1) continue;
                using var json = JsonDocument.Parse(frame.Body);
                if (json.RootElement.TryGetProperty("nonce", out var nonce) && nonce.ValueKind == JsonValueKind.String &&
                    pending.TryGetValue(nonce.GetString()!, out var completion))
                    completion.TrySetResult(json.RootElement.Clone());
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            if (!token.IsCancellationRequested)
            {
                LastError = ex.Message;
                AppLog.Write("Discord connection lost. Waiting to reconnect.");
            }
        }
        finally
        {
            target.Dispose();
            if (ReferenceEquals(pipe, target))
            {
                pipe = null;
                foreach (var request in pending.Values) request.TrySetException(new IOException("The Discord connection is closed."));
            }
        }
    }

    public async Task DisconnectAsync()
    {
        await lifecycle.WaitAsync();
        try { DisconnectCore(); }
        finally { lifecycle.Release(); }
    }

    private void DisconnectCore()
    {
        ConfirmedButtonCount = 0;
        LastAcknowledgedActivity = null;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        pipe?.Dispose();
        pipe = null;
        Username = null;
        foreach (var request in pending.Values) request.TrySetException(new IOException("The Discord connection is closed."));
        pending.Clear();
    }

    public static async Task WriteFrameAsync(Stream stream, int opcode, byte[] body, CancellationToken token)
    {
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), body.Length);
        body.CopyTo(frame, 8);
        await stream.WriteAsync(frame, token);
        await stream.FlushAsync(token);
    }

    public static async Task<(int Opcode, byte[] Body)> ReadFrameAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, token);
        var opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        if (length < 0 || length > 1_048_576) throw new IOException("Invalid Discord packet size.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, token);
        return (opcode, body);
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
