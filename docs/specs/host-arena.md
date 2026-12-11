# Portal AI Host — Wave F Spec: `host-arena` (Side-by-Side Model Comparison & Local Voting)

- **Status:** Draft specification (for coordinator review prior to implementation)
- **Roadmap item:** Wave F — `host-arena`
- **Target repository:** `PortalAIHost`
- **Spec branch:** `fleet/host-spec-arena`
- **Future implementation branch:** `fleet/host-arena` (after spec approval)
- **Signed catalogue rule:** This feature never modifies `catalogue/catalogue-gen.json*`, `catalogue/catalogue.json*`, or `catalogue/catalogue-upscale.json*`.

> **Assumption convention:** Every threshold, default, or future integration point not yet backed by existing `PortalAIHost` code is explicitly marked `ASSUMPTION`.

---

## 1. Goal & Scope

`host-arena` adds a local-first, side-by-side model comparison workflow to **Portal AI Host** so the PC owner can compare two models on the exact same prompt, inspect real speed and memory telemetry, vote on which output they prefer, and build a private per-task leaderboard on their own PC.

### Core capabilities
1. **Side-by-side comparison** for chat models and image models — either named or in **Blind mode ("Model A / Model B")** with reveal-after-vote.
2. **Adaptive execution**: runs both models in **parallel** when memory and backend topology allow (dual local slots, Wave D multi-model pool, or external/LAN/paired-PC backends), and automatically falls back to **sequential** execution when local hardware can hold only one loaded model at a time.
3. **Local voting & Elo/win-rate ledger**: stores votes (`Left better`, `Right better`, `Tie`, `Both bad`) and optional task categories strictly inside the host's own `DataRoot` — viewable, exportable as JSON or CSV, and clearable anytime.
4. **"Auto-pick best model per task" suggestion**: once enough votes accumulate in a category, surfaces a non-intrusive suggestion banner asking whether to set the preferred model as default. **The host never switches the default silently; the user always confirms.**
5. **Feedback & learning**: integrates local-first Arena learning with the fleet-wide feedback loop.

