using System.Globalization;
using System.Text.Json.Nodes;

namespace HomeAssistantControl;

/// <summary>Zustände deuten: an/aus, Wert mit Einheit, Farbe für „an“.</summary>
public static class States
{
    /// <summary>Zustände, bei denen das Icon farbig wird (wie im Dashboard).</summary>
    static readonly HashSet<string> OnStates = new(StringComparer.OrdinalIgnoreCase)
        { "on", "open", "opening", "playing", "home", "unlocked", "heat", "cool", "heat_cool", "auto", "dry", "fan_only", "active", "above_horizon" };

    public static bool IsOn(string state) => OnStates.Contains(state);

    public static bool IsUnavailable(string state) => state is "unavailable" or "unknown" or "";

    /// <summary>Anzeigen mit Wert (Temperatur, Luftfeuchte …): Sensoren und Zahlen.</summary>
    public static bool IsValue(string entity) => entity.Split('.')[0] is "sensor" or "number" or "input_number" or "counter";

    /// <summary>Farbe des Icons bei „an“: Lichter in ihrer Farbe (rgb_color), sonst Gelb wie im Dashboard.</summary>
    public static string OnColor(string entity, EntityState st)
    {
        if (entity.StartsWith("light.") && st.Attributes["rgb_color"] is JsonArray rgb && rgb.Count == 3)
        {
            int R(int i) => Math.Clamp(double.TryParse(rgb[i]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)d : 255, 0, 255);
            // sehr dunkle Farben aufhellen, damit das Icon sichtbar bleibt
            int r = R(0), g = R(1), b = R(2), max = Math.Max(r, Math.Max(g, b));
            if (max < 160 && max > 0) { r = r * 200 / max; g = g * 200 / max; b = b * 200 / max; }
            return $"#{r:X2}{g:X2}{b:X2}";
        }
        return "#FFC107";
    }

    /// <summary>Wert wie im Dashboard: Komma, Einheit getrennt („21,3“ + „°C“).</summary>
    public static (string Value, string Unit) Value(EntityState st)
    {
        var unit = st.Attr("unit_of_measurement");
        var s = st.State;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            int dec = s.Contains('.') ? s.Length - s.IndexOf('.') - 1 : 0;
            if (st.Attributes["display_precision"] is JsonValue p && p.TryGetValue<int>(out var prec)) dec = prec;
            // Komma statt Punkt (das Plugin läuft ohne Ländereinstellungen, daher von Hand)
            s = d.ToString("F" + Math.Clamp(dec, 0, 6), CultureInfo.InvariantCulture).Replace('.', ',');
        }
        return (s, unit);
    }
}
