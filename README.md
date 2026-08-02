# Those Damn Bartenders

A bartender's companion for FFXIV roleplay venues, built on Dalamud.

Everything for a shift lives in one window: the drinks you serve, the orders in progress, the
tips you take, the macros you perform, the shifts you sign up for, and a recurring announcer.

---

## Tabs

| Tab | What it does |
|---|---|
| **Menu** | The drinks list — name, category, price, description, colour, tags. Untick a drink to 86 it (it stays listed, struck through). Reorder with the arrows so the house special sits at the top. Each drink can carry RP macros. Post or copy the whole menu in one click; import/export it as JSON, with an undo if a replace was a mistake. |
| **Orders** | A free-form **scratchpad** that imposes no structure at all, plus a **ticket queue** — customer, drinks, quantities, notes, and a Queued → Making → Served → Paid status. Closing a ticket logs the tip. Closed tickets stay browsable in the **history** view. |
| **Tips** | **Start Night / End Night** brackets a session, so a shift running past midnight still counts as one night. Log gil as a **Tip** or a **Payout**; only tips feed the totals. Shows tonight, gil/hour, week-to-date, all-time, goals, and charts for the last 8 weeks and 10 nights. **Insights** breaks down best tippers, what actually sells, and your busiest hours. Entries can be corrected in place. Exports CSV. |
| **Macros** | The RP macro library. No 15-line cap and no game macro slots used. Placeholders `{drink} {customer} {price} {qty} {me} {venue}` are filled in at performance time. **Rehearse** replays a macro as `/echo` so nothing reaches public chat. Import/export as JSON. |
| **Schedule** | A weekly planner in **Server Time**, with your local equivalent under each slot. Tick the shifts you're available for and get a countdown, a reminder before each one, and optionally an automatic Start Night. Pulls a venue's published hours — and its notices — straight from ffxivvenues.com. |
| **Announcer** | Recurring advertisement rotations, each with its own timer, interval, jitter and guards. A rotation can hold its own lines or point at a macro. Shows a **preview of exactly what fires next**. |
| **Settings** | Every option in the plugin, including venue profiles, theming and backups. Nothing needs a config file edited by hand. |

## Venue profiles

Menu, macros, adverts, rota, venue link and goals all belong to a **profile**. Working two venues
means switching profiles, not re-editing everything. The switcher appears in the window header
once you have more than one, and `/tdb profile <name>` works too.

Global preferences — delivery mode, theming, guards — are shared across profiles.

## Chat delivery

Two routes, switchable globally and per-announcement:

- **Clipboard + notification (default).** The line is copied, a toast appears, and it's echoed
  into your local chat so you can see exactly what's staged. You paste it. No risk of any kind.
- **Send directly.** Writes into the chat box. **Opt-in**: it stays disabled until you tick the
  acknowledgement in Settings, because automating chat input is against the game's terms of
  service.

Regardless of mode, the sender enforces the 500-byte limit, strips control characters, throttles
consecutive sends, and **refuses any slash command that isn't a chat channel** — this plugin
sends chat, it does not execute game commands.

Lines that would exceed the limit are **split on word boundaries and numbered** (`(1/2)`, `(2/2)`)
rather than refused. The Macros and Announcer tabs warn you before that happens.

Multi-line macros behave differently by mode on purpose. Direct sending advances on a timer;
clipboard mode stages one line and waits for **Next**, because a timer would overwrite the
clipboard before you could paste it. A floating panel shows the current line and Next / Skip / Stop.

**Global dry run** rewrites every line to `/echo`, whatever channel a macro specifies.

## Automatic tip capture

Tips arrive through the trade window, and retyping an amount you were just handed — mid-scene,
with the next customer waiting — is the most tedious part of the job. The plugin watches for gil
arriving and offers to log it, with the trade partner's name filled in.

Detection is deliberately conservative: a gil increase only counts when the **trade window was
open moments earlier**, so vendor sales, retainer withdrawals and quest rewards are ignored.
Nothing is written without confirmation unless you turn on auto-log. The prompt is editable,
because the guess at the partner's name is best-effort.

## Venue hours

The Schedule tab talks to the public, unauthenticated ffxivvenues.com API:

- `GET https://api.ffxivvenues.com/venue?search={name}` — search by name
- `GET https://api.ffxivvenues.com/venue/{id}` — fetch one venue

Search in-window, or paste a `ffxivvenues.com/venue/…` link or a bare id.

**FFXIV Server Time is UTC**, so the API's pre-normalised `utc` schedule block *is* the planner
grid — no conversion, and a venue publishing its hours in any timezone still imports correctly.
The Damn Bar's *Friday 19:00–01:00 Europe/Budapest* becomes *Friday 17:00–23:00 ST*.

All network calls run off the UI thread, are cached to disk, and fail soft: an outage leaves the
last good copy in place. Imported slots always arrive unticked — you choose what you sign up for.

## Commands

```
/tdb                           toggle the window
/bartender                     alias
/tdb menu|orders|tips|macros|schedule|announcer|settings
/tdb announce on|off|toggle
/tdb night start|end
/tdb profile <name>
```

