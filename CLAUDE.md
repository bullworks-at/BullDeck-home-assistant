# Home Assistant Control (BullDeck-Plugin)

Tasten aus Home-Assistant-Dashboards. Kennung `com.github.bullworks-at.homeassistantcontrol`, Aktion `.entity` („Knopf / Anzeige“). Allgemeine Regeln: siehe `..\..\CLAUDE.md`. Repo: `BullDeck-home-assistant`.

## Strenge Regeln

- Nur mit dem Home Assistant des Benutzers sprechen: keine Telemetrie, nichts aus dem Internet nachladen.
- Adresse/Token nie ins Repo, nie in Tasteneinstellungen oder Protokoll: nur `%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\connection.json`, Token per DPAPI (`Connection.cs`, CryptProtectData, aktueller Benutzer). Das Token geht nie zurück an die Einstellungsseite.
- Keine fremden Icon-Sätze mitliefern oder cachen ins Repo (`phu:` = CC BY-NC-SA). Mitgeliefert nur wenige Ersatz-Icons aus Material Design Icons (Apache 2.0, `THIRD-PARTY-NOTICES.txt`).
- Testdaten im Repo ausgedacht – keine Entitäten/Dashboards des Benutzers ins Repo.

## Funktion

- `HaClient`: WebSocket `/api/websocket`, auth mit langlebigem Token, Neuverbindung (5 s … 60 s), `subscribe_entities` nur für Entitäten auf Tasten (komprimiertes Format a/c/r), `call_service`.
- Einstellungsseite ↔ Plugin per `sendToPlugin`/`sendToPropertyInspector`: `status`, `connect` (url, token), `dashboards` (`lovelace/dashboards/list`, braucht Admin; dazu Standard-Dashboard), `views` (`lovelace/config` → `Dashboards.Parse`; Namen aus `get_states`), `select`. Auswahl als Baum (Dashboards → Ansichten → Bereiche → Elemente, Ansichten erst beim Aufklappen laden; aktuelle Auswahl aufgeklappt und markiert).
- `Dashboards.Parse`: views → Bereiche (heading-Karten, Abschnitts- bzw. Kartentitel, sonst „Allgemein“) → Elemente (Karten mit `entity`, Zeilen von entities/glance, verschachtelte Stapel). Element-Id = Pfad in der Ansicht (`s1/c2/c0`).
- Tasteneinstellungen: `dashboard`, `dashboardTitle`, `view`, `viewTitle`, `area`, `element`, `entity`, `name`, `icon` (z. B. `mdi:lightbulb`), `iconPath` (SVG-Pfad, erst beim Auswählen geholt), `tap` (tap_action der Karte).
- Beim Verbinden (Start) `Refresh`: jede Taste mit ihrer Karte abgleichen (`Dashboards.Find`: gleicher Platz + gleiche Entität, sonst gleiche Entität irgendwo); Änderungen → `setSettings`; nicht gefunden → „deleted“.
- Icons: `mdi:`/`hass:` von HA (`/static/mdi/iconMetadata.json` + Chunk-Datei, wie das Dashboard); Karte ohne Icon → Entitäten-Registrierung (`config/entity_registry/get`); sonst Ersatz-Icon nach Domäne/Geräteklasse (`Icons.DefaultFor`).
- Anzeige (`KeyImages`): Knopf = Icon oben (an: farbig, Licht in rgb_color, sonst #FFC107), Name unten; Anzeige (sensor/number/counter) = Name oben links, kleines Icon oben rechts, Wert groß mit kleiner Einheit; „not connected“ (orange), „deleted“ (rot). Anzeigetext ersetzt den Namen, `titleColor` = Schriftfarbe.
- Aktion (`HaPlugin.ActionFor`): `perform-action`/`call-service` der Karte, sonst toggle (homeassistant.toggle) bzw. scene/script turn_on, automation.trigger, button.press, lock/unlock; Sensoren nichts.

## Aufbau

- `src/HaPlugin.cs` (Protokoll, Abgleich, Einstellungsseite), `src/HaClient.cs`, `src/Dashboards.cs`, `src/Icons.cs`, `src/States.cs`, `src/KeyImages.cs`, `src/Connection.cs`, `src/Log.cs`.
- Tests: `tests/HomeAssistantControl.Tests` (`test.bat`). Protokoll: `%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\home-assistant-control.log`.
- Hochladen und Release: `push.bat` eine Ebene höher. `.github\workflows\release.yml` liegt zuerst im Hauptordner (von Hand verschieben).