### Explicit non-goals
- No public leaderboard, no cloud voting, no automatic upload of prompts, replies, images, or vote history.
- No multi-turn chat product inside Arena (Arena is a single-prompt comparison bench, matching `TryItViewModel`'s design intent).
- No silent mutation of `active-models.json` or any signed catalogue file.

---

## 2. Grounding in Existing `PortalAIHost` Architecture

Every route, service, UI surface, and storage path in this spec maps to verified components in `PortalAIHost`:

| Area | Existing code / route | Role in `host-arena` |
|---|---|---|
| Try It UI & ViewModel | `src/PortalAIHost.App/Pages/TryItPage.xaml`, `TryItPage.xaml.cs`, `src/PortalAIHost.App/ViewModels/TryItViewModel.cs`, `src/PortalAIHost.App/Services/TryItText.cs` | Hosts the `Single` / `Compare` mode toggle, side-by-side cards, thinking/answer split (`TryItText.Split`), and prompt composer. |
| Navigation & Chrome | `src/PortalAIHost.App/MainWindow.xaml` (`NavTryIt`, `MenuFeedback`, `PaletteInput`) | Reuses `NavTryIt` (no extra top-level nav clutter) and adds a Command Palette (`Ctrl+K`) entry to open Compare mode directly. |
| Control Pipe (streaming) | `src/PortalAIHost.Service/ControlHandler.cs` (`TryItBatcher`), `src/PortalAIHost.App/Services/PipeHostControl.cs` (`TryItAsync`), `src/Portal.AiHost.Contracts/ControlMessages.cs` (`TryItRequest`, `TryItChunkEvent`, `TryItDone`) | Pattern for batched 40 ms streaming pushes (`RunId`, `Seq`, `Content`, `Reasoning`) and completion stats (`FirstTokenMs`, `TotalMs`, `WaitMs`, `Tokens`, `TokensPerSecond`, `Cancelled`). |
| Chat HTTP route | `POST /v1/chat/completions` (`Routes.ChatCompletions` in `src/Portal.AiHost.Contracts/Constants.cs`) | Underlying chat pipeline used by `AiHostRuntime.TryItStreamAsync` and external/remote chat routing. |
| Image HTTP routes | `POST /host/image/jobs` (`Routes.ImageJobs`), `GET /{id}`, `DELETE /{id}`, `GET /{id}/result`, `GET /{id}/preview` (`GenerationJobRequest`, `GenerationJobStates`, `GenerationStages` in `GenerationDtos.cs`) | Runs image comparisons for installed image models (`ModelKinds.Image`). |
| Memory & Slots | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Memory.cs` (`CanReserve`, `BuildMemoryBudget`, `EngineMemoryStatus`), `ModelSlots` (`chat`, `chat.2`) in `Constants.cs`, `src/Portal.AiHost.Server/ModelControl.cs` | Determines whether two local models fit concurrently and reports per-slot RAM/VRAM usage. |
| External & LAN Backends | `src/Portal.AiHost.Core/Backends/ExternalBackendHub.cs` (`IsRemoteModel`, `FallbackToLocal`, `HealthCheckInterval`) | Exposes "Works with" local and LAN backends (e.g. Ollama, LM Studio, other `/v1/chat/completions`-compatible servers) as Arena candidates that can run in parallel with a local model. |
| Paired PC / Client Mode | `src/Portal.AiHost.Core/Remote/Client/RemoteBackend.cs`, `RemoteHostLink.cs` | Exposes models on a paired PC when the host is linked. *Note:* A multi-peer `PeerHostHub` does not exist in `PortalAIHost` today (`ASSUMPTION`: if a future multi-peer `PeerHostHub` is introduced, Arena's candidate resolver will query it through the same `IArenaTargetProvider` seam). |
| Local Data Root | `src/PortalAIHost.Service/HostPaths.cs` (`HostPaths.Resolve`, `DataRoot`, `PORTALAIHOST_TEST_DATA_ROOT`, `.portal-ai-host-test-root`) | Root folder for `arena/votes.jsonl`, `arena/ratings.json`, and `arena/preferences.json`. |
| Settings & Atomic Persistence | `src/Portal.AiHost.Core/Settings/SettingsStore.cs`, `AtomicFile.cs`, `HostShell.ActiveModelsPath` (`active-models.json`), `HostShell.ActivateAsync` | Atomic temp-flush-replace writes, `schema_version` checks, and explicit default-model activation. |
| Localization & Direction | 20 `Resources.resw` files under `src/PortalAIHost.App/Strings/<locale>/`, `UiDirectionRule.cs` (`ar-*` RTL) | All new labels, tooltips, and accessibility names localized across all 20 locales using the `.resw` middle-block rule. |

---

## 3. Side-by-Side Comparison Flow

### 3.1 Candidate Model Selection
Arena builds its selectable model list from three sources (filtered by active modality: **Chat** or **Image**):
1. **Local installed models** from the host's model store (complete, undamaged models of `ModelKinds.Chat` or `ModelKinds.Image`).
2. **External / LAN backend models** from `ExternalBackendHub` when "Use apps I already have" (`ExternalBackendHub.Enabled`) is on (chat modality in v1; image external backends if exposed later — `ASSUMPTION`).
3. **Paired-PC models** via `RemoteHostLink` when connected in client mode (or future `PeerHostHub`, `ASSUMPTION`).

Users pick **Left model** and **Right model** from two dropdowns, or toggle **Blind mode**:
- **Named mode (default off or toggleable — `ASSUMPTION`: default `Blind = Off` on first open, persisted in `arena/preferences.json`):** shows the selected model names and backend badges (e.g. `Local`, `LAN`, `Paired PC`) in each column header.
- **Blind mode ("Model A / Model B"):**
  - Users can either let Arena pick two random eligible models or choose two specific models and hide which side is which.
  - Before each run, Arena assigns the two targets to Left ("Model A") and Right ("Model B") using `System.Security.Cryptography.RandomNumberGenerator.GetInt32(2)`.
  - While streaming and until the user votes (or clicks **Reveal without voting**), both column headers show only `Model A` and `Model B`. Backend source badges, exact file names, and model-specific memory sizes that would fingerprint the model are masked until reveal (live status shows neutral `Running…` / `Done`, and full telemetry + identity appear immediately upon vote or reveal). `ASSUMPTION`: Showing TTFT and tokens/sec before voting is acceptable as long as model name, backend origin, and VRAM footprint remain hidden until reveal; alternatively, users can toggle "Hide speed until reveal" (`ASSUMPTION`, default off so speed is part of the comparison).

### 3.2 Execution Modes: Parallel vs. Sequential

Arena inspects the two selected targets and current memory budget (`AiHostRuntime.BuildMemoryBudget` and `AiHostRuntime.CanReserve`) before starting:

1. **Parallel execution** is chosen automatically when any of the following holds:
   - Target A is local and Target B is served by `ExternalBackendHub` (loopback or LAN) or `RemoteHostLink` (or vice versa).
   - Target A and Target B are served by two distinct external/LAN backends.
   - Both targets are local and the memory planner (`CanReserve`) confirms both fit concurrently — either via `ModelSlots.Second(ModelKinds.Chat)` (`chat.2`) or, once Wave D (`host-multi-model`) lands, via the multi-model resident pool (`ASSUMPTION`: Wave D default 70% GPU-visible memory budget).
   - Both streams/jobs launch concurrently; tokens and progress update independently in each column.

2. **Sequential execution** is chosen automatically when both targets are local and `CanReserve` indicates insufficient RAM/VRAM to hold both simultaneously:
   - The UI shows a concise status chip: `Sequential (1 model at a time)` (tooltip explains that both models will run one after the other to stay within memory limits).
   - **Blind-mode order randomization:** In blind mode, Arena also randomizes whether Left or Right runs first (`RandomNumberGenerator.GetInt32(2)`), so "which side started first" cannot leak model identity when comparing a currently loaded model against an unloaded one.
   - **Non-destructive active-model restoration:** Before swapping the local engine to run a non-active Arena model, the host snapshots the user's current active model ID from `HostShell.ActiveModelsPath` (`active-models.json`). When the comparison finishes, is cancelled, or errors, the host restores the original active model binding (without touching `active-models.json` on disk) so Arena never silently changes the host's default model.

3. **Cancellation & Ease-Off:**
   - Clicking **Stop** (`Escape`) sends `ControlTypes.ArenaCancel` (cancelling both active chat streams or issuing `DELETE /host/image/jobs/{id}` for both image jobs). Partial outputs remain visible with a `Stopped` badge; voting is disabled on incomplete/cancelled runs.
   - Respects host `ease-off` and `pause_media_jobs_while_gaming` (`GenerationPausedReasons.PausedForGame`), surfacing the existing paused status rather than fighting the user's game for GPU.

### 3.3 Modalities & Pipe / API Contracts

#### Chat comparison
- New control-pipe messages in `Portal.AiHost.Contracts/ControlMessages.cs` (mirroring `TryItStream` / `TryItCancel` / `EventTryItChunk`):
  - `arena.run` (`ControlTypes.ArenaRun`) with `ArenaRunRequest`: `ComparisonId`, `Prompt`, `Category`, `Blind`, `LeftTarget` (`ModelId`, `Source`: `local` | `external` | `remote`), `RightTarget`, optional `MaxTokens` / `Temperature` (`ASSUMPTION`: identical sampling parameters sent to both sides for fair comparison).
  - `event.arena_chunk` (`ControlTypes.EventArenaChunk`) carrying `ComparisonId`, `Side` (`left` | `right`), `Seq`, `Content`, `Reasoning`. Batched at 40 ms like `TryItBatcher`.
  - `event.arena_side_done` (`ControlTypes.EventArenaSideDone`) carrying `ComparisonId`, `Side`, `FirstTokenMs`, `TotalMs`, `WaitMs`, `Tokens`, `TokensPerSecond`, `RamBytes`, `VramBytes`, `MemorySource` (`local` | `external` | `remote`), `FinishReason`, `Cancelled`, `Error`.
  - `arena.cancel` (`ControlTypes.ArenaCancel`) with `ComparisonId`.
- Internally, each side invokes the same chat execution path as `/v1/chat/completions` (`AiHostRuntime` for local, `ExternalBackendHub` for external/LAN, `RemoteBackend` for paired PC).

#### Image comparison
- Dispatches two `GenerationJobRequest` calls to the host's image job pipeline (`POST /host/image/jobs` / internal equivalent), sharing the same `Prompt`, `NegativePrompt`, `Width`, `Height`, and (when the user enables "Match seed", `ASSUMPTION`: default on) the same resolved `Seed`.
- Streams stage progress (`GenerationStages`: `loading`, `encoding`, `sampling`, `decoding`, `saving`) to each column, then displays the resulting PNG/JPEG side by side from `GET /host/image/jobs/{id}/result` (temporary preview held in memory or host temp cache, cleaned up on Clear/exit — never written to the user's Pictures folder unless the user explicitly clicks **Save image**).

### 3.4 Per-Model Metrics Displayed
Each column footer displays compact, localized telemetry once its side finishes (masked until reveal if blind + hide-telemetry is on):
- **Chat:** `TTFT` (seconds, 1 decimal, e.g. `0.8 s`), `Speed` (`tok/s`, e.g. `42.5 tok/s`), `Total` (seconds), and `Memory` (e.g. `4.2 GB VRAM + 0.6 GB RAM` from `EngineMemoryStatus`, or `External` / `LAN` / `Paired PC` when not occupying local VRAM).
- **Image:** `Render time` (seconds), `Steps & seed`, and `Memory` (`GenerationReserved()` VRAM/RAM).

---

## 4. Local Voting & Elo / Win-Rate Ledger

### 4.1 Vote Actions & Task Categories
Once both sides finish without error or cancellation, the voting bar activates:
- **Outcome buttons:** `Left better`, `Right better`, `Tie`, `Both bad`.
- **Optional task category** (pill selector, changeable before clicking a vote):
  - `General` (default for Chat)
  - `Coding`
  - `Writing`
  - `Summarising`
  - `Translation`
  - `Image` (auto-selected and locked when comparing image models)
- **Optional reason chips** (shown inline after voting, non-blocking, part of Feedback & learning): `Faster`, `More accurate`, `Better style`, `Followed instructions`, `Wrong answer`, `Incomplete`.
- **Reveal without voting** (blind mode only): reveals Model A and Model B identities without recording a vote in the ledger.

### 4.2 Local Storage Layout (Strict Privacy & DataRoot Containment)
All Arena files live strictly under `Path.Combine(HostPaths.DataRoot, "arena")`:

| File | Format | Purpose |
|---|---|---|
| `arena/votes.jsonl` | Append-only NDJSON (UTF-8, no BOM) | Source of truth for all recorded votes. |
| `arena/ratings.json` | Versioned JSON (`schema_version: 1`) written via `AtomicFile` | Cached overall & per-category Elo ratings and W/L/T/Both-bad counts; deterministically rebuildable from `votes.jsonl`. |
| `arena/preferences.json` | Versioned JSON (`schema_version: 1`) via `SettingsStore<ArenaPreferences>` | UI preferences (blind mode toggle, match seed, dismissed auto-pick suggestions per category). |

**Privacy default:** Matching `TryItPage` ("Nothing you type here is saved"), `votes.jsonl` stores **metadata and metrics only** — never the raw prompt text, model replies, or image bytes.
- `ASSUMPTION`: Each `votes.jsonl` record contains:
  ```json
  {
    "schema_version": 1,
    "vote_id": "v_01J...",
    "utc": "2026-12-07T15:30:00Z",
    "modality": "chat",
    "category": "coding",
    "blind": true,
    "left":  { "model_id": "qwen2.5-coder-7b-q4", "source": "local", "ttft_ms": 620, "tok_s": 48.2, "vram_bytes": 5153960755, "ram_bytes": 419430400 },
    "right": { "model_id": "llama-3.1-8b-q4",     "source": "local", "ttft_ms": 790, "tok_s": 41.0, "vram_bytes": 5368709120, "ram_bytes": 419430400 },
    "outcome": "left_better",
    "reasons": ["more_accurate", "faster"]
  }
  ```
- Under test mode (`PORTALAIHOST_TEST_DATA_ROOT` with `.portal-ai-host-test-root`), all Arena files stay strictly inside the test root and never touch real `LocalState`.

### 4.3 Elo & Win-Rate Math
Ratings are computed both **globally (per modality)** and **per task category**, replayed deterministically in timestamp order from `votes.jsonl`:

- **Initial rating:** `1500.0` for every unseen model (`ASSUMPTION`).
- **K-factor:** `K = 32` (`ASSUMPTION`; responsive for small personal vote counts of 5–50 comparisons).
- **Expected score:**
  $$E_L = \frac{1}{1 + 10^{(R_R - R_L) / 400}}, \qquad E_R = 1 - E_L$$
- **Actual scores & updates:**
  - `left_better`: $S_L = 1.0,\ S_R = 0.0$ → $R_L' = R_L + K(1 - E_L),\ R_R' = R_R + K(0 - E_R)$. Increments `wins` on Left, `losses` on Right.
  - `right_better`: $S_L = 0.0,\ S_R = 1.0$ → $R_L' = R_L + K(0 - E_L),\ R_R' = R_R + K(1 - E_R)$. Increments `wins` on Right, `losses` on Left.
  - `tie`: $S_L = 0.5,\ S_R = 0.5$ → $R_L' = R_L + K(0.5 - E_L),\ R_R' = R_R + K(0.5 - E_R)$. Increments `ties` on both.
  - `both_bad`: **Does not change Elo between the pair** and does not award a win or tie; increments `both_bad` on both models.
- **Win-rate metrics (per model, per category):**
  - `valid_comparisons = wins + losses + ties`
  - `total_comparisons = wins + losses + ties + both_bad`
  - `preference_rate = (wins + 0.5 * ties) / valid_comparisons` (0 when `valid_comparisons == 0`)
  - `both_bad_rate = both_bad / total_comparisons` (0 when `total_comparisons == 0`)
- Display rounds Elo to the nearest integer (`1542`) and preference rate to whole percent (`80%`), alongside `W / L / T` and `Both bad` counts.

### 4.4 Viewing, Exporting & Clearing History (Destructive-Code Safe)
- **View:** An inline **Leaderboard** drawer/panel inside Arena (filterable by category) shows ranked models, Elo, preference %, W/L/T, Both bad, median TTFT, and median tok/s.
- **Export:** **Export JSON** and **Export CSV** buttons open a WinUI `FileSavePicker` (default filename `portal-arena-votes-YYYYMMDD.json` / `.csv`). Writes atomically to the user-selected destination.
- **Clear:** **Clear history** opens a confirmation `ContentDialog` stating the exact vote count to be removed. On confirm, the host deletes **only** `arena/votes.jsonl` and `arena/ratings.json` after verifying each resolved path is strictly inside `Path.Combine(HostPaths.DataRoot, "arena")`. Model files, settings, and other host data are never touched.

---

## 5. "Auto-Pick Best Model per Task" Suggestion

### 5.1 Trigger Rules
After each vote is recorded in category $C$, the suggestion evaluator checks whether to show a suggestion banner for $C$. All conditions must pass simultaneously:

1. **Minimum vote threshold (`ASSUMPTION`):** The top-ranked model $M^*$ in category $C$ has at least **5** `valid_comparisons` in $C$ (`MinVotesForSuggestion = 5`).
2. **Clear preference margin (`ASSUMPTION`):** $M^*$ has `preference_rate >= 0.65` (65%) in $C$, AND `both_bad_rate < 0.30` (so a model that frequently produces bad answers is never recommended).
3. **Model availability:** $M^*$ is currently installed locally (or reachable on its configured external backend) and fits this PC.
4. **Differs from current default:** $M^*$ is not already the active default model for that modality/category.
5. **Not dismissed:** The user has not clicked **Don't suggest for {Category}** for this `(category, model_id)` pair in `arena/preferences.json`. (If a *different* model later surpasses the threshold and takes #1, the suggestion may appear for that new leader.)

### 5.2 Banner UX & Hard Confirmation Invariant
When all five conditions hold, Arena displays a non-intrusive WinUI `InfoBar` (`Severity="Informational"`, `IsClosable="True"`):
- **Message:** *"You preferred {ModelName} in {Percent}% of {Category} comparisons — set as default?"*
- **Actions:**
  - **Set as default** — explicitly confirms and activates $M^*$.
  - **Not now** — closes the banner for the current session.
  - **Don't ask again for {Category}** — persists dismissal in `arena/preferences.json` (resettable in Settings > Feedback & learning).

> **HARD INVARIANT:** Voting, reaching the threshold, or opening Arena **NEVER** modifies `active-models.json`, `HostSettings`, or the running default model automatically. The host changes the default **only** in response to an explicit click on **Set as default** (invoking `ControlTypes.ArenaAcceptSuggestion` → `HostShell.ActivateAsync`).

### 5.3 Default Scope (`ASSUMPTION`)
Today, `HostShell` persists one active model per `ModelKinds` in `active-models.json` (`chat`, `image`, etc.).
- **v1 behaviour:** Confirming a suggestion in any chat category (`General`, `Coding`, `Writing`, `Summarising`, `Translation`) sets $M^*$ as the host's active `chat` model via `HostShell.ActivateAsync`, and confirming in `Image` sets the active `image` model. The confirmation button tooltip / banner text states clearly which default will change (e.g. *"Sets your default chat model"*).
- **Future extension (`ASSUMPTION`):** If per-task default routing (`HostSettings.TaskDefaultModels[category]`) is added later so apps can pass a task hint header, the same confirmation flow updates that category's slot instead of overwriting the global chat default.

---

## 6. UI, Localization & Accessibility

### 6.1 Integration into `TryItPage`
- Add a compact segmented mode switch in the `TryItPage.xaml` header row next to `TryItTitle`: **`Single`** | **`Compare`**.
- Keeping Arena inside `TryItPage` preserves the clean 5-item `NavigationView` in `MainWindow.xaml` (`Home`, `Models`, `Devices and apps`, `Try it`, plus `Settings`/`About`).
- When `Compare` is active:
  - Content `MaxWidth` expands from `760` to `1160` (`ASSUMPTION`) so two columns sit comfortably side by side on wide windows, and stacks vertically cleanly below `720 px` width.
  - Top bar: Left model picker, Right model picker, `Blind mode` toggle, `Modality` (`Chat` / `Image`, shown only when at least one image model is installed), `Category` selector, and `Leaderboard` button.
  - Middle area: Two equal-width cards (`Model A` / `Model B` in blind mode; model names in named mode), each with streaming `MarkdownView` (plus collapsible `Thinking` expander via `TryItText.Split`) or image preview, and a compact telemetry footer.
  - Action bar below cards: `Left better`, `Right better`, `Tie`, `Both bad`, plus `Reveal` (blind mode only) and optional inline reason chips after voting.
  - Suggestion `InfoBar` appears above the prompt box when triggered (Section 5.2).
  - Prompt box at bottom (`Ctrl+Enter` to run, `Stop` / `Clear` buttons), reusing `TryItPage` conventions.
- **UI copy rule:** Labels and tooltips only. No multi-sentence instruction blocks or tutorial prose.
- **RTL support:** Respects `UiDirectionRule.IsRightToLeft` (`ar-SA`); "Left better" / "Right better" labels and keyboard hints map to the visual leading/trailing cards consistently in RTL (`ASSUMPTION`: use `Model A better` / `Model B better` or `First` / `Second` when in blind mode, and explicit card names/positions in RTL).

### 6.2 Localization (20 Locales, `.resw` Middle-Block Rule)
All UI strings, tooltips, and `AutomationProperties.Name` entries must be added to **all 20** `src/PortalAIHost.App/Strings/<locale>/Resources.resw` files (`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`), inserted in the middle block (never appending after closing tags, valid XML, UTF-8 without BOM).

Proposed key families (exact strings finalized during implementation):
- Mode & pickers: `TryItModeSingle`, `TryItModeCompare`, `ArenaLeftModel`, `ArenaRightModel`, `ArenaBlindToggle`, `ArenaModalityChat`, `ArenaModalityImage`, `ArenaCategory`, `ArenaLeaderboardButton`
- Categories: `ArenaCatGeneral`, `ArenaCatCoding`, `ArenaCatWriting`, `ArenaCatSummarising`, `ArenaCatTranslation`, `ArenaCatImage`
- Blind & status: `ArenaModelA`, `ArenaModelB`, `ArenaSequentialBadge`, `ArenaSequentialTooltip`, `ArenaRevealButton`, `ArenaStatsChat`, `ArenaStatsImage`, `ArenaMemoryExternal`, `ArenaMemoryRemote`
- Voting & reasons: `ArenaVoteLeft`, `ArenaVoteRight`, `ArenaVoteTie`, `ArenaVoteBothBad`, `ArenaReasonFaster`, `ArenaReasonAccurate`, `ArenaReasonStyle`, `ArenaReasonFollowed`, `ArenaReasonWrong`, `ArenaReasonIncomplete`
- Suggestion banner: `ArenaSuggestTitle`, `ArenaSuggestMessage`, `ArenaSuggestAccept`, `ArenaSuggestDismiss`, `ArenaSuggestDontAsk`
- Leaderboard & data controls: `ArenaLeaderboardTitle`, `ArenaExportJson`, `ArenaExportCsv`, `ArenaClearHistory`, `ArenaClearConfirmTitle`, `ArenaClearConfirmBody`, `ArenaEmptyLeaderboard`
- Accessibility announcements: `Vm_ArenaAnnounceStarted`, `Vm_ArenaAnnounceSideDone`, `Vm_ArenaAnnounceRevealed`, `Vm_ArenaAnnounceVoted`, `Vm_ArenaAnnounceSuggested`

### 6.3 Accessibility
- **Keyboard shortcuts:**
  - `Ctrl+Enter`: Run comparison
  - `Escape`: Stop running comparison
  - `Alt+1`: Vote Left / Model A better
  - `Alt+2`: Vote Right / Model B better
  - `Alt+3`: Vote Tie
  - `Alt+4`: Vote Both bad
  - Voting shortcuts are disabled while either side is still running or after the current round is already voted.
- **Screen-reader live announcements:** A dedicated polite live region (`AutomationProperties.LiveSetting="Polite"` + `AutomationPeer.RaiseNotificationEvent`) announces:
  1. Comparison started (parallel or sequential).
  2. Each side finished with its TTFT and tokens/sec.
  3. Blind reveal result (*"Model A is {NameA}; Model B is {NameB}"*).
  4. Vote recorded (*"Vote saved: {Outcome} for {Category}"*).
  5. Suggestion banner shown.
- **Visual accessibility:** Winner highlight, telemetry badges, and `Both bad` indicators use icon + text label in addition to color, meeting WCAG contrast in Light, Dark, and High Contrast themes.

---

## 7. Feedback & Learning

Following the fleet-wide feedback standard:
1. **Global feedback entry:** Portal AI Host already exposes **Feedback** in the title-bar app menu (`MenuFeedback` in `MainWindow.xaml`) and the About/Help page. Users can submit an **idea**, **problem**, or **praise**, optionally attach an **app-window-only screenshot** (`PrintWindow` on the app's own HWND — never full screen), review the exact payload before sending, and send via the existing Sentry user-feedback channel respecting existing opt-out settings.
2. **Per-result Arena feedback:** Every Arena comparison has built-in preference voting (`Left better`, `Right better`, `Tie`, `Both bad`) plus optional one-click reason tags (`Faster`, `More accurate`, `Better style`, `Followed instructions`, `Wrong answer`, `Incomplete`).
3. **Local-first self-improvement loop:**
   - Arena votes and reason tags improve model recommendations **on this PC only** by updating the local Elo/win-rate ledger and driving the opt-in "Auto-pick best model per task" suggestion banner.
   - All learning data is stored in `HostPaths.DataRoot\arena\` and is **viewable, exportable, and clearable** from both Arena's Leaderboard and **Settings > Feedback & learning** (linked under `SettingsSections.Privacy` or a dedicated `Settings > Feedback & learning` section, `ASSUMPTION`).
4. **Opt-in developer loop:**
   - Off by default. Even if the user opts in to sharing aggregated feedback/telemetry in Settings, **no prompt text, no model output, and no rendered image is ever sent** unless the user explicitly ticks *"Include this example"* on a single feedback report and reviews the exact preview before sending.

---

## 8. Test Plan

Implementation on `fleet/host-arena` must add automated unit tests in `Portal.AiHost.Core.Tests` and `PortalAIHost.App.Tests` covering:

1. **Blind-reveal integrity:**
   - With `Blind = true`, UI-exposed headers, tooltips, and `AutomationProperties.Name` return only `Model A` / `Model B` and omit real `ModelId`, display name, and backend origin until either a vote is cast or `RevealWithoutVotingCommand` runs.
   - Side assignment and sequential execution order both use `RandomNumberGenerator` (verified with injected deterministic RNG in tests that both `(L, R)` and `(R, L)` orderings occur).
   - `RevealWithoutVotingCommand` reveals identities and does **not** write any record to `votes.jsonl`.
2. **Elo & win-rate math:**
   - Fresh models start at `1500`.
   - `left_better`, `right_better`, and `tie` produce exact expected Elo deltas with `K = 32` and preserve rating sum (`R_A + R_B == 3000` for two equal-start models).
   - `both_bad` leaves pairwise Elo unchanged, increments `both_bad` on both models, and does not inflate `preference_rate`.
   - Per-category isolation: votes in `Coding` do not alter `Writing` category ratings or win rates, while global modality ratings aggregate across categories.
   - Rebuilding `ratings.json` from `votes.jsonl` produces bit-identical results.
3. **Minimum-vote threshold & suggestion gating:**
   - `< 5` valid comparisons in a category → no suggestion banner.
   - `>= 5` valid comparisons with `< 65%` preference rate → no suggestion banner.
   - `>= 5` valid comparisons with `>= 65%` preference rate but `both_bad_rate >= 30%` → no suggestion banner.
   - `>= 5` valid comparisons with `>= 65%` preference rate where leader is already active default → no suggestion banner.
   - `>= 5` valid comparisons where leader is uninstalled/offline → no suggestion banner.
   - Dismissed `(category, model_id)` suppresses banner until a different model takes #1 or dismissals are reset.
   - All conditions satisfied → banner opens with formatted model name, rounded percentage, and category.
4. **Never auto-mutating default without confirmation:**
   - Casting 1, 5, 10, and 50 consecutive winning votes for a non-default model NEVER calls `ActivateAsync` / `SetActiveAsync` and NEVER modifies `active-models.json`.
   - Clicking `AcceptSuggestionCommand` calls `ActivateAsync` exactly once with the suggested `model_id`.
   - Sequential local execution restores the previous active model on completion, cancellation, and error without mutating `active-models.json`.
5. **Parallel vs. sequential scheduler:**
   - Local + `ExternalBackendHub` model selects parallel mode.
   - Local + local when `CanReserve` returns `Fits = true` selects parallel mode; when `Fits = false` selects sequential mode.
   - `Cancel` stops both sides cleanly and disables voting on the cancelled round.
6. **Local storage, export & destructive-code safety:**
   - Votes never serialize prompt text or reply text into `votes.jsonl`.
   - JSON and CSV exports round-trip cleanly and escape CSV special characters.
   - `ClearHistoryAsync` removes only `arena/votes.jsonl` and `arena/ratings.json` inside `DataRoot` and refuses any path outside `DataRoot`.
   - Test mode (`PORTALAIHOST_TEST_DATA_ROOT`) keeps all Arena files isolated from real `LocalState`.
7. **Localization & accessibility:**
   - All 20 `Resources.resw` files parse as valid XML, have no UTF-8 BOM, and contain every new Arena key.
   - Keyboard vote commands (`Alt+1..4`) report `CanExecute == false` while running and `true` only after both sides succeed.
   - Live-region announcement helper fires on start, side completion, blind reveal, vote saved, and suggestion shown.
