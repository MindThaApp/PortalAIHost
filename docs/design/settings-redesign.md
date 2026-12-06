# Settings redesign

Status: proposal, 2026-12-06. Steps 1 (topic pages, drill-in, links) and 2 (cards, Fine-tune, Restore defaults) are built. Scope: `src/PortalAIHost.App/Pages/SettingsPage.xaml` (597 lines), its code-behind
(187 lines) and `ViewModels/SettingsViewModel*.cs` (6 partial files, 1,941 lines). It follows the Portal design guide
(sections 2, 3, 4.2, 4.3, 5 and the section 8 checklist).

**Ground rule:** this is a layout and navigation change. No setting changes what it does, its stored key, its default
or its string. Every move is listed in section 6. Anything that would change behaviour is called out there as a
follow-up, not part of the first release.

---

## 1. Today's page

### 1.1 Inventory

One `ScrollViewer` holds a single 720 px column of 13 sections. Heights are estimates at 100 % scale and default text
size, with the usual state (one GPU, two engines, one paired device, pairing panel closed). "Need" is how often a
normal person needs it.

| # | Section (header key) | Lines | Height | What it does | Controls | Need |
|---|---|---|---|---|---|---|
| 0 | Title + result `InfoBar` | 9–14 | 60 | Page title; message line for results | 1 | – |
| 1 | General (`SettingsGeneralHeader`) + Reset | 16–37 | 200 | Start with Windows; free memory when idle (timeout) | 2 | once |
| 2 | Performance (`SettingsPerformanceHeader`) + Reset | 39–170 | 1,350 | Preset; max memory; keep free; run on (CPU/GPU); GPU memory; cores; priority; max processor use; ease off (fullscreen / battery / app busy); batch scheduling (pause on battery, pause when GPU busy, overnight only + start/end); "fits" summary | 17 | preset: once; rest: expert |
| 3 | Hardware (`SettingsHardwareHeader`) + Check again | 172–284 | 600 | Detected cards; NVIDIA offer bar; chat backend; generation backend; engine flavour downloads | 5 + list | once / expert |
| 4 | Media (`SettingsMediaHeader`) + Reset | 285–336 | 450 | Video encoder, codec, preset, rate mode, quality or bitrate | 6 | rarely |
| 5 | Notifications (`SettingsNotificationsHeader`) + Reset | 338–351 | 280 | Downloads, approvals, problems, devices | 4 | once |
| 6 | Engine downloads (`SettingsEnginesHeader`) | 353–404 | 450 | NVIDIA tip; optional engines list with Download | list | once |
| 7 | Home PC (`SettingsHomePcHeader`) | 406–441 | 350 | Where the AI runs; fallback; relay mode; use relay; Pair / Unpair | 6 | once (client PCs) |
| 8 | Other devices (`SettingsRemoteHeader`) | 443–514 | 750 (+300 with QR open) | Remote on/off; away-from-home relay; relay access key + rotate; devices may replace models; relay status; Pair a device (QR, copy link, cancel); device list (model control, take back, remove) | 9 + list | once, then rarely |
| 9 | Privacy (`SettingsPrivacyHeader`) + Reset | 515–527 | 150 | Send crash reports; What's sent link | 2 | once |
| 10 | Models folder (`SettingsModelsHeader`) + Reset | 528–552 | 220 | Folder path, Move, Cancel, progress | 3 | once |
| 11 | PC model for each app (`SettingsAppModelsHeader`) | 554–577 | 200 + 40 per app | Per-app model picker | list | rarely |
| 12 | Appearance (`SettingsAppearanceHeader`) + Reset | 579–594 | 450 | Theme, material, corners, density, text size, motion | 6 | once |

**Total:** about 5,300–5,900 px, 7–8 screens of scrolling on a 1080p laptop, about 60 interactive controls (24 in
Performance and Hardware alone).

### 1.2 Duplicates elsewhere

| Setting or action | Also on |
|---|---|
| Device list: Take back, Remove device | Devices page (Forget, Take back, Rename, Limits, Quiet hours) |
| Models folder | Home ("Change folder" in the no-space bar); Models page ("Open folder") |
| Where the AI runs (Home PC mode) | Home ("Change PC", "Run here") |
| Engine downloads | Twice on this page: section 3 (engine flavours) and section 6 (engines), plus the NVIDIA tip and the NVIDIA offer bar |
| Load / free memory now | Home (Load, Unload) |
| Tray | Only Open and Quit today (`TrayIcon.ShowMenu`); no settings duplicated |

