using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace HomeAssistantControl;

/// <summary>Zustand einer Entität (aus subscribe_entities).</summary>
public sealed class EntityState
{
    public string State = "";
    public JsonObject Attributes = new();
    public string Attr(string key) => Attributes[key] is JsonValue v ? v.ToString() : "";
}

/// <summary>
/// Verbindung zu Home Assistant über die WebSocket-API (/api/websocket) mit einem langlebigen Zugriffstoken.
/// Verbindet sich bei Abbruch selbst neu (5 s, dann bis 60 s Abstand) und abonniert nur die Entitäten,
/// die gerade auf Tasten liegen (subscribe_entities).
/// </summary>
public sealed class HaClient : IDisposable
{
    readonly Uri _ws;
    readonly string _token;
    readonly CancellationTokenSource _stop = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    readonly SemaphoreSlim _send = new(1, 1);
    ClientWebSocket? _sock;
    int _id;
    int? _subId;
    HashSet<string> _wanted = new(StringComparer.Ordinal), _subscribed = new(StringComparer.Ordinal);

    public readonly ConcurrentDictionary<string, EntityState> States = new();
    public bool Connected { get; private set; }
    /// <summary>Letzter Fehler (z. B. „Token ungültig“), für die Einstellungsseite.</summary>
    public string? Error { get; private set; }
    public event Action? ConnectionChanged;
    public event Action<string>? StateChanged;
    public readonly Uri Base;

    public HaClient(string url, string token)
    {
        Base = NormalizeUrl(url) ?? throw new ArgumentException("Ungültige Adresse");
        _ws = new Uri((Base.Scheme == "https" ? "wss://" : "ws://") + Base.Authority + Base.AbsolutePath.TrimEnd('/') + "/api/websocket");
        _token = token;
        _ = Task.Run(Loop);
    }

    /// <summary>„redtaurus.at“, „http://ha.local:8123/“ … → Basisadresse; null wenn unbrauchbar.</summary>
    public static Uri? NormalizeUrl(string url)
    {
        url = url.Trim();
        if (url.Length == 0) return null;
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        return new Uri(u.GetLeftPart(UriPartial.Authority) + u.AbsolutePath.TrimEnd('/') + "/");
    }

