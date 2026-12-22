using System.Text.Json.Nodes;

namespace HomeAssistantControl;

/// <summary>Ein auswählbares Element (Knopf oder Anzeige) aus einer Dashboard-Karte.</summary>
public sealed record Element(
    string Id,          // Pfad der Karte in der Ansicht, z. B. "s2/c4" oder "c1/e3" – stabil, solange die Karte nicht verschoben wird
    string Area,        // Bereich (Überschrift bzw. Kartentitel)
    string Name,        // Name aus der Karte (leer = Name der Entität)
    string Icon,        // Icon aus der Karte, z. B. "mdi:lightbulb" (leer = Icon der Entität)
    string Entity,      // z. B. "light.licht_kuche"
    JsonObject? TapAction);

public sealed record View(string Key, string Title, List<Element> Elements)
{
    /// <summary>Bereiche in der Reihenfolge des Dashboards.</summary>
    public IEnumerable<string> Areas => Elements.Select(e => e.Area).Distinct();
}

/// <summary>
/// Liest eine Lovelace-Dashboard-Konfiguration: Ansichten (views) → Bereiche (Überschriften, Kartentitel) → Elemente.
/// Verschachtelte Karten (Stapel, Raster, Bedingungen) werden durchsucht; Karten ohne Entität werden übergangen.
/// </summary>
public static class Dashboards
{
    /// <summary>Kartentypen, deren Unterkarten durchsucht werden.</summary>
    static readonly string[] Containers = ["vertical-stack", "horizontal-stack", "grid", "conditional", "custom:stack-in-card", "custom:vertical-stack-in-card"];

    public const string NoArea = "Allgemein";

    public static List<View> Parse(JsonObject? config)
    {
        var result = new List<View>();
        if (config?["views"] is not JsonArray views) return result;
        for (int vi = 0; vi < views.Count; vi++)
        {
            if (views[vi] is not JsonObject v) continue;
            var key = Str(v["path"]) is { Length: > 0 } p ? p : vi.ToString();
            var title = Str(v["title"]) is { Length: > 0 } t ? t : $"Ansicht {vi + 1}";
            var list = new List<Element>();
            if (v["sections"] is JsonArray sections)
                for (int si = 0; si < sections.Count; si++)
                {
                    var area = NoArea;
                    if (sections[si] is JsonObject s && Str(s["title"]) is { Length: > 0 } st) area = st;
                    if (sections[si]?["cards"] is JsonArray cards) Walk(cards, $"s{si}/", ref area, list);
                }
            if (v["cards"] is JsonArray vcards)
            {
                var area = NoArea;
                Walk(vcards, "", ref area, list);
            }
            if (v["badges"] is JsonArray badges)
                for (int bi = 0; bi < badges.Count; bi++)
                    if (Entry(badges[bi], $"b{bi}", "Badges") is { } be) list.Add(be);
            if (list.Count > 0) result.Add(new View(key, title, list));
        }
        return result;
    }

    static void Walk(JsonArray cards, string prefix, ref string area, List<Element> list)
    {
        for (int ci = 0; ci < cards.Count; ci++)
        {
            if (cards[ci] is not JsonObject c) continue;
            var id = $"{prefix}c{ci}";
            var type = Str(c["type"]);
            if (type == "heading") { area = Str(c["heading"]) is { Length: > 0 } h ? h : area; continue; }
            if (Containers.Contains(type) || c["cards"] is JsonArray)
            {
                if (c["cards"] is JsonArray sub) { var a = Str(c["title"]) is { Length: > 0 } ct ? ct : area; Walk(sub, id + "/", ref a, list); }
                if (c["card"] is JsonObject one) { var a = area; Walk(new JsonArray(one.DeepClone()), id + "/", ref a, list); }
                continue;
            }
            if (c["card"] is JsonObject inner) { var a = area; Walk(new JsonArray(inner.DeepClone()), id + "/", ref a, list); continue; }
            // Karten mit Liste (entities, glance …): Titel = Bereich, jede Zeile ein Element
            if (c["entities"] is JsonArray rows)
            {
                var a = Str(c["title"]) is { Length: > 0 } rt ? rt : area;
                for (int ei = 0; ei < rows.Count; ei++)
                    if (Entry(rows[ei], $"{id}/e{ei}", a) is { } re) list.Add(re);
                continue;
            }
            if (Entry(c, id, area) is { } e) list.Add(e);
        }
    }

    /// <summary>Element aus einer Karte oder Zeile („light.x“ oder {entity, name, icon, tap_action}).</summary>
    static Element? Entry(JsonNode? n, string id, string area)
    {
        if (n is JsonValue v && v.TryGetValue<string>(out var s) && s.Contains('.')) return new Element(id, area, "", "", s, null);
        if (n is not JsonObject o) return null;
        var entity = Str(o["entity"]);
        var tap = o["tap_action"] as JsonObject;
        if (entity.Length == 0 && Str(tap?["action"]) is not ("perform-action" or "call-service")) return null;
        // Name kann auch ein Objekt sein ({type: area}) – dann den Namen der Entität nehmen
        var name = o["name"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "";
        return new Element(id, area, name, Str(o["icon"]), entity, (JsonObject?)tap?.DeepClone());
    }

    /// <summary>Element wiederfinden: zuerst am gespeicherten Platz (gleiche Entität), sonst irgendwo dieselbe Entität.</summary>
    public static (string ViewKey, Element Element)? Find(List<View> views, string viewKey, string id, string entity)
    {
        var view = views.FirstOrDefault(v => v.Key == viewKey);
        var at = view?.Elements.FirstOrDefault(e => e.Id == id);
        if (at != null && (entity.Length == 0 || at.Entity == entity)) return (view!.Key, at);
        if (entity.Length == 0) return null;
        if (view?.Elements.FirstOrDefault(e => e.Entity == entity) is { } same) return (view.Key, same);
        foreach (var v in views)
            if (v.Elements.FirstOrDefault(e => e.Entity == entity) is { } other) return (v.Key, other);
        return null;
    }

    static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
}