### 1.3 Problems

1. **One endless page.** 13 sections in one column breaks guide 4.3 ("above 6 sections ... never one long page").
   The two things most people come for (performance, other devices) sit at screen 1 and screen 5.
2. **Expert controls drown the basics.** Performance shows 17 controls at once; no Basic/Advanced split, no search.
3. **Order follows the code, not the user.** Engine downloads split across two far-apart sections; Notifications
   between Media and Engines; Privacy and Models folder after Other devices; Appearance last.
4. **Inconsistent headers.** 7 sections have "Reset", 6 do not; Hardware puts "Check again" in that slot.
5. **Long help paragraphs.** 14 `*Help` lines, several 2–3 sentences (`SettingsRemoteHelp`,
   `SettingsRelayAdmissionHelp`, `SettingsAllowReplaceHelp`).
6. **Text buttons in columns.** Pair, Unpair, Rotate key, Copy link, Cancel, Move are stacked text buttons.
7. **No state.** The page never says whether the host runs, what is loaded, or whether other devices can connect, so
   nobody sees what a change did.
8. **One deep link.** `PendingSettingsSection` only knows `performance`.
9. **Two Narrator defects (logged, not layout):** `SettingsAllowReplace` HelpText says "replace an existing pairing"
   but the setting is about replacing models; `SettingsEaseOffAppBusy` HelpText says "Free memory" but ease-off
   lowers priority and processor use.
10. **Guide gap:** Appearance has no Accent choice (guide 4.3). Out of scope here; separate change.

---

## 2. What the best apps do

| App | Borrow | Avoid |
|---|---|---|
| Windows 11 Settings | Home page of live cards (recommended settings, device status, "Use Bluetooth" quick tiles) that drill into pages; `SettingsCard`/`SettingsExpander`; search that opens the page and flashes the row | Topics split over several pages via "Related settings" chains |
| Apple System Settings / Apple Home | Status summary at the top; master-detail drill-in; plain words; one tile per thing you own | Options buried two sheets deep |
| Tailscale | State first ("Connected · this device's name"); one plain switch per exposure | Security switches as tiny tray checkmarks with no explanation |
| 1Password | Security settings in plain sentences with a short "why"; Watchtower-style summary of what needs attention | Lock options scattered across pages |
| Raycast | Everything reachable from one search box; settings inline next to the thing they configure | Many tiny tabs for a small app |
| VS Code | Live-filtered search with highlight; `@modified` filter; coloured bar on changed settings; per-setting Reset | Raw IDs and JSON as the main path |
| Linear | `Ctrl+K` reaches every setting and action by name ("Change theme"); settings are short pages | Power-user vocabulary in the palette |
| LM Studio | One "Developer mode" switch reveals advanced load options; `Ctrl+,` | Three overlapping modes, merged in 0.4.0 because people got lost |
| Ollama desktop | Tiny settings: model location, context slider, one "Expose to the network" toggle | Everything else in environment variables |
| Jan / GPT4All / Msty | Hardware page listing detected GPUs; Advanced as its own last area | Model-parameter forms shown to everyone |
| Docker Desktop | Resource sliders with real numbers; "Resource Saver" as one friendly switch over expert limits | Tabs that disappear by mode |
| Open WebUI admin | Short per-topic pages | Save buttons; admin wording |
| Steam | Downloads and storage together | Dense legacy pages |

