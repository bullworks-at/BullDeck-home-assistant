using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

// Windows-APIs (DPAPI) – das Plugin läuft nur unter Windows.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace HomeAssistantControl;

/// <summary>
/// Home Assistant Control: Tasten aus deinen Home-Assistant-Dashboards (Dashboard → Ansicht → Bereich → Element).
/// Die Taste bleibt mit der Karte verbunden: Name, Icon und Aktion werden beim Start von BullDeck abgeglichen.
/// Start: HomeAssistantControl.exe -port P -pluginUUID U -registerEvent registerPlugin -info {...}
/// </summary>
public static class HaPlugin
{
    public const string ActionUuid = "com.github.bullworks-at.homeassistantcontrol.entity";

    sealed class Ctx
    {
        public JsonObject Settings = new();
        public string Title = "", TitleColor = "#FFFFFF";
        public string? Image;
        public bool Deleted;
        public string Action = ActionUuid;
    }

    static readonly Dictionary<string, Ctx> Contexts = new();
    static readonly object Lock = new();
    static ClientWebSocket? _ws;
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static HaClient? _ha;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static string _dataDir = "";
    /// <summary>Icons, die eine Entität selbst angibt (Attribut „icon“): Name → SVG-Pfad.</summary>
    static readonly Dictionary<string, string?> LiveIcons = new();
    static bool _refreshed;

    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("Nur unter Windows."); return 1; }
        _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bullworks-at", "HomeAssistantControl");
        Log.ToFile(Path.Combine(_dataDir, "home-assistant-control.log"));
        string Arg(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"{n} fehlt"); }
        var port = int.Parse(Arg("-port"));
        var uuid = Arg("-pluginUUID");
        var reg = Arg("-registerEvent");

        if (Connection.Load(_dataDir) is { } c) StartClient(c.Url, c.Token);

        _ws = new ClientWebSocket();
        _ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), default).GetAwaiter().GetResult();
        Send(new JsonObject { ["event"] = reg, ["uuid"] = uuid });
        Log.Info("Home-Assistant-Control-Plugin verbunden");

        var buf = new byte[1 << 16];
        while (_ws.State == WebSocketState.Open)
        {
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            try
            {
                do { r = _ws.ReceiveAsync(buf, default).GetAwaiter().GetResult(); ms.Write(buf, 0, r.Count); }
                while (!r.EndOfMessage && r.MessageType != WebSocketMessageType.Close);
            }
            catch (WebSocketException) { break; }
            if (r.MessageType == WebSocketMessageType.Close) break;
            try { Handle(JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray()))!.AsObject()); }
            catch (Exception e) { Log.Error("Nachricht: " + e.Message); }
        }
        _ha?.Dispose();
        return 0;
    }

    static void StartClient(string url, string token)
    {
        _ha?.Dispose();
        _refreshed = false;
        try
        {
            var ha = new HaClient(url, token);
            ha.ConnectionChanged += () =>
            {
                UpdateAll();
                if (ha.Connected) _ = Task.Run(RefreshAll);
            };
            ha.StateChanged += eid => { foreach (var c in ContextsFor(eid)) UpdateKey(c); };
            _ha = ha;
        }
        catch (ArgumentException e) { Log.Error("Home Assistant: " + e.Message); _ha = null; }
        UpdateAll();
    }

    static void Send(JsonObject m)
    {
        var ws = _ws;
        if (ws?.State != WebSocketState.Open) return;
        SendLock.Wait();
        try { ws.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, default).GetAwaiter().GetResult(); }
        catch (Exception) { }
        finally { SendLock.Release(); }
    }

    static void Handle(JsonObject m)
    {
        var ev = (string?)m["event"]; var ctx = (string?)m["context"]; var action = (string?)m["action"];
        var settings = m["payload"]?["settings"] as JsonObject;
        switch (ev)
        {
            case "willAppear":
                if (action != ActionUuid) return;
                lock (Lock) Contexts[ctx!] = new Ctx { Settings = (JsonObject?)settings?.DeepClone() ?? new JsonObject(), Action = action };
                Rewatch();
                UpdateKey(ctx!);
                // neu hinzugekommene Taste: einmal mit dem Dashboard abgleichen
                if (_ha?.Connected == true && _refreshed) _ = Task.Run(() => Refresh([ctx!]));
                break;
            case "willDisappear":
                lock (Lock) Contexts.Remove(ctx!);
                Rewatch();
                break;
            case "didReceiveSettings":
                lock (Lock) if (Contexts.TryGetValue(ctx!, out var c)) c.Settings = (JsonObject?)settings?.DeepClone() ?? new JsonObject();
                Rewatch();
                UpdateKey(ctx!);
                break;
            case "titleParametersDidChange":
                lock (Lock)
                    if (Contexts.TryGetValue(ctx!, out var tc))
                    {
                        tc.Title = (string?)m["payload"]?["title"] ?? "";
                        tc.TitleColor = (string?)m["payload"]?["titleParameters"]?["titleColor"] ?? "#FFFFFF";
                    }
                UpdateKey(ctx!);
                break;
            case "keyDown":
                lock (Lock) if (settings != null && Contexts.TryGetValue(ctx!, out var kc)) kc.Settings = (JsonObject)settings.DeepClone();
                _ = Task.Run(() => Press(ctx!));
                break;
            case "sendToPlugin":
                if (m["payload"] is JsonObject p) _ = Task.Run(() => FromInspector(ctx!, action ?? ActionUuid, p));
                break;
        }
    }

    // ---------------------------------------------------------------- Taste anzeigen

    static string S(JsonObject s, string k) => s[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : "";

    static IEnumerable<string> ContextsFor(string entity)
    {
        lock (Lock) return Contexts.Where(c => S(c.Value.Settings, "entity") == entity).Select(c => c.Key).ToList();
    }

    static void Rewatch()
    {
        List<string> ents;
        lock (Lock) ents = Contexts.Values.Select(c => S(c.Settings, "entity")).Where(e => e.Length > 0).Distinct().ToList();
        _ha?.Watch(ents);
    }

    static void UpdateAll()
    {
        List<string> all;
        lock (Lock) all = Contexts.Keys.ToList();
        foreach (var c in all) UpdateKey(c);
    }

    static void UpdateKey(string ctx)
    {
        JsonObject s; string title, color; bool deleted;
        lock (Lock)
        {
            if (!Contexts.TryGetValue(ctx, out var c)) return;
            s = c.Settings; title = c.Title; color = c.TitleColor; deleted = c.Deleted;
        }
        var view = ViewFor(s, title, deleted);
        var img = KeyImages.DataUrl(view, color);
        lock (Lock) { if (!Contexts.TryGetValue(ctx, out var c) || c.Image == img) return; c.Image = img; }
        Send(new JsonObject { ["event"] = "setImage", ["context"] = ctx, ["payload"] = new JsonObject { ["image"] = img, ["target"] = 0 } });
    }

    /// <summary>Aussehen einer Taste aus ihren Einstellungen und dem aktuellen Zustand.</summary>
    static KeyView ViewFor(JsonObject s, string title, bool deleted)
    {
        var entity = S(s, "entity");
        EntityState? st = null;
        if (entity.Length > 0) _ha?.States.TryGetValue(entity, out st);
        bool isValue = entity.Length > 0 && States.IsValue(entity);
        // Name: Anzeigetext aus BullDeck > Name der Karte > Name der Entität
        var caption = title.Length > 0 ? title : S(s, "name") is { Length: > 0 } n ? n : st?.Attr("friendly_name") is { Length: > 0 } fn ? fn : entity;
        if (entity.Length == 0 && S(s, "element").Length == 0)
            return new KeyView(false, Icons.Builtin("help-circle-outline")!, KeyImages.Muted, title.Length > 0 ? title : "wählen …");
        var icon = IconPath(s, entity, st);
        if (deleted) return new KeyView(isValue, icon, KeyImages.Off, caption, Status: "deleted");
        if (_ha == null || !_ha.Connected) return new KeyView(isValue, icon, KeyImages.Off, caption, Status: "not connected");
        if (isValue)
        {
            var (val, unit) = st != null ? States.Value(st) : ("–", "");
            if (st != null && States.IsUnavailable(st.State)) (val, unit) = ("–", "");
            return new KeyView(true, icon, KeyImages.Muted, caption, val, unit);
        }
        var iconColor = st == null || States.IsUnavailable(st.State) ? KeyImages.Grey : States.IsOn(st.State) ? States.OnColor(entity, st) : KeyImages.Off;
        return new KeyView(false, icon, iconColor, caption);
    }

    static string IconPath(JsonObject s, string entity, EntityState? st)
    {
        // gespeichertes Icon der Karte
        if (S(s, "iconPath") is { Length: > 0 } p) return p;
        // Icon der Entität selbst (z. B. Vorlagen-Sensoren)
        if (st?.Attr("icon") is { Length: > 0 } own && Icons.MdiName(own) is { } name)
        {
            if (Icons.Builtin(name) is { } b) return b;
            lock (LiveIcons)
                if (LiveIcons.TryGetValue(name, out var cached)) { if (cached != null) return cached; }
                else
                {
                    LiveIcons[name] = null;
                    var ha = _ha;
                    if (ha != null)
                        _ = Task.Run(async () =>
                        {
                            var path = await Icons.FromHomeAssistant(Http, ha.Base, own);
                            lock (LiveIcons) LiveIcons[name] = path;
                            if (path != null) foreach (var c in ContextsFor(entity)) UpdateKey(c);
                        });
                }
        }
        return Icons.Builtin(Icons.DefaultFor(entity, st)) ?? Icons.Builtin("help-circle-outline")!;
    }

    // ---------------------------------------------------------------- Drücken

    static async Task Press(string ctx)
    {
        JsonObject s;
        lock (Lock) { if (!Contexts.TryGetValue(ctx, out var c)) return; s = c.Settings; }
        var ha = _ha;
        if (ha == null || !ha.Connected) { Alert(ctx); return; }
        try
        {
            var (domain, service, data, target) = ActionFor(S(s, "entity"), s["tap"] as JsonObject);
            if (domain == null) return;   // Anzeige ohne Aktion
            var r = await ha.CallService(domain, service!, data, target);
            if (r?["success"]?.GetValue<bool>() != true) { Log.Warn($"{domain}.{service}: {r?["error"]?["message"]}"); Alert(ctx); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Error("Aktion: " + e.Message); Alert(ctx); }
    }

    static void Alert(string ctx) => Send(new JsonObject { ["event"] = "showAlert", ["context"] = ctx });

    /// <summary>
    /// Aktion wie im Dashboard: „perform-action“ der Karte (z. B. Automation starten), sonst Umschalten
    /// bzw. das Passende für den Gerätetyp. Sensoren haben keine Aktion.
    /// </summary>
    public static (string? Domain, string? Service, JsonObject? Data, JsonObject? Target) ActionFor(string entity, JsonObject? tap)
    {
        var kind = (string?)tap?["action"] ?? "";
        if (kind is "perform-action" or "call-service")
        {
            var full = (string?)tap!["perform_action"] ?? (string?)tap["service"] ?? "";
            var dot = full.IndexOf('.');
            if (dot <= 0) return (null, null, null, null);
            var data = (tap["data"] ?? tap["service_data"])?.DeepClone() as JsonObject;
            var target = tap["target"]?.DeepClone() as JsonObject;
            return (full[..dot], full[(dot + 1)..], data, target);
        }
        if (kind is "none" or "navigate" or "url" or "assist") return (null, null, null, null);
        if (entity.Length == 0) return (null, null, null, null);
        var t = new JsonObject { ["entity_id"] = entity };
        return entity.Split('.')[0] switch
        {
            "light" or "switch" or "fan" or "input_boolean" or "cover" or "media_player" or "climate" or "humidifier" or "siren" or "valve" or "water_heater" or "group" => ("homeassistant", "toggle", null, t),
            "lock" => ("lock", _ha?.States.TryGetValue(entity, out var st) == true && st.State == "locked" ? "unlock" : "lock", null, t),
            "script" => ("script", "turn_on", null, t),
            "scene" => ("scene", "turn_on", null, t),
            "automation" => ("automation", "trigger", null, t),
            "button" => ("button", "press", null, t),
            "input_button" => ("input_button", "press", null, t),
            _ => (null, null, null, null),
        };
    }

    // ---------------------------------------------------------------- Abgleich mit dem Dashboard

    static async Task RefreshAll()
    {
        List<string> all;
        lock (Lock) all = Contexts.Keys.ToList();
        await Refresh(all);
        _refreshed = true;
    }

    /// <summary>Tasten mit ihren Karten abgleichen: geänderte Namen, Icons und Aktionen übernehmen, gelöschte markieren.</summary>
    static async Task Refresh(List<string> contexts)
    {
        var ha = _ha;
        if (ha == null || !ha.Connected) return;
        var dashboards = new Dictionary<string, List<View>?>();
        foreach (var ctx in contexts)
        {
            JsonObject s;
            lock (Lock) { if (!Contexts.TryGetValue(ctx, out var c)) continue; s = (JsonObject)c.Settings.DeepClone(); }
            if (S(s, "element").Length == 0) continue;
            var dash = S(s, "dashboard");
            if (!dashboards.TryGetValue(dash, out var views))
                dashboards[dash] = views = await LoadViews(ha, dash);
            if (views == null) continue;   // Dashboard nicht lesbar: Taste unverändert lassen
            var found = Dashboards.Find(views, S(s, "view"), S(s, "element"), S(s, "entity"));
            bool deleted = found == null;
            lock (Lock) if (Contexts.TryGetValue(ctx, out var c)) c.Deleted = deleted;
            if (found is { } f)
            {
                var updated = await SettingsFor(ha, s, dash, f.ViewKey, views.First(v => v.Key == f.ViewKey).Title, f.Element);
                if (!JsonNode.DeepEquals(updated, s))
                {
                    Log.Info($"Taste aktualisiert: {S(updated, "entity")} ({S(updated, "name")})");
                    SaveSettings(ctx, updated);
                }
            }
            else Log.Warn($"Karte nicht mehr im Dashboard: {S(s, "entity")} ({S(s, "name")})");
            UpdateKey(ctx);
        }
        Rewatch();
    }

    static async Task<List<View>?> LoadViews(HaClient ha, string dashboard)
    {
        var msg = new JsonObject { ["type"] = "lovelace/config" };
        if (dashboard.Length > 0) msg["url_path"] = dashboard;
        try { return Dashboards.Parse(await ha.Result(msg) as JsonObject); }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Warn($"Dashboard {dashboard}: {e.Message}"); return null; }
    }

    /// <summary>Einstellungen einer Taste aus einem Element (Icon wird erst hier geholt und gespeichert).</summary>
    static async Task<JsonObject> SettingsFor(HaClient ha, JsonObject old, string dashboard, string viewKey, string viewTitle, Element e)
    {
        var s = (JsonObject)old.DeepClone();
        s["dashboard"] = dashboard;
        s["view"] = viewKey;
        s["viewTitle"] = viewTitle;
        s["area"] = e.Area;
        s["element"] = e.Id;
        s["entity"] = e.Entity;
        s["name"] = e.Name;
        if (e.TapAction != null) s["tap"] = e.TapAction.DeepClone(); else s.Remove("tap");
        // Icon: aus der Karte, sonst aus der Entitäten-Registrierung; Pfad nur neu holen, wenn sich das Icon geändert hat
        var icon = e.Icon;
        if (icon.Length == 0 && e.Entity.Length > 0)
        {
            try
            {
                var reg = await ha.Result(new JsonObject { ["type"] = "config/entity_registry/get", ["entity_id"] = e.Entity });
                icon = (string?)reg?["icon"] ?? (string?)reg?["original_icon"] ?? "";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log.Warn("Registrierung: " + ex.Message); }
        }
        if (icon != S(old, "icon") || (icon.Length > 0 && S(old, "iconPath").Length == 0))
        {
            s["icon"] = icon;
            var path = icon.Length > 0 ? await Icons.FromHomeAssistant(Http, ha.Base, icon) : null;
            if (path != null) s["iconPath"] = path; else s.Remove("iconPath");
        }
        return s;
    }

    static void SaveSettings(string ctx, JsonObject s)
    {
        lock (Lock) if (Contexts.TryGetValue(ctx, out var c)) c.Settings = (JsonObject)s.DeepClone();
        Send(new JsonObject { ["event"] = "setSettings", ["context"] = ctx, ["payload"] = s.DeepClone() });
        Send(new JsonObject { ["event"] = "sendToPropertyInspector", ["context"] = ctx, ["action"] = ActionUuid, ["payload"] = new JsonObject { ["settings"] = s.DeepClone() } });
    }

    // ---------------------------------------------------------------- Einstellungsseite

    static void Reply(string ctx, string action, JsonObject payload) =>
        Send(new JsonObject { ["event"] = "sendToPropertyInspector", ["context"] = ctx, ["action"] = action, ["payload"] = payload });

    static JsonObject Status()
    {
        var c = Connection.Load(_dataDir);
        return new JsonObject
        {
            ["status"] = new JsonObject
            {
                ["url"] = c?.Url ?? "", ["hasToken"] = c != null,
                ["connected"] = _ha?.Connected == true, ["error"] = _ha?.Error,
            }
        };
    }

    static async Task FromInspector(string ctx, string action, JsonObject p)
    {
        var cmd = (string?)p["cmd"];
        try
        {
            switch (cmd)
            {
                case "status":
                    Reply(ctx, action, Status());
                    break;
                case "connect":
                {
                    var url = ((string?)p["url"] ?? "").Trim();
                    var token = ((string?)p["token"] ?? "").Trim();
                    if (token.Length == 0 && Connection.Load(_dataDir) is { } old) token = old.Token;   // nur Adresse geändert
                    if (HaClient.NormalizeUrl(url) == null || token.Length == 0) { Reply(ctx, action, new JsonObject { ["error"] = "Adresse und Token angeben" }); break; }
                    Connection.Save(_dataDir, url, token);
                    StartClient(url, token);
                    Rewatch();
                    // kurz warten, damit die Seite gleich das Ergebnis sieht
                    for (int i = 0; i < 30 && _ha is { Connected: false, Error: null }; i++) await Task.Delay(200);
                    Reply(ctx, action, Status());
                    break;
                }
                case "dashboards":
                {
                    var ha = _ha;
                    if (ha is not { Connected: true }) { Reply(ctx, action, new JsonObject { ["error"] = "not connected" }); break; }
                    var list = new JsonArray { new JsonObject { ["id"] = "", ["title"] = "Übersicht (Standard)" } };
                    if (await ha.Result(new JsonObject { ["type"] = "lovelace/dashboards/list" }) is JsonArray arr)
                        foreach (var d in arr)
                            if ((string?)d?["url_path"] is { } up)
                                list.Add(new JsonObject { ["id"] = up, ["title"] = (string?)d?["title"] ?? up });
                    Reply(ctx, action, new JsonObject { ["dashboards"] = list });
                    break;
                }
                case "views":
                {
                    var ha = _ha;
                    if (ha is not { Connected: true }) { Reply(ctx, action, new JsonObject { ["error"] = "not connected" }); break; }
                    var dash = (string?)p["dashboard"] ?? "";
                    var views = await LoadViews(ha, dash);
                    if (views == null || views.Count == 0)
                    {
                        Reply(ctx, action, new JsonObject { ["error"] = "Dieses Dashboard hat keine gespeicherten Karten (z. B. automatisch erzeugt)." });
                        break;
                    }
                    // Namen für die Auswahl: Name der Karte, sonst „friendly_name“ der Entität
                    var names = new Dictionary<string, string>();
                    if (await ha.Result(new JsonObject { ["type"] = "get_states" }) is JsonArray states)
                        foreach (var st in states)
                            if ((string?)st?["entity_id"] is { } eid) names[eid] = (string?)st?["attributes"]?["friendly_name"] ?? eid;
                    var outViews = new JsonArray();
                    foreach (var v in views)
                    {
                        var areas = new JsonArray();
                        foreach (var a in v.Areas)
                        {
                            var items = new JsonArray();
                            foreach (var e in v.Elements.Where(x => x.Area == a))
                            {
                                var name = e.Name.Length > 0 ? e.Name : names.TryGetValue(e.Entity, out var fn) ? fn : e.Entity.Length > 0 ? e.Entity : "Aktion";
                                items.Add(new JsonObject { ["id"] = e.Id, ["name"] = name, ["entity"] = e.Entity });
                            }
                            areas.Add(new JsonObject { ["name"] = a, ["items"] = items });
                        }
                        outViews.Add(new JsonObject { ["key"] = v.Key, ["title"] = v.Title, ["areas"] = areas });
                    }
                    Reply(ctx, action, new JsonObject { ["views"] = outViews, ["dashboard"] = dash });
                    break;
                }
                case "select":
                {
                    var ha = _ha;
                    if (ha is not { Connected: true }) { Reply(ctx, action, new JsonObject { ["error"] = "not connected" }); break; }
                    var dash = (string?)p["dashboard"] ?? "";
                    var views = await LoadViews(ha, dash);
                    var view = views?.FirstOrDefault(v => v.Key == (string?)p["view"]);
                    var el = view?.Elements.FirstOrDefault(e => e.Id == (string?)p["element"]);
                    if (view == null || el == null) { Reply(ctx, action, new JsonObject { ["error"] = "Element nicht gefunden" }); break; }
                    JsonObject old;
                    lock (Lock) { if (!Contexts.TryGetValue(ctx, out var c)) return; old = (JsonObject)c.Settings.DeepClone(); c.Deleted = false; }
                    var s = await SettingsFor(ha, old, dash, view.Key, view.Title, el);
                    s["dashboardTitle"] = (string?)p["dashboardTitle"] ?? dash;
                    SaveSettings(ctx, s);
                    Rewatch();
                    UpdateKey(ctx);
                    Log.Info($"Taste belegt: {el.Entity} ({el.Name})");
                    break;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Error($"Einstellungen ({cmd}): {e.Message}");
            Reply(ctx, action, new JsonObject { ["error"] = e.Message });
        }
    }
}
