using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace Divi;

public enum DiscordLink { Off, NeedsId, NoDiscord, Connecting, Asking, On, Refused }

/// <summary>
/// Tells who joins and leaves the Discord call you are in, over the connection the Discord app
/// offers to other apps on the same PC. Discord only allows this for an app registered by the
/// user, so it needs that app's ID. The access it gives is kept in memory only.
/// </summary>
public sealed class DiscordVoice
{
    /// <summary>Has to be entered on Discord's page exactly like this. Nothing is ever opened there.</summary>
    public const string Redirect = "http://127.0.0.1";
    private const int MaxFrame = 4 * 1024 * 1024;

    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Settings _settings;
    private readonly Dispatcher _ui;
    private readonly string _pipeName;
    private readonly Func<string, string, string, Task<string>> _exchange;
    private CancellationTokenSource? _run;

    public DiscordLink State { get; private set; }
    public event Action? StateChanged;
    /// <summary>Who, and whether they joined (true) or left (false).</summary>
    public event Action<string, bool>? Moved;

    /// <param name="exchange">Turns Discord's code into access. Tests replace this and the pipe.</param>
    public DiscordVoice(Settings settings, Dispatcher ui, string pipeName = "discord-ipc-0", Func<string, string, string, Task<string>>? exchange = null)
    {
        (_settings, _ui, _pipeName, _exchange) = (settings, ui, pipeName, exchange ?? Exchange);
        settings.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(Settings.Discord) or nameof(Settings.DiscordAppId)) Restart(false); };
    }

    /// <param name="ask">Discord may show its permission window. Without it, only an earlier yes counts.</param>
    public void Restart(bool ask)
    {
        _run?.Cancel();
        _run = null;
        if (!_settings.Discord) { Set(DiscordLink.Off); return; }
        if (_settings.DiscordAppId == "") { Set(DiscordLink.NeedsId); return; }
        _run = new();
        Set(DiscordLink.Connecting);
        string id = _settings.DiscordAppId;
        var stop = _run.Token;
        _ = Task.Run(() => Run(id, ask, stop));
    }

    public void Stop() => _run?.Cancel();

    private void Set(DiscordLink state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke();
    }

    /// <summary>From the background, and only while this run is still the current one.</summary>
    private void Tell(CancellationToken stop, Action action) => _ui.BeginInvoke(() => { if (!stop.IsCancellationRequested) action(); });

    private async Task Run(string id, bool ask, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(500, stop);
                using var talk = new Talk(pipe, stop);
                await Follow(talk, id, ask, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (RefusedException)
            {
                // Asking again by itself would only annoy.
                Tell(stop, () => Set(DiscordLink.Refused));
                return;
            }
            catch (Exception) { /* Discord isn't open, was closed, or restarts for an update. */ }

            ask = false;
            Tell(stop, () => Set(DiscordLink.NoDiscord));
            try { await Task.Delay(10_000, stop); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Follow(Talk talk, string id, bool ask, CancellationToken stop)
    {
        await talk.Greet(id);

        if (ask) Tell(stop, () => Set(DiscordLink.Asking));
        string proof = Plain(RandomNumberGenerator.GetBytes(48));
        var agreed = await talk.Ask("AUTHORIZE", new()
        {
            ["client_id"] = id, ["scope"] = "rpc rpc.voice.read", ["prompt"] = ask ? "consent" : "none",
            ["code_challenge"] = Plain(SHA256.HashData(Encoding.ASCII.GetBytes(proof))), ["code_challenge_method"] = "S256",
        }, patience: ask ? 300 : 20);
        string access = await _exchange(id, (string?)agreed?["code"] ?? throw new RefusedException(), proof);
        var me = await talk.Ask("AUTHENTICATE", new() { ["access_token"] = access });
        string? myself = (string?)me?["user"]?["id"];

        string? channel = null;
        var here = new Dictionary<string, string>();
        await talk.Ask("SUBSCRIBE", [], "VOICE_CHANNEL_SELECT");
        await Enter();
        Tell(stop, () => Set(DiscordLink.On));

        await foreach (var (name, data) in talk.Events(stop))
        {
            if (name == "VOICE_CHANNEL_SELECT")
            {
                if ((string?)data?["channel_id"] != channel) await Enter();
                continue;
            }
            var (person, who) = Person(data);
            if (person is null || person == myself) continue;
            if (name == "VOICE_STATE_CREATE" && here.TryAdd(person, who)) Tell(stop, () => Moved?.Invoke(who, true));
            else if (name == "VOICE_STATE_DELETE" && here.Remove(person, out var known)) Tell(stop, () => Moved?.Invoke(known, false));
        }

        // Follows you into another call. People who are already there didn't just join.
        async Task Enter()
        {
            if (channel is not null)
                foreach (string name in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_DELETE" })
                    await talk.Ask("UNSUBSCRIBE", new() { ["channel_id"] = channel }, name);
            here.Clear();
            var call = await talk.Ask("GET_SELECTED_VOICE_CHANNEL", []);
            channel = (string?)call?["id"];
            if (channel is null) return;
            foreach (var state in call?["voice_states"] as JsonArray ?? [])
                if (Person(state) is ({ } person, var who)) here[person] = who;
            foreach (string name in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_DELETE" })
                await talk.Ask("SUBSCRIBE", new() { ["channel_id"] = channel }, name);
        }
    }

    private static (string? Id, string Name) Person(JsonNode? state)
    {
        string? nick = (string?)state?["nick"], user = (string?)state?["user"]?["username"];
        return ((string?)state?["user"]?["id"], !string.IsNullOrWhiteSpace(nick) ? nick : user ?? "Someone");
    }

    /// <summary>Uses a one-time proof instead of the app's secret, so the user never has to copy a secret.</summary>
    private static async Task<string> Exchange(string id, string code, string proof)
    {
        using var answer = await Web.PostAsync("https://discord.com/api/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = id, ["code"] = code, ["redirect_uri"] = Redirect, ["code_verifier"] = proof,
        }));
        if ((int)answer.StatusCode is >= 400 and < 500) throw new RefusedException();
        answer.EnsureSuccessStatusCode();
        return (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync())?["access_token"] ?? throw new RefusedException();
    }

    private static string Plain(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class RefusedException : Exception;

    /// <summary>Discord's message format: a kind and a length, four bytes each, then JSON.</summary>
    private sealed class Talk(Stream pipe, CancellationToken stop) : IDisposable
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _waiting = [];
        private readonly System.Threading.Channels.Channel<(string, JsonNode?)> _events = System.Threading.Channels.Channel.CreateUnbounded<(string, JsonNode?)>();
        private readonly SemaphoreSlim _writing = new(1);
        private readonly TaskCompletionSource<JsonNode?> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IAsyncEnumerable<(string Name, JsonNode? Data)> Events(CancellationToken end) => _events.Reader.ReadAllAsync(end);

        public async Task Greet(string id)
        {
            _ = Listen();
            await Send(0, new JsonObject { ["v"] = 1, ["client_id"] = id });
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), stop);
        }

        public async Task<JsonNode?> Ask(string command, JsonObject args, string? about = null, int patience = 15)
        {
            string ticket = Guid.NewGuid().ToString();
            var answer = _waiting[ticket] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var question = new JsonObject { ["cmd"] = command, ["nonce"] = ticket, ["args"] = args };
            if (about is not null) question["evt"] = about;
            await Send(1, question);
            try { return await answer.Task.WaitAsync(TimeSpan.FromSeconds(patience), stop); }
            catch (TimeoutException) when (command == "AUTHORIZE") { throw new RefusedException(); }
            finally { _waiting.TryRemove(ticket, out _); }
        }

        private async Task Send(int kind, JsonNode message)
        {
            byte[] text = Encoding.UTF8.GetBytes(message.ToJsonString());
            byte[] frame = [.. BitConverter.GetBytes(kind), .. BitConverter.GetBytes(text.Length), .. text];
            await _writing.WaitAsync(stop);
            try { await pipe.WriteAsync(frame, stop); }
            finally { _writing.Release(); }
        }

        private async Task Listen()
        {
            Exception ended = new IOException("Discord closed the connection.");
            try
            {
                var head = new byte[8];
                while (true)
                {
                    await pipe.ReadExactlyAsync(head, stop);
                    int kind = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
                    if (length is < 0 or > MaxFrame) throw new InvalidDataException();
                    var body = new byte[length];
                    await pipe.ReadExactlyAsync(body, stop);
                    var message = length == 0 ? null : JsonNode.Parse(body);
                    if (kind == 3) await Send(4, message ?? new JsonObject());
                    // Discord hangs up with a reason when it doesn't know the ID.
                    if (kind == 2) throw (int?)message?["code"] == 4000 ? new RefusedException() : new IOException();
                    if (kind == 1 && message is not null) Sort(message);
                }
            }
            catch (Exception e) when (e is not RefusedException) { if (e is InvalidDataException or JsonException) ended = e; }
            catch (RefusedException e) { ended = e; }
            _ready.TrySetException(ended);
            foreach (var one in _waiting.Values) one.TrySetException(ended);
            _events.Writer.TryComplete(ended);
        }

        private void Sort(JsonNode message)
        {
            string? about = (string?)message["evt"], ticket = (string?)message["nonce"];
            if (ticket is not null && _waiting.TryRemove(ticket, out var answer))
            {
                if (about == "ERROR") answer.TrySetException(new RefusedException());
                else answer.TrySetResult(message["data"]);
            }
            else if (about == "READY") _ready.TrySetResult(null);
            else if (about is not null && (string?)message["cmd"] == "DISPATCH") _events.Writer.TryWrite((about, message["data"]));
        }

        public void Dispose() => pipe.Dispose();
    }
}
