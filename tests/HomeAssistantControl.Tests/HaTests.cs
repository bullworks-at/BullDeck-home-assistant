using System.Text.Json.Nodes;
using HomeAssistantControl;
using Xunit;

public class DashboardTests
{
    // Beispiel-Dashboard (ausgedacht): Abschnitte mit Überschriften, Listenkarte, Stapel, Aktion
    const string Config = """
    {"views":[
      {"title":"Home","sections":[{"type":"grid","cards":[
         {"type":"sensor","entity":"sensor.terrasse","name":"Terrasse"},
         {"type":"heading","heading":"Temperatur"},
         {"type":"sensor","entity":"sensor.keller","name":"Keller"}]},
        {"type":"grid","cards":[
         {"type":"entities","title":"Keller","entities":[{"entity":"sensor.keller","name":"Temperatur"},{"entity":"sensor.x","name":[{"type":"text","text":"a"}]},"sensor.y"]}]}]},
      {"type":"sections","title":"Licht","path":"licht","sections":[
        {"type":"grid","cards":[{"type":"heading","heading":"Garten"},{"type":"button","entity":"switch.terrasse","name":"Terrasse Tür","icon":"mdi:lightbulb"},
          {"type":"heading","heading":"Gewächshaus"},{"type":"button","entity":"light.gh","name":"Gewächshaus"}]},
        {"type":"grid","cards":[{"type":"heading","heading":"Pool"},
          {"type":"button","entity":"light.pumpe","name":"Pumpe 4h","tap_action":{"action":"perform-action","perform_action":"automation.trigger","target":{"entity_id":["automation.pool"]},"data":{"skip_condition":true}}},
          {"type":"vertical-stack","cards":[{"type":"tile","entity":"light.pool"}]},
          {"type":"markdown","content":"kein Element"}]}]}
    ]}
    """;

    static List<View> Views() => Dashboards.Parse(JsonNode.Parse(Config) as JsonObject);

    [Fact]
    public void Ansichten_Bereiche_und_Elemente()
    {
        var v = Views();
        Assert.Equal(["0", "licht"], v.Select(x => x.Key));
        Assert.Equal(["Allgemein", "Temperatur", "Keller"], v[0].Areas);
        Assert.Equal(["Garten", "Gewächshaus", "Pool"], v[1].Areas);
        var pool = v[1].Elements.Where(e => e.Area == "Pool").ToList();
        Assert.Equal(["light.pumpe", "light.pool"], pool.Select(e => e.Entity));
        Assert.Equal("perform-action", (string?)pool[0].TapAction?["action"]);
        Assert.Equal("s1/c2/c0", pool[1].Id);
        // Name als Objekt (z. B. Bereich) → leer, dann gilt der Name der Entität
        Assert.Equal("", v[0].Elements.First(e => e.Entity == "sensor.x").Name);
    }

    [Fact]
    public void Element_wird_wiedergefunden()
    {
        var v = Views();
        Assert.Equal(("licht", "s0/c3"), Dashboards.Find(v, "licht", "s0/c3", "light.gh") is { } f ? (f.ViewKey, f.Element.Id) : default);
        // verschoben: gleiche Entität an anderer Stelle
        Assert.Equal("s0/c3", Dashboards.Find(v, "licht", "s9/c9", "light.gh")?.Element.Id);
        // gelöscht
        Assert.Null(Dashboards.Find(v, "licht", "s0/c3", "light.weg"));
    }

    [Fact]
    public void Aktionen_wie_im_Dashboard()
    {
        var tap = JsonNode.Parse("""{"action":"perform-action","perform_action":"automation.trigger","target":{"entity_id":["automation.pool"]},"data":{"skip_condition":true}}""") as JsonObject;
        var a = HaPlugin.ActionFor("light.pumpe", tap);
        Assert.Equal(("automation", "trigger"), (a.Domain, a.Service));
        Assert.Equal(true, (bool?)a.Data?["skip_condition"]);
        Assert.Equal(("homeassistant", "toggle"), (HaPlugin.ActionFor("switch.x", null).Domain, HaPlugin.ActionFor("switch.x", null).Service));
        Assert.Equal("press", HaPlugin.ActionFor("button.x", null).Service);
        Assert.Null(HaPlugin.ActionFor("sensor.x", null).Domain);
        Assert.Null(HaPlugin.ActionFor("light.x", JsonNode.Parse("""{"action":"none"}""") as JsonObject).Domain);
    }
}

public class AnzeigeTests
{
    [Fact]
    public void Wert_mit_Komma_und_Einheit()
    {
        var st = new EntityState { State = "21.3" };
        st.Attributes["unit_of_measurement"] = "°C";
        Assert.Equal(("21,3", "°C"), States.Value(st));
        Assert.Equal(("on", ""), States.Value(new EntityState { State = "on" }));
    }

    [Fact]
    public void An_Zustaende_und_Lichtfarbe()
    {
        Assert.True(States.IsOn("on"));
        Assert.True(States.IsOn("open"));
        Assert.False(States.IsOn("off"));
        var st = new EntityState { State = "on" };
        st.Attributes["rgb_color"] = new JsonArray(255, 0, 0);
        Assert.Equal("#FF0000", States.OnColor("light.x", st));
        Assert.Equal("#FFC107", States.OnColor("switch.x", new EntityState { State = "on" }));
    }

    [Fact]
    public void Tastenbilder()
    {
        var path = Icons.Builtin("lightbulb")!;
        var knopf = KeyImages.Svg(new KeyView(false, path, "#FFC107", "Werkbank"));
        Assert.Contains("fill='#FFC107'", knopf);
        Assert.Contains(">Werkbank<", knopf);
        Assert.Contains(">not connected<", KeyImages.Svg(new KeyView(false, path, "#FFC107", "Werkbank", Status: "not connected")));
        Assert.Contains(">deleted<", KeyImages.Svg(new KeyView(false, path, "#FFC107", "Werkbank", Status: "deleted")));
        var wert = KeyImages.Svg(new KeyView(true, Icons.Builtin("thermometer")!, KeyImages.Muted, "Keller", "21,3", "°C"), "#FF0000");
        Assert.Contains(">21,3<", wert);
        Assert.Contains(">°C<", wert);
        Assert.Contains(">Keller<", wert);
        Assert.Contains("fill='#FF0000'", wert);
    }

    [Fact]
    public void Icons_und_Adressen()
    {
        Assert.Equal("lightbulb", Icons.MdiName("mdi:lightbulb"));
        Assert.Null(Icons.MdiName("phu:carport"));
        var meta = JsonNode.Parse("""{"parts":[{"file":"a"},{"start":"g","file":"b"},{"start":"m","file":"c"}]}""") as JsonObject;
        Assert.Equal("a", Icons.ChunkFor(meta, "account"));
        Assert.Equal("b", Icons.ChunkFor(meta, "lightbulb"));
        Assert.Equal("c", Icons.ChunkFor(meta, "thermometer"));
        Assert.Equal("thermometer", Icons.DefaultFor("sensor.t", new EntityState { State = "20", Attributes = new JsonObject { ["device_class"] = "temperature" } }));
        Assert.Equal("https://ha.example.com/", HaClient.NormalizeUrl("ha.example.com")?.ToString());
        Assert.Equal("http://10.0.0.5:8123/", HaClient.NormalizeUrl("http://10.0.0.5:8123/")?.ToString());
        Assert.Null(HaClient.NormalizeUrl("ftp://x"));
    }
}
