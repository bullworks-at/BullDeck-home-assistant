using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace HomeAssistantControl;

/// <summary>Was eine Taste zeigt.</summary>
/// <param name="IsValue">Anzeige mit Wert (Sensor) statt Knopf.</param>
/// <param name="IconPath">SVG-Pfad (24er-Raster) aus Home Assistant bzw. Ersatz-Icon.</param>
/// <param name="IconColor">Farbe des Icons (bei „an“ farbig).</param>
/// <param name="Caption">Name aus Home Assistant bzw. Anzeigetext aus BullDeck.</param>
/// <param name="Status">"" normal, sonst „not connected“ oder „deleted“.</param>
public sealed record KeyView(bool IsValue, string IconPath, string IconColor, string Caption, string Value = "", string Unit = "", string Status = "");

/// <summary>
/// Tastenbilder als SVG (144×144) im Stil der anderen BullDeck-Plugins, ohne Hintergrund:
///  • Knopf (wie die Geräteauswahl bei Sound Control): oben das Icon, darunter der Name.
///  • Anzeige (wie die Sensor-Kachel im Dashboard): oben links der Name, oben rechts ein kleines Icon,
///    darunter groß der Wert mit kleiner Einheit.
/// </summary>
public static class KeyImages
{
    public const string Off = "#FFFFFF", Muted = "#9AA0A8", Grey = "#6B7079", Warn = "#E0A030", Bad = "#E57373";

    public static string Svg(KeyView v, string textColor = "#FFFFFF")
    {
        textColor = Regex.IsMatch(textColor, "^#[0-9a-fA-F]{6}$") ? textColor : "#FFFFFF";
        var sb = new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' width='144' height='144' viewBox='0 0 144 144'>");
        bool problem = v.Status.Length > 0;
        string iconColor = problem ? Grey : v.IconColor;
        string statusColor = v.Status == "deleted" ? Bad : Warn;
        if (v.IsValue)
        {
            // Name oben links, kleines Icon oben rechts
            sb.Append(Text(Fit(v.Caption.Replace("\n", " "), 9), 12, 32, 20, problem ? Muted : textColor, "600", "start"));
            sb.Append("<g transform='translate(106 12) scale(1.1667)'><path d='").Append(SecurityElement.Escape(v.IconPath)).Append("' fill='").Append(iconColor).Append("'/></g>");
            if (problem) sb.Append(Text(v.Status, 12, 100, 22, statusColor, "700", "start"));
            else
            {
                var value = Fit(v.Value, 9);
                var unit = Fit(v.Unit, 6);
                // so groß wie möglich (höchstens 48), Wert und Einheit müssen in 124 px passen
                float unitW = unit.Length > 0 ? 5 + unit.Length * 11f : 0;
                float size = Math.Clamp((124 - unitW) / (Math.Max(1, value.Length) * 0.56f), 20, 48);
                sb.Append($"<text x='12' y='104' font-family='Segoe UI, Arial, sans-serif' text-anchor='start'>")
                  .Append($"<tspan font-size='{F(size)}' font-weight='400' fill='{textColor}'>{SecurityElement.Escape(value)}</tspan>");
                if (unit.Length > 0)
                    sb.Append($"<tspan dx='5' font-size='20' font-weight='400' fill='{Muted}'>{SecurityElement.Escape(unit)}</tspan>");
                sb.Append("</text>");
            }
            return sb.Append("</svg>").ToString();
        }
        // Knopf: Icon oben, darunter der Name (bzw. der Hinweis)
        sb.Append("<g transform='translate(45.6 20) scale(2.2)'><path d='").Append(SecurityElement.Escape(v.IconPath)).Append("' fill='").Append(iconColor).Append("'/></g>");
        var lines = problem ? [v.Status] : Wrap(v.Caption, 12);
        int longest = lines.Max(l => l.Length);
        float fs = longest <= 6 ? 30 : longest <= 9 ? 24 : longest <= 12 ? 20 : 18;
        float y = lines.Count == 1 ? 112 : 90;
        foreach (var l in lines) { sb.Append(Text(l, 72, y, fs, problem ? statusColor : textColor, "700")); y += fs * 1.12f; }
        return sb.Append("</svg>").ToString();
    }

    public static string DataUrl(KeyView v, string textColor = "#FFFFFF") =>
        "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Svg(v, textColor)));

    static string Text(string s, float x, float y, float size, string color, string weight, string anchor = "middle") =>
        $"<text x='{F(x)}' y='{F(y)}' font-family='Segoe UI, Arial, sans-serif' font-size='{F(size)}' font-weight='{weight}' fill='{color}' text-anchor='{anchor}'>{SecurityElement.Escape(s)}</text>";

    static string F(float f) => f.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Höchstens zwei Zeilen; eigene Zeilenumbrüche (Anzeigetext mit Enter) werden übernommen.</summary>
    public static List<string> Wrap(string s, int max)
    {
        s = s.Replace("\r", "").Trim();
        if (s.Length == 0) return [""];
        if (s.Contains('\n'))
            return s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2).Select(l => Fit(l, max)).ToList();
        if (s.Length <= max || !s.Contains(' ')) return [Fit(s, max)];
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int best = 1, bestLen = int.MaxValue;
        for (int i = 1; i < words.Length; i++)
        {
            int len = Math.Max(string.Join(' ', words[..i]).Length, string.Join(' ', words[i..]).Length);
            if (len < bestLen) { bestLen = len; best = i; }
        }
        return [Fit(string.Join(' ', words[..best]), max), Fit(string.Join(' ', words[best..]), max)];
    }

    public static string Fit(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
}
