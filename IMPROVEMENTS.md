# Those Damn Bartenders — improvement backlog

Every item from the original review has been implemented. This is the record of what changed and
why, plus what is left genuinely open.

---

## Done

### Performance

| | Change |
|---|---|
| **P1** | `Configuration.Save()` no longer runs from the UI. Sliders and text fields call `MarkDirty()`, and `Tick()` flushes 800 ms after the last change. Dragging a slider used to serialise the entire config — menu, macros, adverts, rota — on every frame. Discrete actions (imports, profile switches, shutdown) still save immediately. |
| **P2** | Ledger roll-ups are cached and invalidated on change. Tonight, week-to-date, all-time, eight weeks of history and ten nights used to be ~21 full passes **per frame**, each converting every entry to local time. One pass now produces every roll-up, including the new stats. |
| **P3** | The menu grouping is cached against a cheap revision token; `PushId` uses hashes rather than `Guid.ToString()`; the announcer's macro combo is no longer rebuilt every frame. |
| **P4** | The `.bak` rotates every 10 minutes instead of on every flush, and closed tickets moved to their own `tickets.json` — logging a tip no longer rewrites the whole archive. Existing single-file ledgers migrate automatically on load. |

### UX

| | Change |
|---|---|
| **U1** | `quickKind` resets to Tip after every entry. Previously one payout silently turned every later entry into a payout — excluded from all totals with nothing on screen saying so. The selected mode is now colour-coded and the button reads "Add tip" / "Add payout". |
| **U2** | Up/down arrows on drinks, macros and announcements. `SortOrder` existed and was honoured but nothing could ever change it. |
| **U3** | A history view on the Orders tab, searchable by customer or drink. Closed tickets were being stored, capped and persisted, and read by nothing. |
| **U4** | The Schedule tab now shows the venue's **notices** (how closures get announced), tags, 18+ flag, hiring status, description and a copyable Discord invite. |
| **U5** | "Replace menu with this JSON" takes the Ctrl-hold guard and keeps an undo snapshot. Same for the new macro import. |
| **U6** | Backup/restore of every profile and the ledger; macro import/export; font scale and three configurable colours. |
| **U7** | Quantity and gil fields have steppers; logged entries can be corrected in place; an "Open folder" button; customer fields autocomplete from names already in the ledger; the announcer previews exactly what fires next. |

### Features

| | Change |
|---|---|
| **F1** | **Automatic tip capture.** Gil arriving is detected via `IGameInventory`, and only counts when the trade window was open moments earlier — so vendor sales and retainer withdrawals are ignored. An editable prompt appears pre-filled with the amount and partner; auto-log is optional. |
| **F2** | **Shift reminders.** A countdown on the Schedule tab and in the info bar, a toast at a configurable lead time, and optional automatic Start Night. |
| **F3** | **Insights.** Best tippers, what actually sells (from the ticket archive), and a busiest-hours histogram. |
| **F4** | **Venue profiles.** Menu, macros, adverts, rota, venue link and goals are per profile. Config v1 migrates into a single default profile automatically. |
| **F5** | **Goals.** Nightly and weekly tip targets, drawn as a line on the charts, a progress bar on the Tips tab, and a figure in the info bar. |
| **F6** | **Auto-restock.** 86'd drinks go back on the menu at Start Night, optionally. |
| **F7** | **Line wrapping.** Over-long lines are split on word boundaries and numbered rather than refused, counting bytes (not characters) and reserving room for the marker. |

### Testing

`ThoseDamnBartenders.Tests` grew from 27 to **68 checks**, now covering chat splitting (multi-byte
text, giant unbroken words, long prefixes, nothing lost in the split), shift timing (day wrap,
in-progress beating sooner, overnight shifts, unticked ignored), week bucketing, and the
unknown-shape notices reader — alongside the original venue mapping and live API checks.

Three pure classes were extracted so this is possible without a running game: `ChatText`,
`ShiftMath`, and the existing `VenueMapper`.

---

## Still open

**The housing-zone filter uses a hardcoded territory list.** It covers the wards, house interiors,
FC halls and apartments. Deriving it from Lumina's `TerritoryIntendedUse` would be more robust,
but needs verifying against the sheet in a running game.

**Tip capture has not been exercised against a real trade.** The detection path is built on
confirmed APIs and the arithmetic is straightforward, but no trade has actually completed with
the plugin loaded. Watch the first few and check the amount matches before turning on auto-log.

**No true keyboard shortcut.** Dalamud has no plugin-facing hotkey registration, so the Settings
tab suggests binding `/tdb` to a game macro on a hotbar. A raw key-state poll would work but
would fire while you were typing in chat, which is worse than the macro.

**The ticket archive is capped at 5000.** Beyond that the oldest are dropped, which also trims the
"what sells" history. Fine for years of ordinary use; worth revisiting if it ever bites.