There's also a server-info-bar entry showing tonight's take, the countdown to the next advert, or
the time until your next shift, whichever matters most. Click it to toggle the announcer.

---

## Building

Requires the **.NET 10 SDK** (the Dalamud API 15 plugin target is `net10.0-windows`).

```bash
dotnet build "C:\Users\ricoi\FFXIV plugins\ThoseDamnBartenders\ThoseDamnBartenders.sln" -c Release
```

Output: `ThoseDamnBartenders\bin\x64\Release\ThoseDamnBartenders.dll`

### Installing as a dev plugin

In game, open Dalamud settings (`/xlsettings`) → **Experimental** → **Dev Plugin Locations**,
add this path, and hit save:

```
C:\Users\ricoi\FFXIV plugins\ThoseDamnBartenders\ThoseDamnBartenders\bin\x64\Release\ThoseDamnBartenders.dll
```

Then open `/xlplugins` → **Dev Tools** and load it. After a rebuild, reload it from there.

### Sharing it with other people

Dalamud uses two different JSON files and they are easy to confuse:

- **`ThoseDamnBartenders.json`** — the *plugin* manifest. Describes the plugin. Generated by
  DalamudPackager on every build; never edited by hand.
- **`pluginmaster.json`** — the *repository* manifest. An **array** of plugin entries with
  download links attached. This is the file people paste into Dalamud.

`tools\Update-PluginMaster.ps1` builds, copies the packaged zip into `dist\`, and regenerates
`pluginmaster.json` from the freshly built plugin manifest — so the version, API level and
description can never drift from what was actually compiled.

```bash
pwsh -File "tools/Update-PluginMaster.ps1" -BaseUrl "https://raw.githubusercontent.com/<user>/<repo>/main"
```

Then commit `pluginmaster.json` and `dist/` and push. Other people add this URL under
**Dalamud settings → Experimental → Custom Plugin Repositories**:

```
https://raw.githubusercontent.com/<user>/<repo>/main/pluginmaster.json
```

The plugin then appears in `/xlplugins` for them, and updates when you re-run the script and push.

Notes:

- The repository manifest **must be a JSON array** even with one plugin. The script forces that
  shape and validates the result before writing.
- `DalamudApiLevel` must match the installed Dalamud (currently **15**) or the plugin is filtered
  out of the installer with no error shown.
- Drop an `icon.png` (512×512) into `dist\` and the script will advertise it automatically. It is
  omitted while absent, since a broken icon looks worse than none.
- Re-run the script after bumping `<Version>` in the csproj; `LastUpdate` is stamped each time.

### Tests

The logic with real edge cases — venue schedule mapping, chat line splitting, shift timing and
week bucketing — is covered by a standalone harness that runs outside the game:

```bash
dotnet run --project "C:\Users\ricoi\FFXIV plugins\ThoseDamnBartenders\ThoseDamnBartenders.Tests"
```

It checks fixed cases and then the live API. Pass `--offline` to skip the network check.

## Layout

```
ThoseDamnBartenders/
├── ThoseDamnBartenders.sln
├── ThoseDamnBartenders.Tests/     standalone logic tests, no Dalamud dependency
└── ThoseDamnBartenders/
    ├── ThoseDamnBartenders.json   plugin manifest
    ├── Plugin.cs                  entry point, services, commands, framework tick
    ├── Models/                    Drink, MacroEntry, OrderTicket, TipEntry, ShiftSlot,
    │                              Announcement, VenueProfile, VenueDto
    ├── Services/
    │   ├── Configuration.cs       global settings + profiles, versioned, debounced save
    │   ├── Ledger.cs              tips/sessions/tickets, cached roll-ups, split archive
    │   ├── ChatSender.cs          delivery, validation, command allowlist
    │   ├── ChatText.cs            pure sanitising and line splitting (tested)
    │   ├── MacroRunner.cs         queued playback, timer-paced or user-paced
    │   ├── AnnouncerService.cs    per-rotation timers and guards
    │   ├── ShiftReminderService.cs reminders and auto-start
    │   ├── ShiftMath.cs           pure next-shift timing (tested)
    │   ├── TipCaptureService.cs   gil-from-trade detection
    │   ├── DtrService.cs          server info bar entry
    │   ├── BackupService.cs       export/restore of everything
    │   ├── VenueClient.cs         ffxivvenues.com HTTP, off-thread, cached
    │   ├── VenueMapper.cs         pure schedule → ShiftSlot translation (tested)
    │   └── ServerTime.cs          ST(UTC) ⇄ local, week bucketing (tested)
    └── Windows/                   MainWindow, PlaybackWindow, TipPromptWindow, Tabs/
```

Configuration lives in Dalamud's plugin config and is written on a debounce, so dragging a slider
no longer rewrites the whole file every frame. The tip ledger is a separate `ledger.json`, and
closed tickets live in `tickets.json` — logging a tip mid-rush never rewrites your menu or your
ticket archive.
