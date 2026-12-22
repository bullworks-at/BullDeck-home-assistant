# Home Assistant Control for BullDeck

*[Deutsche Version](README.md)*

A plugin in **Stream Deck plugin format** for [BullDeck](https://github.com/bullworks-at/bulldeck): keys from your **Home Assistant dashboards**. Pick dashboard, view, section and the button or sensor – the key looks like your other BullDeck keys and stays linked to the dashboard card.

**Windows only** (10/11).

> Home Assistant Control is not an official Home Assistant product and is not affiliated with the Open Home Foundation.

## Setup

1. In Home Assistant create a token under **Profile → Security → Long-lived access tokens**. Listing all dashboards requires an **administrator** account.
2. Put **Home Assistant Control → Knopf / Anzeige** on a deck.
3. In the detail configuration enter **address** and **token** once and click **Verbinden** (connect). This applies to all keys.
4. Expand the **tree** (dashboard → view → section) and click the **button or sensor**. Name, icon and action of the card are fetched and stored only at that moment.

## What the key shows

- **Button** (light, switch, scene …): icon from Home Assistant on top, name below. When on, the icon is coloured (lights in their light colour, otherwise yellow).
- **Sensor** (temperature, humidity …): name top left, small icon top right, value with unit below (e.g. "21,3 °C").
- A key title in the main configuration replaces the name; its text colour applies.
- **not connected**: Home Assistant is unreachable. **deleted**: the card no longer exists.

At every BullDeck start the plugin compares each key with its card and updates name, icon, entity and action if they changed. Pressing runs the card's own action (e.g. trigger an automation) or toggles the device.

## Privacy

The plugin **collects no data**, contains no statistics or telemetry and sends **nothing to me** (the developer, bullworks-at) or to any other web service. It connects only to **the Home Assistant whose address you enter yourself**.

Talks only to the Home Assistant whose address you enter – no telemetry, nothing loaded from the internet. Only entities on keys are subscribed. Address and token are stored on this PC only (`%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\connection.json`, token encrypted with Windows DPAPI). Icons come from your Home Assistant (`mdi:`); other icon sets (e.g. `phu:`) are not loaded and a fallback icon is shown.

Requirements: Windows 10/11, .NET 10 runtime or later. Log: `%LOCALAPPDATA%\bullworks-at\HomeAssistantControl\home-assistant-control.log`.

## License

[PolyForm Strict 1.0.0](LICENSE). Third-party material: see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