    async Task Loop()
    {
        int delay = 5;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await Run();
                delay = 5;
            }
            catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
            {
                if (_stop.IsCancellationRequested) break;
                Log.Warn("Home Assistant: " + e.Message);
            }
            SetConnected(false);
            foreach (var p in _pending.Values) p.TrySetCanceled();
            _pending.Clear();
            try { await Task.Delay(TimeSpan.FromSeconds(delay), _stop.Token); } catch (OperationCanceledException) { break; }
            delay = Math.Min(60, delay * 2);
        }
    }

    async Task Run()
    {
        using var sock = new ClientWebSocket();
        sock.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            await sock.ConnectAsync(_ws, cts.Token);
        }
        _sock = sock;
        // Anmeldung: auth_required → auth → auth_ok / auth_invalid
        var hello = await Receive(sock);
        if ((string?)hello?["type"] != "auth_required") throw new InvalidOperationException("Unerwartete Antwort von Home Assistant");
        await Send(new JsonObject { ["type"] = "auth", ["access_token"] = _token });
        var auth = await Receive(sock);
        if ((string?)auth?["type"] != "auth_ok")
        {
            Error = "Token ungültig oder abgelaufen";
            Log.Error("Home Assistant: Anmeldung abgelehnt");
            throw new InvalidOperationException(Error);
        }
        Error = null;
        _id = 0; _subId = null; _subscribed = new(StringComparer.Ordinal);
        SetConnected(true);
        Log.Info($"Mit Home Assistant verbunden ({Base.Host}, Version {(string?)auth?["ha_version"]})");
        _ = Task.Run(Resubscribe);
        while (sock.State == WebSocketState.Open && !_stop.IsCancellationRequested)
        {
            var m = await Receive(sock);
            if (m == null) break;
            Dispatch(m);
        }
    }

    void Dispatch(JsonObject m)
    {
        var type = (string?)m["type"];
        int id = m["id"] is JsonValue iv && iv.TryGetValue<int>(out var i) ? i : -1;
        if (type == "result" && _pending.TryRemove(id, out var tcs)) { tcs.TrySetResult(m); return; }
        if (type == "event" && id == _subId && m["event"] is JsonObject ev) ApplyEntities(ev);
    }

    /// <summary>Komprimiertes Format von subscribe_entities: a = neu, c = Änderungen (+/-), r = entfernt.</summary>
    void ApplyEntities(JsonObject ev)
    {
        if (ev["a"] is JsonObject add)
            foreach (var (eid, v) in add)
            {
                var st = new EntityState { State = (string?)v?["s"] ?? "", Attributes = (v?["a"] as JsonObject)?.DeepClone() as JsonObject ?? new() };
                States[eid] = st;
                StateChanged?.Invoke(eid);
            }
        if (ev["c"] is JsonObject chg)
            foreach (var (eid, v) in chg)
            {
                var st = States.GetOrAdd(eid, _ => new EntityState());
                if (v?["+"] is JsonObject plus)
                {
                    if (plus["s"] is JsonValue s) st.State = s.ToString();
                    if (plus["a"] is JsonObject a) foreach (var (k, val) in a) st.Attributes[k] = val?.DeepClone();
                }
                if (v?["-"]?["a"] is JsonArray minus) foreach (var k in minus) if ((string?)k is { } key) st.Attributes.Remove(key);
                StateChanged?.Invoke(eid);
            }
        if (ev["r"] is JsonArray rem)
            foreach (var r in rem) if ((string?)r is { } eid) { States.TryRemove(eid, out _); StateChanged?.Invoke(eid); }
    }

    void SetConnected(bool c)
    {
        if (Connected == c) return;
        Connected = c;
        ConnectionChanged?.Invoke();
    }

    /// <summary>Diese Entitäten beobachten (die übrigen nicht mehr).</summary>
    public void Watch(IEnumerable<string> entities)
    {
        lock (_pending) _wanted = new HashSet<string>(entities.Where(e => e.Contains('.')), StringComparer.Ordinal);
        _ = Task.Run(Resubscribe);
    }

    readonly SemaphoreSlim _subLock = new(1, 1);

    async Task Resubscribe()
    {
        await _subLock.WaitAsync();
        try
        {
            HashSet<string> want;
            lock (_pending) want = new HashSet<string>(_wanted);
            if (!Connected || want.SetEquals(_subscribed) && _subId != null) return;
            if (_subId is { } old)
            {
                _subId = null;
                try { await Command(new JsonObject { ["type"] = "unsubscribe_events", ["subscription"] = old }); } catch (Exception) { }
            }
            _subscribed = want;
            if (want.Count == 0) return;
            var msg = new JsonObject { ["type"] = "subscribe_entities", ["entity_ids"] = new JsonArray(want.Select(e => (JsonNode)e).ToArray()) };
            var r = await Command(msg, register: id => _subId = id);
            if (r?["success"]?.GetValue<bool>() != true) Log.Warn("Abonnieren fehlgeschlagen: " + r?["error"]?["message"]);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Warn("Abonnieren: " + e.Message); }
        finally { _subLock.Release(); }
    }

    /// <summary>Befehl senden und auf das Ergebnis warten (15 s).</summary>
    public async Task<JsonObject?> Command(JsonObject msg, Action<int>? register = null)
    {
        if (!Connected) throw new InvalidOperationException("not connected");
        int id = Interlocked.Increment(ref _id);
        msg["id"] = id;
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        register?.Invoke(id);
        await Send(msg);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(15000, _stop.Token));
        if (done != tcs.Task) { _pending.TryRemove(id, out _); throw new TimeoutException("Home Assistant antwortet nicht"); }
        return await tcs.Task;
    }

    /// <summary>Ergebnis eines Befehls oder null, wenn er nicht geklappt hat.</summary>
    public async Task<JsonNode?> Result(JsonObject msg)
    {
        var r = await Command(msg);
        if (r?["success"]?.GetValue<bool>() == true) return r["result"];
        Log.Warn($"{msg["type"]}: {r?["error"]?["message"]}");
        return null;
    }

    public Task<JsonObject?> CallService(string domain, string service, JsonObject? data, JsonObject? target)
    {
        var m = new JsonObject { ["type"] = "call_service", ["domain"] = domain, ["service"] = service };
        if (data != null) m["service_data"] = data;
        if (target != null) m["target"] = target;
        return Command(m);
    }

    async Task Send(JsonObject m)
    {
        var s = _sock ?? throw new InvalidOperationException("not connected");
        await _send.WaitAsync();
        try { await s.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, _stop.Token); }
        finally { _send.Release(); }
    }

    static async Task<JsonObject?> Receive(ClientWebSocket s)
    {
        var buf = new byte[1 << 16];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await s.ReceiveAsync(buf, CancellationToken.None);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
        } while (!r.EndOfMessage);
        return JsonNode.Parse(ms.ToArray()) as JsonObject;
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _sock?.Abort(); } catch (Exception) { }
    }
}
