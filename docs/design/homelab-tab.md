# HomeLab tab: design

Status: design only, owner approved the tab on 2026-12-07. Name in the Host: "HomeLab". It can be spun out into its
own app later, so everything lives behind one narrow interface (section 8).

## 1. What it is

A read-only page that shows the services the owner runs at home (media server, book stack, file and photo services,
the NAS, the big PC) and whether each one is up. It never starts, stops, restarts, deletes or edits anything on
those machines in this first version. It is a status board, not a control panel.

## 2. What it monitors

Each monitored item is a **service** with one **probe**. Probes are the only thing the Host does to a service.

| Probe | What it does | Result |
|---|---|---|
| `http` | `GET` a URL, optional expected status (default 200 to 399), optional text the body must contain | up, down, slow, plus round-trip time |
| `tcp` | Open a TCP connection to host and port, close it at once | up, down |
| `ping` | One ICMP echo (falls back to `tcp` when ICMP is blocked) | up, down, round-trip time |
| `host-peer` (later) | Ask another Portal AI Host on the LAN for its performance status over the existing paired link | up, busy, GPU pressure, loaded model |

Per service the page shows: name, group, state (Up, Slow, Down, Unknown, Paused), last check time, round-trip time,
and the last time it was Up. A service that fails twice in a row turns Down (one lost packet is not an outage). A
Down service is also reported through the Host's existing notification path (a tray toast), at most once per outage.

Defaults: check every 60 s, timeout 5 s, at most 4 probes in flight, nothing runs while the Host is paused or in
gaming pause. Checks are plain, short and low priority; they never wake the GPU or load a model.

## 3. What it never does

- No writes, no commands, no SSH, no shell, no Docker socket in this version.
- No scanning. It checks only addresses the owner typed in.
- No data leaves the PC: results stay in memory plus a small local history file (last 24 hours, ring buffer).
- No Internet addresses unless the owner adds one by hand. Private-range, loopback and `.local` addresses are the
  default; a public address needs a per-service "this is outside my home" tick so nothing gets probed by accident.

## 4. How it is configured

The owner builds the list in the tab itself: "Add service", name, group, probe type, address, optional port or
expected text. There is also "Add from address" which tries `http` then `tcp` and picks what answers. Import and
export use a plain file the owner chooses (`homelab.json`, section 5). Nothing is pre-filled with the owner's real
addresses; the first-run page is empty with a short explanation and two example rows that are not saved.

Groups (media, books, storage, AI, network) are labels only. Order is drag to reorder (keyboard: Alt+Up and
Alt+Down), the same list pattern as the rest of the Host.

## 5. Where data lives, and credentials

- The service list is `homelab.json` in the Host's own data folder (`LocalState` for the Store build, the portable
  data folder for the Personal build), next to the other settings. It holds names, addresses, probe types and
  intervals. **It holds no secrets.**
- The repository holds no homelab address, name, key or password. Tests and the demo list use documentation
  addresses only (`192.0.2.x`, `example.test`).
- Some services want a token or basic authentication for their status URL. Version 1 supports none of that: it
  probes only open status URLs and TCP ports. When a later version needs one, it goes in a DPAPI-protected file in
  the data folder (current user scope), is never written into `homelab.json`, never into an export, never into a log
  and never sent in a crash report. The export dialog says so.
- Crash reports and diagnostics replace service addresses and names with `<service>` before sending.
- If the owner's old notes contain passwords (they do), they are not imported and the tab never asks for them.

## 6. Where the code goes

- `Portal.AiHost.Core/HomeLab/`: `HomeLabService` (model, validation), `HomeLabProbe` (the three probes behind one
  interface so tests use a fake), `HomeLabMonitor` (schedule, two-failure rule, history), `HomeLabStore`
  (read and write `homelab.json`, atomic write to a temp file in the same folder then replace; never touches any
  other file).
- `Portal.AiHost.Contracts`: `HomeLabStatus` DTOs and one control message `homelab.status` (read) plus
  `homelab.save` (the list). Not part of the public API v1; the paired apps do not see it.
- `PortalAIHost.App`: a `HomeLabPage` with a `HomeLabViewModel`, a nav entry named HomeLab, 20 languages from the
  start (the key-parity test enforces it).
- Off the UI thread throughout; the page binds to a snapshot and updates in place with a short fade, honouring
  reduced motion.

## 7. The page

- Top: one summary line ("7 of 8 up") with the worst state first, then groups as cards in a wrapping grid.
- Each card: state dot plus text (never colour alone), name, address muted, last check. Hover tooltip carries the
  detail (round-trip time, last Up, last error). No description text under buttons.
- Empty, error and Down states are written to be calm ("Cannot reach it. It may be switched off.").
- Keyboard: arrow keys move between cards, Enter opens the edit flyout, Delete asks before removing a service.
- Accessibility: every card has a name, state and value for Narrator; high contrast uses the system colours.

## 8. Spin-out later

The tab talks to the monitor only through `IHomeLabMonitor` (list, status stream, probe now) and persists through
`HomeLabStore`. Moving it into a standalone Portal app later means moving those two types and the page; nothing in
the rest of the Host depends on them.

## 9. Tests

- Probe fakes: two failures turn a service Down, one success clears it, timeouts, slow threshold, paused state.
- Store: round trip, atomic write leaves the old file intact when the write fails, unknown fields are kept, a file
  with a secret-looking field name (`password`, `token`, `key`) is rejected on load and on save.
- Guard test: the repository contains no private-range address outside the documentation ranges in homelab files.
- View model: grouping, ordering, summary text, empty state.
- No test opens a real socket outside loopback.

## 10. Open questions (owner)

1. QUESTION: should a Down service also appear on the Host Home page, or only in the HomeLab tab? Default: tab only,
   plus the one tray toast.
2. QUESTION: is a status URL that needs a token worth supporting in version 2, or is "up/down by port" enough?
   Default: port checks are enough.
3. QUESTION: should the tab also show Docker container health (read-only, through each machine's own status page)?
   Default: no, only what a plain URL or port can show.