Sources: [Windows app settings guidelines](https://learn.microsoft.com/en-us/windows/apps/design/app-settings/guidelines-for-app-settings),
[SettingsCard](https://learn.microsoft.com/en-us/dotnet/communitytoolkit/windows/settingscontrols/settingscard),
[LM Studio modes](https://lmstudio.ai/docs/app/user-interface/modes), [LM Studio 0.4.0](https://lmstudio.ai/changelog/lmstudio-v0.4.0),
[Ollama FAQ](https://docs.ollama.com/faq), [Ollama context length](https://docs.ollama.com/context-length.md),
[Docker Desktop settings](https://docs.docker.com/desktop/settings-and-maintenance/settings/),
[VS Code settings](https://code.visualstudio.com/docs/configure/settings). Rows for Apple, Tailscale, 1Password,
Raycast, Linear, Jan, GPT4All, Msty, Open WebUI and Steam come from their public documentation and current builds as
commonly described; verify labels before quoting them publicly.

---

## 3. Three directions

### A. Search-first ("Ask Settings")

Settings opens on one big search box and a short list of recent and suggested settings. Typing filters every setting
live (Raycast, Linear, VS Code). Each result is the real control, inline, so you change it without leaving the list.
Browsing is a secondary "All settings" list grouped by topic.

```
+--------------------------------------------------------------------+
|  [ Search settings or type what you want: "faster", "phone" ]     |
|                                                                    |
|  Recently changed                                                  |
|   Performance                        [ Balanced            v ]     |
|   Let other devices use this PC      (  On  )                      |
|  Suggested                                                         |
|   Free up memory when idle           [ After 15 min        v ]     |
|                                                                    |
|  Browse all settings >                                             |
+--------------------------------------------------------------------+
typing "relay" ->
|   Also reach this PC away from home  ( Off )   Other devices       |
|   Relay access key                   ( Off )   Other devices       |
```

- **Pros:** fastest for people who know what they want; scales to any number of settings; the same index powers
  `Ctrl+K` later; very small screens work.
- **Cons:** a blank box gives no overview and no state; people who don't know the words ("backend", "relay") can't
  find things; inline controls out of context lose their neighbours (relay key means nothing without relay); hard to
  make pairing and folder moves feel at home in a result list.

### B. Live status home with drill-in ("Your AI at a glance")

Settings opens on a home of 6 live cards, one per thing the person owns: this PC's AI, Speed and memory, Models and
storage, Other devices, Look and feel, Privacy. Each card states its current state in a plain sentence and holds at
most one quick control (Apple Home, Tailscale, 1Password, Windows 11 Settings Home). Clicking a card drills into its
page; expert options sit in a collapsed "Fine-tune" section at the bottom of each page. A search box sits on top of
the home.

```
+--------------------------------------------------------------------+
| Settings                             [ Find a setting  Ctrl+F ]    |
| +---------------------------+  +---------------------------+       |
| | This PC's AI       (o) On |  | Speed and memory          |       |
| | Running. Qwen 3 8B is     |  | Balanced. Up to 12 GB,    |       |
| | loaded. Starts with Win.  |  | eases off for games.      |       |
| |                        >  |  | [ Balanced v ]         >  |       |
| +---------------------------+  +---------------------------+       |
| | Other devices      ( Off )|  | Models and storage        |       |
| | No devices can use this   |  | 3 models, 18 GB on D:\AI  |       |
| | PC.            [+ Pair] > |  |                        >  |       |
| +---------------------------+  +---------------------------+       |
| | Look and feel             |  | Privacy                   |       |
| | System theme, Mica        |  | Crash reports are on      |       |
| +---------------------------+  +---------------------------+       |
```

- **Pros:** state first (guide principle 6); the page explains itself to a new user; quick controls cover the 80 %
  case without drilling; every card is a natural deep-link target for Home, the tray pop-up and notifications;
  plain sentences replace headers nobody understands.
- **Cons:** one more click for expert settings; sentences must be built from live values (localisation with ICU
  plurals); cards need live data (placeholders until it arrives).

### C. Task-based with guided setup ("What do you want to do?")

Settings opens on a list of goals: "Make replies faster", "Use this PC's AI from my phone", "Free up disk space",
"Keep my PC quiet while gaming", "Change how it looks". Each opens a short guided flow (2–4 steps) that sets the
relevant options with a live preview, ending on a summary. A one-time "Set up this PC" flow runs the same steps in
order. A plain "All settings" list remains for everything else.

```
+--------------------------------------------------------------------+
| What do you want to do?                                            |
|  [>> Make replies faster      ]  [ Use AI from my phone       ]    |
|  [ Keep my PC quiet in games  ]  [ Free up disk space         ]    |
|  [ Change how it looks        ]  [ Set up this PC again       ]    |
|                                                                    |
|  All settings >                                                    |
+--------------------------------------------------------------------+
"Keep my PC quiet in games" ->
|  Step 1 of 2   When a game is fullscreen, the AI should:           |
|   (o) Slow down and use less processor   ( ) Keep full speed       |
|   Preview: replies take about 2x longer while you play.            |
|                                         [Back]  [Next]             |
```

- **Pros:** friendliest for non-technical people; previews show the effect before it applies (guide principle 5);
  the setup flow can replace parts of first run.
- **Cons:** flows are new behaviour, not a layout change (they would need new wording for each step and more
  strings); experts hate being walked through; every new setting needs a decision about which task owns it; the most
  effort and the most to localise; conflicts with the rule that settings apply live without a wizard.

### Recommendation: B, with A's search and C's task chips

**Direction B** is the backbone: it fixes the length, puts state first, keeps every setting where a normal person
expects it, and stays a layout change. From **A** it takes the search box (one index, later reused by `Ctrl+K`). From
**C** it takes only the cheap part: a row of task chips on the home ("Make replies faster", "Use from my phone",
"Free up space", "Quiet while gaming") that are deep links into the right page and card, not wizards. The guided
"Set up this PC" flow is parked for the first-run redesign (owner question 3).

---

## 4. The recommended design in detail

### 4.1 Structure

- Settings stays one page in the main `NavigationView` footer; `MainWindow` is unchanged.
- **Level 1, Settings home:** search box, task chips, 6 status cards (2 columns ≥ 900 px, 1 column below).
- **Level 2, topic page:** drill-in with a breadcrumb ("Settings > Speed and memory"), Back (`Alt+Left`, mouse back
  button, `Backspace` outside text boxes). Basic cards first, then a collapsed **Fine-tune** expander for expert
  settings, then the page's **Restore defaults**.
- Each topic page is a `UserControl` bound to the same `SettingsViewModel` instance the page owns today, so
  view-model lifetime, `OnNavigatedTo/From` and polling stay as they are. Drill-in is a content swap inside the page
  (24 px slide on the settle token), not a `Frame` navigation, so the main nav selection never changes.

### 4.2 Mapping: every current setting

| Home card → page | Card on the page | Setting (resource key) | Tier |
|---|---|---|---|
| **This PC's AI** | Startup | Start with Windows (`SettingsStartWithWindows`) | Basic (also the quick control on the home card) |
| | Memory when idle | Free up memory when idle (`SettingsIdle`) | Basic |
| | Notifications | Downloads, Approvals, Problems, Devices (`SettingsNotify*`) | Basic (one expander) |
| | Use a home PC (client PCs only, as today) | Where the AI runs, fallback, relay mode, use relay, Pair / Unpair (`SettingsHome*`) | Basic |
| **Speed and memory** | Performance | Preset (`SettingsPreset`) + "fits" summary (`FitText`) | Basic (quick control on home) |
| | Ease off | Fullscreen / battery / app busy (`SettingsEaseOff*`) | Basic |
| | Fine-tune: memory | Max memory (`SettingsMemory`), keep free (`SettingsKeepFree`) | Fine-tune |
| | Fine-tune: processor and graphics | Run on (`SettingsRunOn`), GPU memory, cores, priority, max processor use (`SettingsGpuMemory`, `SettingsCores`, `SettingsPriority`, `SettingsCeiling`) | Fine-tune |
| | Fine-tune: batch jobs | Pause on battery / when GPU busy, overnight only + times (`SettingsBatch*`) | Fine-tune |
| | Graphics cards and engines | Detected cards + Check again, NVIDIA offer bar, engines list, engine flavours list (adjacent), NVIDIA tip | Basic |
| | Fine-tune: backends | Chat backend, generation backend (`SettingsChatBackend`, `SettingsGenerationBackend`) | Fine-tune |
| **Models and storage** | Models folder | Folder, Move, Cancel (`SettingsFolder`, `SettingsMove*`) | Basic |
| | Fine-tune: PC model for each app | Per-app rows (`SettingsAppModelsHeader`) | Fine-tune |
| | Video output | Encoder, codec (`SettingsMediaEncoder`, `SettingsMediaCodec`) | Basic |
| | Fine-tune: video quality | Preset, rate mode, quality, bitrate (`SettingsMedia*`) | Fine-tune |
| **Other devices** | Let other devices use this PC | Remote on/off (`SettingsRemoteEnabled`, quick control on home) + Pair a device (QR panel) | Basic |
| | Paired devices | Device rows (model control, take back, remove) + "Manage on Devices page" link | Basic |
| | Fine-tune: away from home | Relay, access key + Rotate, relay status (`SettingsRemoteRelay`, `SettingsRelayAdmission`, `SettingsRotateRelayKey`) | Fine-tune |
| | Fine-tune: model control | Devices may replace models (`SettingsAllowReplace`) | Fine-tune |
| **Look and feel** | Theme, Material, Corners, Density, Text size, Motion (`SettingsTheme` … `SettingsMotion`) | all Basic (guide principle 11: every visual default stays adjustable here) | Basic |
| **Privacy** | Crash reports | Send crash reports + What's sent (`SettingsCrashReports`, `CrashWhatsSent`) | Basic |

Media sits under "Models and storage" because its only settings shape output files; if the owner prefers, it becomes a
seventh card ("Video") with no other change. About stays its own nav page; the home footer links to it.

### 4.3 Home card sentences

Built from values the view models already hold; each is one full-sentence resource string with ICU plurals, never
concatenated fragments. Examples:

| Card | Sentence (en) | Quick control |
|---|---|---|
| This PC's AI | "Running. {model} is loaded." / "Running. No model is loaded." / "Stopped." / "Using your home PC, {name}." | Start with Windows toggle |
| Speed and memory | "{preset}. Up to {memory} for AI." + "Eases off for games." when set | Preset ComboBox |
| Models and storage | "{count, plural, one {# model} other {# models}}, {size} in {folder}." | none |
| Other devices | "Off. No other device can use this PC." / "On. {count, plural, one {# device} other {# devices}} paired." | Remote toggle + **Pair** (icon + label) |
| Look and feel | "{theme} theme, {material}." | none |
| Privacy | "Crash reports are on." / "... off." | none |

Status words always come with an icon (tick, pause, warning); colour never alone; accent never used for status.
Values that are not ready show "…" and fade in without moving the layout (guide 4.7).

### 4.4 Task chips (deep links, not wizards)

26 px chips, icon + 1–3 words, tooltip with the full sentence:

| Chip | Opens |
|---|---|
| Faster replies | Speed and memory > Performance card, preset focused |
| Use from phone | Other devices > Let other devices use this PC, Pair focused |
| Free up space | Models and storage > Models folder (and the Models page link) |
| Quiet in games | Speed and memory > Ease off expander opened |

### 4.5 Search

- `AutoSuggestBox` on the home and in every page's header; `Ctrl+F` / `Ctrl+E` focus it.
- Index: a static table (`SettingsSearchIndex.cs`): entry → page, anchor, tier, and the resource keys whose localised
  text is matched (header, description, HelpText), plus a few synonym keys per page ("phone", "faster", "space",
  "relay"). Rebuilt on language change.
- Results (up to 8): "Setting name · Page". Enter opens the page, opens Fine-tune if needed, scrolls the card into view
  and runs a 1.2 s accent-tint highlight. Reduced motion: no scroll animation, a static 2 px border for 2 s.
- No match: "No setting called "xyz". Try other words, or browse the cards." (no dead end).

### 4.6 Restore defaults, modified marker, deep links

- **Restore defaults** at the bottom of each page: icon button (`Undo` glyph) + label, tooltip "Restore this page's
  settings to their defaults". Reuses today's `Reset*Command`s. Pages with nothing resettable show none.
- A small "Changed" chip on a home card when any setting under it differs from default; HelpText "Some settings here
  are changed from their defaults".
- `PendingSettingsSection` extends from `performance` to `page` and `page/anchor` (`speed`, `speed/easeoff`,
  `devices/pair`, `models/folder`, `privacy/crash` …). `performance` keeps working as an alias. Wired from Home
  ("Change folder", "Change PC"), the NVIDIA tip, and later the tray pop-up and notifications.

### 4.7 Wireframes: the three key screens

**1. Settings home (wide, ≥ 900 px)**

```
+--------------------------------------------------------------------------------+
| Settings                                       [ Find a setting     Ctrl+F ]   |
| [Faster replies] [Use from phone] [Free up space] [Quiet in games]             |
|                                                                                |
| +-------------------------------------+  +-------------------------------------+
| | [cpu] This PC's AI         (v) On   |  | [gauge] Speed and memory   Changed  |
| | Running. Qwen 3 8B is loaded.       |  | Balanced. Up to 12 GB for AI.       |
| | Start with Windows        ( On )  > |  | Eases off for games.                |
| |                                     |  | Performance [ Balanced      v ]  >  |
| +-------------------------------------+  +-------------------------------------+
| | [phone] Other devices               |  | [box] Models and storage            |
| | Off. No other device can use this   |  | 3 models, 18 GB in D:\AI\Models.    |
| | PC.                                 |  |                                  >  |
| | Allow  ( Off )   [+ Pair]         > |  |                                     |
| +-------------------------------------+  +-------------------------------------+
| | [brush] Look and feel               |  | [shield] Privacy                    |
| | System theme, Mica.              >  |  | Crash reports are on.            >  |
| +-------------------------------------+  +-------------------------------------+
|                                                    (i) About Portal AI Host      |
+--------------------------------------------------------------------------------+
```

Narrow (< 900 px): one column, chips wrap; below 500 px quick controls drop under the sentence.

**2. Speed and memory (drill-in)**

```
+--------------------------------------------------------------------------------+
| < Settings  >  Speed and memory                 [ Find a setting     Ctrl+F ]  |
|                                                                                |
| +----------------------------------------------------------------------------+ |
| | [gauge] Performance                                 [ Balanced         v ] | |
| |         Fits: Qwen 3 8B runs fully in memory.                          (i) | |
| +----------------------------------------------------------------------------+ |
| | [game] Ease off when                                                  [v]  | |
| |         [x] a game is fullscreen  [x] on battery  [ ] an app is busy       | |
| +----------------------------------------------------------------------------+ |
| | [chip] Graphics cards and engines                          [Check again]   | |
| |         NVIDIA RTX 4070 (12 GB)   ·  Engines: 2 ready, 1 to download  [v]  | |
| +----------------------------------------------------------------------------+ |
| | Fine-tune                                                             [>]  | |
| +----------------------------------------------------------------------------+ |
|                                                     [Undo] Restore defaults    |
+--------------------------------------------------------------------------------+
Fine-tune opened:
| |  Memory        Max memory for AI       [----o-----]  12 GB            (i) | |
| |                Keep free for Windows   [--o-------]   4 GB            (i) | |
| |  Processor     Run on                  [ Automatic        v ]         (i) | |
| |  and graphics  Graphics memory         [------o---]   6 GB                | |
| |                Processor cores         [-------o--]   8                   | |
| |                Priority                [ Below normal     v ]         (i) | |
| |                Maximum processor use   [--------o-]  80 %             (i) | |
| |  Batch jobs    [x] Pause on battery   [x] Pause when GPU busy             | |
| |                [ ] Overnight only  from [23:00 v] to [06:00 v]            | |
| |  Backends      Chat [ Automatic v ]   Generation [ Automatic v ]      (i) | |
```

**3. Other devices (drill-in)**

```
+--------------------------------------------------------------------------------+
| < Settings  >  Other devices                    [ Find a setting     Ctrl+F ]  |
| +----------------------------------------------------------------------------+ |
| | [phone] Let other devices use this PC's AI                     (  On  )    | |
| |         Your phone or laptop on this home network, after pairing.     (i)  | |
| |         [+ Pair a device]                                                  | |
| |   +-- while pairing ----------------------------------------------------+  | |
| |   | 1. Open Portal AI on the device  2. Scan this code  3. Confirm here |  | |
| |   | [ QR 220 x 220 ]            [Copy link]  [x Cancel]                 |  | |
| |   +---------------------------------------------------------------------+  | |
| +----------------------------------------------------------------------------+ |
| | Paired devices (2)                              Manage on Devices page >   | |
| |  [phone]  Pixel 9       Model control ( Off )   [Take back] [Remove]       | |
| |  [laptop] Surface Go    Model control (  On )   [Take back] [Remove]       | |
| +----------------------------------------------------------------------------+ |
| | Fine-tune                                                             [>]  | |
| |   Also reach this PC away from home      ( Off )                      (i)  | |
| |   Relay access key                       ( Off )   [Rotate key]       (i)  | |
| |   Relay: not connected                                                     | |
| |   Devices may replace models             ( Off )                      (i)  | |
| +----------------------------------------------------------------------------+ |
|                                                     [Undo] Restore defaults    |
+--------------------------------------------------------------------------------+
```

Empty device list (guide 4.7): 48 px muted glyph, "No devices paired yet", one line, **Pair a device**.

### 4.8 Keyboard, narrow window, high contrast, accessibility

- **Keyboard:** home tab order = search → chips → cards (reading order, left to right, top to bottom; each card is
  one tab stop, its quick control the next) → About link. Arrow keys move between cards. Enter drills in and puts
  focus on the first card of the page; `Alt+Left` / `Backspace` returns and restores focus to the card it came from.
  `Ctrl+1…6` open pages directly; `Esc` in search clears it, a second `Esc` returns focus to the content.
- **Narrow window:** see 4.7; breadcrumb collapses to "< Back"; all labels wrap to 2 lines before trimming; no fixed
  widths (`MinWidth`/`MaxWidth` only).
- **High contrast:** every brush is a `ThemeResource`; cards drop fills and use system-colour borders; the search
  highlight becomes a 2 px `SystemColorHighlightColor` border; status icons plus words carry state. All four
  contrast themes checked.
- **Narrator:** each home card is a button whose Name is its title and whose HelpText is its sentence ("Other
  devices. Off. No other device can use this PC."); the quick control inside has its own Name (existing keys).
  Changed chip reads "changed from default". Breadcrumb reads "Settings, Speed and memory". Every (i) button: "More
  about <setting>". Search count, Restore and drill-in announce through a polite live region. Existing
  `AutomationProperties` keys stay.
- **Motion:** drill-in 24 px slide + fade on the settle token (≤ 433 ms in, ≤ 290 ms back); Fine-tune expander
  clip-animates height and rotates its chevron; card hover/press on the fast token; sentence values cross-fade when
  they change. Reduced motion or the app's Motion = Off (read live): instant swap or ≤ 100 ms fade, static highlight.
- **Buttons:** every command is icon + 1–3 words or icon-only with tooltip and Name; details in tooltip and
  HelpText; one accent button per page at most (none on the home).

---

## 5. Why not the others (summary)

| | A Search-first | **B Status home (chosen)** | C Task flows |
|---|---|---|---|
| Overview and state | none | **yes, live** | partial |
| New users | weak (needs words) | **good** | best |
| Experts | best | **good (search + Fine-tune)** | weak |
| Layout-only change | yes | **yes** | no (new flows) |
| Effort | ~22 h | **~34 h** | ~55 h |
| Localisation | ~15 keys | **~40 keys** | ~110 keys |

---

## 6. Behaviour vs. move

### 6.1 Pure moves

Every setting in 4.2 keeps its binding, command, stored key, default and strings; only its page and card change. The
two engine-download lists stay as two lists, now adjacent.

### 6.2 Same behaviour, different presentation

| Item | Today | Proposed |
|---|---|---|
| Section headers + "Reset" hyperlinks | 13 subtitles, 7 resets | 6 home cards; one **Restore defaults** per page (same `Reset*Command`s) |
| Long help paragraphs (`SettingsRemoteHelp`, `SettingsRelayAdmissionHelp`, `SettingsAllowReplaceHelp`, `SettingsEaseOffHelp`, `SettingsBatchHelp`, `SettingsCeilingHelp`, `SettingsMemoryHelp`) | Under the control | First sentence stays as the card description; the full text moves into an (i) `TeachingTip`; text unchanged |
| Pair / Unpair / Rotate / Copy link / Cancel / Move | Stacked text buttons | Icon + label, grouped in one row |
| Hardware "Check again" | In the section header | Inside the Graphics cards card |
| Result `InfoBar` | Top of the long page | Top of the current page |
| Three quick controls on home cards (Start with Windows, Performance preset, Remote on/off) | Only in their section | Same bindings shown a second time on the card; one source of truth |

### 6.3 Real behaviour changes (step 4 only, each reviewed)

1. Undo for Restore defaults (snapshot, "Speed settings restored · Undo" for 10 s, guide 4.10).
2. Restore defaults for the Other devices toggles (never touches pairings).
3. Fix the two wrong HelpText strings (1.3 item 9), 20 languages.
4. Remember Fine-tune open state per page (new local settings key).

Nothing is renamed or removed; nothing is hidden without a search path to it.

---

## 7. Staged plan

Each step ships alone and leaves the app usable if the next never lands.

| Step | What | Files | Effort | Risk | Verify |
|---|---|---|---|---|---|
| **1. Split into pages** | Cut today's 13 sections into 6 topic `UserControl`s with the same bindings (typed `ViewModel` property); simple home list of 6 buttons (titles only); drill-in + breadcrumb + Back; `PendingSettingsSection` for every page with `performance` alias. No Fine-tune yet. | `Pages/SettingsPage.xaml(.cs)`; new `Pages/Settings/AiSettings`, `SpeedSettings`, `ModelsSettings`, `DevicesSettings`, `LookSettings`, `PrivacySettings` (`.xaml` + `.cs`); `MainWindow.xaml.cs` (`PageArgs`); `Strings/*/Resources.resw` | 10 h | Medium: code-behind handlers (`OnTakeBack`, `OnRemoveDevice`, `OnModelControlToggled`, `OnCopyPairingLink`, folder `LostFocus`/`KeyDown`, NVIDIA tip, QR image) move with their markup | Build; new `scripts/check-settings-uia.ps1` (private `%TEMP%` copy, own data root, off-screen, no injected input, closes in `try/finally`, PASS/FAIL to a file): 6 entries on home, each page's controls present and named, every control from 1.1 found exactly once |
| **2. Cards, Fine-tune, Restore** | Settings-card style; Fine-tune expander per page; icon + label button groups; help into (i) tips; Restore defaults per page; devices empty state | Topic controls; `App.xaml` card styles; `Strings` | 8 h | Low–medium: long German strings, RTL, `TeachingTip` focus return | UIA: Fine-tune collapsed by default (`ExpandCollapsePattern`), every (i) named, Restore reachable by keyboard; pseudo-loc build without clipping |
| **3. Live home** | Status cards with sentences and quick controls, Changed chip, task chips, search index and highlight, deep links from Home and the NVIDIA tip | `SettingsPage.xaml(.cs)`; new `Pages/Settings/SettingsHome.xaml(.cs)`, `SettingsSearchIndex.cs`; `ViewModels/SettingsViewModel.cs` (card sentences); `HomePage.xaml.cs`; `Strings` | 10 h | Medium: live values must never stall the UI thread (placeholders, off-thread reads); index drift, guarded by a unit test that every `Header` `x:Uid` under `Pages/Settings/` is indexed | Index unit test; UIA: search "relay" gives 2 results and opens Other devices > Fine-tune with focus on the toggle; card HelpText matches the live state; live region announces counts. On-screen once testing resumes: light, dark, one high-contrast theme, 100/150/200 %, 200 % text, narrow, reduced motion |
| **4. Behaviour follow-ups** (optional) | 6.3 items | `ViewModels/SettingsViewModel*.cs`; topic controls; `Strings` | 6 h | Medium: restore snapshot must cover every setting on the page; destructive-code gate reads reset paths (settings only, never user files) | Unit tests: restore then Undo returns every value |

**Total: 34 h** (28 h for steps 1–3, the redesign itself; 6 h for step 4).

---

## 8. Localisation (20 languages)

| | New keys | Notes |
|---|---|---|
| Reused | ~250 of 261 `Settings*` keys | All control headers, descriptions, HelpText; old section headers become card titles where they fit (Performance, Privacy, Other devices, Notifications) |
| Page and card titles | 4 ("This PC's AI", "Speed and memory", "Models and storage", "Look and feel") + automation names | ~8 entries |
| Card sentences (ICU plurals) | ~12 | Section 4.3 |
| Task chips + tooltips | 8 | |
| Shell (search placeholder, no match, result count, Back, Fine-tune, Restore defaults + tooltip, Changed, "More about {0}", "Manage on Devices page", "About Portal AI Host", synonyms) | ~14 | |
| Devices empty state | 2 | |
| Step 4 HelpText fixes | 2 changed | |
| Retired after step 2 | up to 7 `SettingsReset*` texts | optional cleanup |

**About 40 new keys × 20 languages ≈ 800 translated strings** (about 900 words per language). Estimate 2 h for the
English keys and the existing pipeline, plus a length review (German, Finnish) and an RTL check (Arabic). Pseudo-loc
build before step 2 ships.

---

## 9. Owner questions

1. **Home layout: live status cards (recommended) or a plain list of 6 topics?** Recommended: live cards with one
   quick control each; the plain list is step 1's interim state and can stay if the cards feel busy.
2. **Media: inside "Models and storage" (recommended) or its own seventh card "Video"?** Recommended: inside, because
   it only shapes output files and is rarely changed; promote it when voice settings arrive.
3. **Guided "Set up this PC" flow: park it for the first-run redesign (recommended), or build it with Settings?**
   Recommended: park it. It is new behaviour, roughly 20 more hours and 70 more keys per language; the task chips cover
   the same entry points now.
