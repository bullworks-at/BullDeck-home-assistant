# Home Assistant Control für BullDeck

*[English version](README.en.md)*

Ein Plugin im **Stream-Deck-Plugin-Format** für [BullDeck](https://github.com/bullworks-at/bulldeck): Tasten aus deinen **Home-Assistant-Dashboards**. Du wählst Dashboard, Ansicht, Bereich und den Knopf oder die Anzeige – die Taste sieht aus wie deine anderen BullDeck-Tasten und bleibt mit der Karte im Dashboard verbunden.

**Läuft nur unter Windows** (10/11).

> Home Assistant Control ist kein offizielles Produkt von Home Assistant und steht in keiner Verbindung zur Open Home Foundation.

| Aktion | Was sie macht |
|---|---|
| **Knopf / Anzeige** | schaltet wie die Karte im Dashboard (z. B. Licht ein/aus, Automation starten) oder zeigt einen Wert (z. B. Temperatur) |

## Einrichten

1. In Home Assistant unter **Profil → Sicherheit → Langlebige Zugriffstokens** ein Token erstellen. Für die Liste aller Dashboards muss das Konto **Administrator** sein.
2. Taste **Home Assistant Control → Knopf / Anzeige** auf ein Deck legen.
3. In der Detail Konfiguration einmalig **Adresse** (z. B. `https://homeassistant.local:8123`) und **Token** eintragen und **Verbinden**. Das gilt dann für alle Tasten.
4. Im **Baum** aufklappen: **Dashboard → Ansicht → Bereich** und den **Knopf oder die Anzeige** anklicken. Die aktuelle Auswahl ist aufgeklappt und markiert.

Erst beim Auswählen holt das Plugin Name, Icon und Aktion der Karte und speichert sie bei der Taste.

## Was die Taste zeigt

- **Knopf** (Licht, Schalter, Steckdose, Szene …): oben das Icon aus Home Assistant, darunter der Name. Ist das Gerät an, wird das Icon farbig – Lichter in ihrer Lichtfarbe, sonst gelb.
- **Anzeige** (Temperatur, Luftfeuchte …): oben links der Name, oben rechts ein kleines Icon, darunter groß der Wert mit Einheit (z. B. „21,3 °C“).
- Ein **Anzeigetext** in der Haupt Konfiguration ersetzt den Namen aus Home Assistant; die **Schriftfarbe** dort gilt auch hier.
- **not connected**: Home Assistant ist nicht erreichbar.
- **deleted**: Die Karte gibt es im Dashboard nicht mehr.

## Verbunden mit dem Dashboard

Beim Start von BullDeck vergleicht das Plugin jede Taste mit ihrer Karte. Haben sich Name, Icon, Gerät oder Aktion geändert, werden die gespeicherten Daten samt Icon aktualisiert. Wurde die Karte verschoben, findet das Plugin sie über das Gerät wieder; wurde sie gelöscht, steht „deleted“ auf der Taste.

Die Aktion ist die der Karte: Hat die Karte eine eigene Aktion (z. B. „Pumpe 4h“ startet eine Automation), wird diese ausgeführt; sonst wird umgeschaltet (Licht, Schalter, Rollladen …), Szenen und Skripte werden gestartet, Tasten (button) gedrückt. Anzeigen haben keine Aktion.

## Datenschutz und Sicherheit

Das Plugin **sammelt keine Daten**, enthält keine Statistik oder Telemetrie und schickt **nichts an mich** (den Entwickler, bullworks-at) oder an irgendeinen anderen Web-Dienst. Es verbindet sich ausschließlich mit **dem Home Assistant, dessen Adresse du selbst einträgst**.

- Das Plugin spricht **nur mit dem Home Assistant, dessen Adresse du einträgst** – keine Statistik, nichts aus dem Internet.
- Es beobachtet nur die Geräte, die auf Tasten liegen.
- Adresse und Token liegen nur auf diesem PC in `%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\connection.json`, das Token mit Windows verschlüsselt (nur dein Benutzerkonto kann es lesen). Es steht nicht in der `config.json` von BullDeck.
- Icons kommen von deinem Home Assistant (`mdi:`-Icons). Andere Icon-Sätze (z. B. `phu:`) werden nicht geladen; dann zeigt die Taste ein passendes Ersatz-Icon.

## Voraussetzungen

- Windows 10/11, .NET 10 Runtime oder neuer.
- Home Assistant mit Dashboards im „gespeicherten“ Modus. Automatisch erzeugte Dashboards haben keine Karten zum Auswählen.

Protokoll: `%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\home-assistant-control.log`.

## Lizenz

[PolyForm Strict 1.0.0](LICENSE). Fremdmaterial (Ersatz-Icons aus Material Design Icons, Apache 2.0): siehe [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
