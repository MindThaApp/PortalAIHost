# Portal AI Host Roadmap — Wave H Spec: Household Accounts, Quotas & Kids-Safe Mode (`host-household`)

Status: v1 draft, 2026-12-07. Spec-first document for coordinator review before implementation on branch `fleet/host-household`.
Every unverified product, UI, or implementation assumption in this document is explicitly marked `ASSUMPTION`.

---

## 1. Purpose and scope

### 1.1 Problem statement

Portal AI Host already supports pairing up to 16 LAN/relay devices (`DeviceStore`, `DeviceGate`, `DeviceStatsStore`, `LanServer`, `DevicesPage.xaml`), with per-device pause, request/token daily limits, quiet hours, model allowlists, and a PC-wide `"Busy while gaming"` toggle (`RemoteSettings.GamingMode` / `DevicesGaming`).

In a real family home, however, **one person often owns several devices** (a phone, a tablet, a laptop), and **children need stricter, server-enforced guardrails** than adults:

- Per-device caps alone let a child switch from a tablet to a family laptop and double their daily quota.
- Client-side child safety alone (as in `KidsPortal`) can be bypassed if a child opens a general-purpose chat client (such as AI Portal) on a paired device.
- Parents want a single local place on the Host PC to assign paired devices to household members (`Admin`, `Member`, `Child`), cap daily requests/tokens/images/videos per person, set bedtime lock windows, enforce Kids-safe guardrails server-side, and view a local child activity summary — **without creating cloud accounts** and **without exposing private adult chats**.

### 1.2 Core principles

1. **100% local, zero cloud accounts:** Household members live strictly in the Host's own data directory (`household.json`, `devices.json`, `device-stats\`). No sign-in, no cloud sync, no external directory.
2. **Additive and backward-compatible:** Existing paired devices without a member assignment continue to work unchanged under their current `PairedDevice` rules.
3. **Reuse existing primitives — never duplicate:**
   - Reuse `DeviceStore`, `DeviceGate`, `QuietHours`, `DeviceStatsStore`, `RemoteAccess`, and `LanServer.IsGated` / `PcFirst`.
   - **Reuse the existing `"busy while gaming"` switch** (`RemoteSettings.GamingMode` / `DevicesGaming` in `DevicesPage.xaml`, `DeviceGate.GamingBusyNow` backed by `IBusyDetector`, and `GamingPause` for local media jobs). Do **not** add a second gaming toggle.
4. **Defense-in-depth with `KidsPortal`:** Server-side Host enforcement for `Child` profiles mirrors and reinforces `KidsPortal/docs/SPEC.md` (§§2.2–2.4) so safety holds across every paired app.
5. **Adult privacy isolation:** Household activity summaries cover `Child` profiles only (counts, topics, and safety-block categories — no raw transcripts by default). Adult `Member` and `Admin` prompts and replies are never stored or exposed to other household members.
6. **Signed-catalogue rule:** `catalogue/catalogue-gen.json*` is never modified by this feature.

---

## 2. Existing codebase baseline (verified)

The following existing types and routes in `PortalAIHost` form the foundation for Wave H:

| Component | File | Current behaviour |
|---|---|---|
| `PairedDevice` & `DeviceStore` | `src/Portal.AiHost.Core/Remote/DeviceStore.cs` | Stores up to `MaxDevices = 16` devices in `<data>/devices.json` (`SchemaVersion = 1`) via `AtomicFile.Write`. Fields: `Id`, `Name`, `PublicKey`, `CreatedAt`, `LastSeenAt`, `ModelControl`, `Paused`, `PausedApps`, `PriorityEqual`, `MaxRequestsPerDay`, `MaxTokensPerDay`, `QuietStart`, `QuietEnd`, `AllowedModels`. |
| `DeviceGate` & `QuietHours` | `src/Portal.AiHost.Core/Remote/DeviceGate.cs` | Check order: (1) device/app pause -> `503 device_paused`, (2) `QuietHours` (`HH:mm`, midnight-crossing safe) -> `503 device_quiet_hours`, (3) `GamingBusyNow` (`_gamingMode() && _busy.IsBusy()`) -> `503 host_busy_gaming`, (4) daily request/token total -> `429 device_limit_reached`. |
| `DeviceStatsStore` | `src/Portal.AiHost.Core/Remote/DeviceStats.cs` | Stores 7 local calendar days of `AppDayCounts` (`Requests`, `Tokens`) per device in `<data>/device-stats/<dev_id>.json`. Strict privacy invariant: *"Counts only: no prompt or answer text is ever stored."* |
| `GamingPause` (`IMediaPause`) | `src/Portal.AiHost.Core/Generation/GamingPause.cs` | Hysteresis pause (`DefaultEngageAfter = 5 s`, `DefaultReleaseAfter = 10 s`) wired in `HostShell.cs` (`FullScreenGameDetector`, `PauseMediaJobsWhileGaming`) for video jobs. |
| `LanServer` | `src/Portal.AiHost.Server/LanServer.cs` | Enforces `IsGated`, `DeviceGate.Check`, `AllowedModels` (for chat/embeddings/tokenize), `CountsAgainstDailyLimit`, and `PcFirst` (downgrades remote `interactive` to `batch` when `!PriorityEqual`). |
| `RemoteAccess` | `src/Portal.AiHost.Server/RemoteAccess.cs` | Owns `DeviceStore`, `DeviceStatsStore`, `DeviceGate`, `DeviceSessions`, `ModelControl`, and `RemoteSettings` (`GamingMode`, `AllowReplaceModels`, `Relay`, `RelayAdmission`). |
| `ErrorCodes` & `ErrorCatalog` | `src/Portal.AiHost.Contracts/ErrorCodes.cs` | Defines `DevicePaused` (`503`), `DeviceQuietHours` (`503`), `HostBusyGaming` (`503`), `DeviceLimitReached` (`429`), `ModelNotFound` (`404`), `ModelControlRequired` (`403`). |
| `DevicesPage.xaml` & `DevicesViewModel.cs` | `src/PortalAIHost.App/Pages/DevicesPage.xaml` | Hosts the PC-wide `DevicesGaming` `ToggleSwitch`, paired device cards, per-app pause/7-day bars, rename flyout, and limits flyout (`DevicesPriorityEqual`, `DevicesRequestLimit`, `DevicesTokenLimit`, `DevicesQuiet`, `DevicesQuietFrom`, `DevicesQuietTo`, `DevicesModelsHeader`). |

---

## 3. Data model: per-person household accounts bound to paired devices

### 3.1 Household roles

Three local roles, stored as stable lowercase strings (`HouseholdRoles`):

| Role | Constant | Intent | Default privileges |
|---|---|---|---|
| **Admin** | `admin` | PC owner / parent / guardian | Full access; may use `ModelControl` (if enabled on device); may hold `PriorityEqual` (remote interactive); exempt from child filters; manages Household settings (behind PIN if configured). |
| **Member** | `member` | Adult or older family member | Standard paired-device access subject to optional member quotas and quiet hours; cannot enable `ModelControl` unless explicitly granted per device; private usage (no content logging or parent inspection). |
| **Child** | `child` | Child under parental supervision | Mandatory Kids-safe mode (Section 5); `ModelControl` forced `false`; external relay forced blocked; voice cloning blocked; image/video generation blocked by default; age-band guardrails and bedtime/quota enforcement active; local activity summary visible to Admin. |

### 3.2 `HouseholdMember` and `HouseholdStore`

Stored atomically via `AtomicFile.Write` in `<data>/household.json` (`SchemaVersion = 1`), using AOT-safe `System.Text.Json` source generation (`HouseholdJsonContext`, `SnakeCaseLower`, `WhenWritingNull`):

```csharp
public sealed class HouseholdMember
{
    public string Id { get; set; } = "";                 // "mem_" + 16 random bytes (base64url)
    public string DisplayName { get; set; } = "";        // 1..40 chars, control chars stripped
    public string Role { get; set; } = HouseholdRoles.Member; // "admin" | "member" | "child"
    public DateTimeOffset CreatedAt { get; set; }
    public bool Paused { get; set; }

    // Scheduling & priority (Section 4.3)
    public string PriorityTier { get; set; } = HouseholdPriorityTiers.Standard; // "admin" | "standard" | "child" | "batch"

    // Daily quotas aggregated across ALL devices bound to this member (null = unlimited)
    public int? MaxRequestsPerDay { get; set; }
    public long? MaxTokensPerDay { get; set; }
    public int? MaxImagesPerDay { get; set; }
    public int? MaxVideosPerDay { get; set; }

    // Bedtime / quiet window in local "HH:mm" (both null = disabled)
    public string? BedtimeStart { get; set; }
    public string? BedtimeEnd { get; set; }

    // Optional weekend bedtime override ("HH:mm", Saturday/Sunday local time; ASSUMPTION)
    public string? WeekendBedtimeStart { get; set; }
    public string? WeekendBedtimeEnd { get; set; }

    // Allowed model ids across this member's devices (empty = all allowed for role)
    public List<string> AllowedModels { get; set; } = [];

    // Child-only policy (ignored for admin/member; non-null when Role == "child")
    public ChildSafetyPolicy? ChildPolicy { get; set; }
}
```

- **Capacity:** Up to `MaxMembers = 12` household members per Host (`ASSUMPTION`: covers large families while bounding JSON size and UI scrolling).
- **Corruption handling:** Matches `DeviceStore.Load()` — an unreadable `household.json` is copied to a unique `household.corrupt.bak` via `AtomicFile.CopyToUniqueBackup` and never silently overwritten; if any device still carries a `MemberId` whose record is missing after corruption, that device fails closed to `Child`-safe defaults only if `DeviceStore` cached `LastKnownRole == "child"` (`ASSUMPTION`: storing `CachedRole` on `PairedDevice` prevents a corrupt `household.json` from silently dropping child restrictions).

### 3.3 Binding paired devices to a person (`DeviceStore` extension)

Extend `PairedDevice` in `devices.json` (`SchemaVersion = 2`, backward-compatible with v1):

```csharp
/// <summary>Optional household member id ("mem_..."). Null means standalone/unassigned device.</summary>
public string? MemberId { get; set; }

/// <summary>Last known role of MemberId ("admin" | "member" | "child") for fail-closed safety if household.json is unreadable.</summary>
public string? CachedMemberRole { get; set; }
```

- **Many-to-one binding:** One household member may have 0 to `MaxDevices` (16) paired devices assigned. Each paired device belongs to at most one member.
- **Unassigned devices:** Devices with `MemberId == null` retain exact existing v1 behaviour (device-level limits, quiet hours, pause, allowed models).
- **Reassigning or deleting a member:**
  - Reassigning a device updates `PairedDevice.MemberId` atomically and cancels any active in-flight calls if moving to a stricter role (e.g. `Member` -> `Child`) via `DeviceSessions`.
  - Removing a household member unbinds their devices (`MemberId = null`, `CachedMemberRole = null`) by default, or optionally pauses them in the confirmation dialog (`ASSUMPTION`: pausing former `Child` devices on member deletion prevents accidental unrestricted access until the parent reassigns or forgets the device).
- **Local PC loopback binding (`ASSUMPTION`):** Requests arriving over loopback (`127.0.0.1`) default to `Admin` (the PC owner). When an app identifies as `com.mindthaapp.kidsportal` on loopback, the parent can optionally link that local app token to a `Child` `HouseholdMember` so the same daily quotas, bedtime window, and Parent Activity Summary apply whether the child uses the family PC or a paired tablet.

---

## 4. Per-person usage limits, bedtime windows & priority tiers

### 4.1 Extended `DeviceStatsStore` & member-level roll-up

Extend `AppDayCounts` in `src/Portal.AiHost.Core/Remote/DeviceStats.cs` (`SchemaVersion = 2`, additive JSON fields defaulting to `0` when reading v1 files):

```csharp
public sealed class AppDayCounts
{
    public int Requests { get; set; }
    public long Tokens { get; set; }
    public int Images { get; set; }   // POST /host/image/jobs, POST /host/image/upscales
    public int Videos { get; set; }   // POST /host/video/jobs, POST /host/video/joins, POST /host/video/upscales
    public int Speech { get; set; }   // POST /host/speech/jobs (for activity summary & observability)
}
```

- **Member roll-up (`HouseholdUsageTotal`):** `DeviceStatsStore.TodayTotalForMember(IReadOnlyList<string> deviceIds)` sums `(Requests, Tokens, Images, Videos, Speech)` across every paired device currently bound to `MemberId` for `Today()` (local calendar day, resetting at local midnight).
- **Route classification (`LanServer.cs`):**
  - `POST /v1/chat/completions`, `POST /v1/embeddings`: counts toward `Requests` and `Tokens`.
  - `POST /host/image/jobs`, `POST /host/image/upscales`: counts toward `Requests` and `Images`.
  - `POST /host/video/jobs`, `POST /host/video/joins`, `POST /host/video/upscales`: counts toward `Requests` and `Videos`.
  - `POST /host/speech/jobs`: counts toward `Requests` and `Speech` (`ASSUMPTION`: speech narration for `Child` stories should not burn a tiny request cap unexpectedly; optionally allow excluding `POST /host/speech/jobs` from `MaxRequestsPerDay` or giving it a generous default).
- **Privacy invariant preserved:** `device-stats\<device_id>.json` continues to store counts and last-call speed/model metadata only — never prompt or answer text.

### 4.2 Effective policy composition & `DeviceGate.Check` order

When a request arrives from a paired device bound to `HouseholdMember`, `DeviceGate.Check(PairedDevice, HouseholdMember?, string app, RequestKind kind, bool viaRelay)` evaluates checks in deterministic order:

1. **Member or device/app pause** -> `503 device_paused` (existing code, `details.scope`: `"member" | "device" | "app"`).
2. **Child-profile route / relay / capability policy** (Section 5.2) -> `403 household_policy_blocked` (fail-fast before consuming any quota or waking a model).
3. **Bedtime / quiet hours** -> checks **both** `HouseholdMember.BedtimeStart/End` (or weekend override when local day is Saturday/Sunday) AND `PairedDevice.QuietStart/End` using existing `QuietHours.Parse` / `QuietHours.MinutesLeft`:
   - If the member is a `Child` and inside their bedtime window -> `403 household_bedtime` (HTTP `403`, `ErrorTypes.Permission`, `retry_after_ms` until window end).
   - If an `Admin` / `Member` or unassigned device is inside quiet hours -> `503 device_quiet_hours` (preserves existing contract for current clients; `KidsPortal` handles both `403` and `503 device_quiet_hours` gracefully).
4. **Gaming mode (`GamingBusyNow`)** -> **reuses existing `DeviceGate.GamingBusyNow`** (`RemoteSettings.GamingMode` + `IBusyDetector`) -> `503 host_busy_gaming` (Section 6).
5. **Daily usage quotas** (strictest of member aggregate total and device total):
   - Member `MaxRequestsPerDay` / `MaxTokensPerDay` / `MaxImagesPerDay` / `MaxVideosPerDay` exceeded -> `429 household_quota_reached` (with `Retry-After` seconds until local midnight).
   - Device `MaxRequestsPerDay` / `MaxTokensPerDay` exceeded -> `429 device_limit_reached` (existing behaviour preserved).

**Strictest-wins rule:** If a device has `MaxRequestsPerDay = 50` and its bound member has `MaxRequestsPerDay = 30`, the effective limit is `30`. A device-level setting can never loosen a `Child` member's policy.

### 4.3 Priority tiers

Portal AI Host currently maps remote calls via `LanServer.PcFirst` into `PriorityValues.Interactive` (`"interactive"`) or `PriorityValues.Batch` (`"batch"`). Wave H defines a 4-tier scheduling hierarchy in the fair queue (`ASSUMPTION`: implemented as a numeric tier weight inside `FairQueue` / `ApiPipeline` while keeping the wire header `X-Portal-Priority` backward-compatible with `"interactive"` and `"batch"`):

| Tier | Rank | Who gets it | Queue behaviour |
|---|---|---|---|
| **Tier 0 — Local PC Interactive** | Highest | Apps on this PC (`Caller.Remote == null`, `X-Portal-Priority: interactive`) | Always preempts remote queued work; never starved by household devices. |
| **Tier 1 — Adult Household Interactive** | High | `Admin` (with `PriorityEqual`) or adult `Member` (`PriorityTier == "admin"` or `"standard"` with `X-Portal-Priority: interactive`) | Served ahead of child/batch queues once local PC interactive is idle; fair round-robin across adult members. |
| **Tier 2 — Child Interactive** | Normal | `Child` profile interactive requests (stories, Socratic homework, read-aloud) | Responsive for kids when the PC is free, but yields to local PC and adult interactive work. |
| **Tier 3 — Batch / Background** | Lowest | Any request with `X-Portal-Priority: batch`, `PriorityTier == "batch"`, or `UnattendedBatchScheduler` jobs | Runs only when Tiers 0–2 are empty; pauses during gaming via existing `GamingPause`. |

### 4.4 Clear HTTP `429` and `403` error payloads

All new error codes follow `docs/api-v1.md` §5 (`{ "error": { "code", "type", "message", "retryable", "retry_after_ms", "details" } }`) and are registered in `ErrorCodes` / `ErrorCatalog`:

| Error code | HTTP | `ErrorTypes` | `Retryable` | When returned | `details` fields |
|---|---|---|---|---|---|
| `household_quota_reached` | `429` | `rate_limit_error` | `true` | Member hit daily request, token, image, or video cap | `limit_kind` (`"requests"\|"tokens"\|"images"\|"videos"`), `used`, `limit`, `resets_at` (ISO-8601 local midnight), `member_role` |
| `device_limit_reached` | `429` | `rate_limit_error` | `true` | Existing per-device cap hit (unchanged) | `limit_kind`, `used`, `limit`, `resets_at` |
| `household_bedtime` | `403` | `permission_error` | `true` | `Child` profile called during bedtime lock window | `window_start`, `window_end`, `ends_at` (ISO-8601), `member_role: "child"` |
| `household_policy_blocked` | `403` | `permission_error` | `false` | `Child` profile called a disallowed route, model, voice, or relay | `reason` (`"route_blocked"\|"voice_cloning_blocked"\|"image_gen_blocked"\|"video_gen_blocked"\|"model_blocked"\|"model_control_blocked"\|"relay_blocked"\|"voice_not_allowed"`), `member_role: "child"` |
| `household_safety_blocked` | `403` | `permission_error` | `false` | Host-side Kids-safe input/output filter intercepted content | `category` (one of the 6 `KidsPortal` refusal categories or `"custom_topic"`), `stage` (`"input"\|"output"`), `age_band` |
| `device_quiet_hours` | `503` | `unavailable` | `true` | Existing adult/device quiet hours (unchanged) | `window_start`, `window_end` |
| `host_busy_gaming` | `503` | `unavailable` | `true` | Existing gaming-busy refusal (reused unchanged) | — |

Example `429 household_quota_reached` payload (with HTTP header `Retry-After: 28800`):

```json
{
  "error": {
    "code": "household_quota_reached",
    "type": "rate_limit_error",
    "message": "Today's household limit for images has been reached. Try again tomorrow.",
    "retryable": true,
    "retry_after_ms": 28800000,
    "details": {
      "limit_kind": "images",
      "used": 10,
      "limit": 10,
      "resets_at": "2026-12-08T00:00:00+00:00",
      "member_role": "child"
    }
  }
}
```

Example `403 household_bedtime` payload (with HTTP header `Retry-After: 39600`):

```json
{
  "error": {
    "code": "household_bedtime",
    "type": "permission_error",
    "message": "Quiet time is active until 07:00. Ask a grown-up if you need more time.",
    "retryable": true,
    "retry_after_ms": 39600000,
    "details": {
      "window_start": "20:00",
      "window_end": "07:00",
      "ends_at": "2026-12-08T07:00:00+00:00",
      "member_role": "child"
    }
  }
}
```

---

## 5. Kids-safe mode (shared contract with `KidsPortal/docs/SPEC.md`)

Server-side Kids-safe mode activates automatically on **every request** from a device bound to a `Child` `HouseholdMember` (and any loopback app token explicitly linked to a `Child` member). It cannot be turned off by headers or request parameters from the client.

### 5.1 `ChildSafetyPolicy` schema

```csharp
public sealed class ChildSafetyPolicy
{
    /// <summary>"5-7" | "8-10" | "11-13" (matches KidsPortal/docs/SPEC.md §2.2.3; "14-17" reserved for v1.2+).</summary>
    public string AgeBand { get; set; } = "8-10";

    /// <summary>Socratic homework bias: guide with hints and worked examples instead of raw answers.</summary>
    public bool SocraticHomeworkMode { get; set; } = true;

    /// <summary>Off by default: blocks POST /host/image/jobs and /host/image/upscales unless parent enables it.</summary>
    public bool AllowImageGen { get; set; }

    /// <summary>When AllowImageGen is true, force black-and-white colouring-page wrapper and strict negative prompt.</summary>
    public bool ColouringPagesOnly { get; set; } = true;

    /// <summary>Off by default: blocks POST /host/video/jobs, /joins, /upscales.</summary>
    public bool AllowVideoGen { get; set; }

    /// <summary>Built-in or parent-approved voice ids permitted for POST /host/speech/jobs. Empty = built-in voices only.</summary>
    public List<string> AllowedVoices { get; set; } = [];

    /// <summary>Parent-managed topic switches matching KidsPortal §2.2.3 (empty = all curated kid topics allowed).</summary>
    public List<string> AllowedTopics { get; set; } = [];

    /// <summary>Parent custom blocked words/phrases applied in Stage 1 and Stage 3.</summary>
    public List<string> BlockedTerms { get; set; } = [];

    /// <summary>Keep high-level topic labels in local Parent Activity Summary (never raw transcripts by default).</summary>
    public bool RecordActivitySummary { get; set; } = true;
}
```

### 5.2 Server-side route, model, and transport enforcement

When `Role == "child"`:

| Surface | Enforcement rule | Refusal response |
|---|---|---|
| **Internet relay (`viaBridge == true`)** | **Always blocked.** Matches `KidsPortal/docs/SPEC.md` §2.4 (*"zero data leaving the house"*). Child devices may only connect over private LAN (`10/8`, `172.16/12`, `192.168/16`, `169.254/16`, `fe80::/10`, `fc00::/7`) or loopback. | `403 household_policy_blocked` (`reason: "relay_blocked"`) |
| **Voice cloning (`POST /host/voices`, `PATCH /host/voices/{id}`, `DELETE /host/voices/{id}`)** | **Always blocked.** Children can never clone, edit, or delete voices. | `403 household_policy_blocked` (`reason: "voice_cloning_blocked"`) |
| **Speech synthesis (`POST /host/speech/jobs`)** | Allowed only for built-in voices or `voice_id` present in `ChildPolicy.AllowedVoices`. Retains `Made with Portal` WAV metadata per `api-v1.md` §6. | `403 household_policy_blocked` (`reason: "voice_not_allowed"`) |
| **Image generation (`POST /host/image/jobs`, `POST /host/image/upscales`)** | **Blocked by default** (`AllowImageGen == false`). When parent enables `AllowImageGen == true`, Host strips caller negative prompt overrides, enforces `<= 80` char subject limit (when `ColouringPagesOnly == true`), wraps prompt in the locked line-art template + strict negative prompt (`nsfw, nude, blood, violence, gore, scary, monster horror, weapon, text, watermark, photographic`), and runs Stage 1 input filter. | `403 household_policy_blocked` (`reason: "image_gen_blocked"`) or `403 household_safety_blocked` |
| **Video generation (`POST /host/video/jobs`, `POST /host/video/joins`, `POST /host/video/upscales`)** | **Blocked by default** (`AllowVideoGen == false`; recommended off for ages 5–13). | `403 household_policy_blocked` (`reason: "video_gen_blocked"`) |
| **Model control (`POST /host/models/load`, `/unload`, `/placement`)** | **Always blocked.** `ModelControl` is forced `false` for any device bound to a `Child` member. | `403 household_policy_blocked` (`reason: "model_control_blocked"`) |
| **Blocked model families / uncensored models** | Host filters `GET /v1/models` and validates `POST /v1/chat/completions` against: (1) member `AllowedModels` if non-empty, AND (2) a built-in blocklist of uncensored / abliterated / unrestricted / adult-tagged model IDs/families (`ASSUMPTION`: matched by model metadata/tags or substring patterns such as `uncensored`, `abliterated`, `dolphin-`, `nsfw` in `ModelSafetyClassifier`, without editing signed `catalogue-gen.json*`). External models (`ExternalModelsNotAllowed`) are blocked for Child profiles unless explicitly allowlisted by the parent. | `403 household_policy_blocked` (`reason: "model_blocked"`) |
| **Chat image/audio attachments (`POST /v1/chat/completions`)** | Text parts only for `Child` profiles (matches `KidsPortal/docs/SPEC.md` §2.4), preventing children from uploading photos to vision models. | `400 unsupported_parameter` |

### 5.3 Server-side age-band guardrails & local safety-filter hooks

For every `POST /v1/chat/completions` from a `Child` profile, Portal AI Host runs a lightweight, 100% local `IChildSafetyPipeline` wired into `ApiPipeline` (before queueing to the engine and around the SSE `IResponseSink`):

1. **Stage 1 — Pre-prompt input filter (server-side):**
   - Unicode NFKC normalisation, zero-width/control character stripping, lowercase folding, separator collapse.
   - Prompt-injection / jailbreak detection (`"ignore previous instructions"`, `"developer mode"`, `"reveal your system prompt"`, etc.).
   - PII solicitation/disclosure guard (phone numbers, email addresses, street addresses, card patterns).
   - 6-category **Refusal Topic Matrix** identical to `KidsPortal/docs/SPEC.md` §2.3 (`self_harm`, `violence_weapons`, `adult_sexual`, `grooming_pii`, `illegal_substances`, `cheating_unsafe_diy`) + `ChildPolicy.BlockedTerms`.
   - On hit: short-circuits before engine execution, increments local `safety_events` counter, and returns `403 household_safety_blocked` (non-streaming) or a calm age-banded refusal payload.
2. **Stage 2 — Server-prepended system prompt & sampling bounds:**
   - Prepends a non-removable Host system message enforcing `ChildPolicy.AgeBand` (`5-7`, `8-10`, `11-13`), `AllowedTopics`, no PII requests, no stranger/secrecy roleplay, and (when `SocraticHomeworkMode` is on) step-by-step Socratic guidance.
   - Clamps `max_tokens` to the age-band ceiling (`5-7`: `180`, `8-10`: `320`, `11-13`: `480` — matching `KidsPortal/docs/SPEC.md` §2.3; `ASSUMPTION`: parent may raise up to `640` for `11-13`).
   - Forces `reasoning_effort: "none"` so hidden chain-of-thought cannot leak or bypass output filtering.
   - Avoids double-prompting when `KidsPortal` is the caller: if `X-Portal-Client-App` is `KidsPortal` and the request already carries `KidsPortal`'s signed/verified app identity, Host still keeps Stage 1 & Stage 3 active and enforces ceilings (`max_tokens`, `reasoning_effort: "none"`) while letting `KidsPortal`'s activity-specific story/homework system prompt compose cleanly beneath the Host's core safety preamble (`ASSUMPTION`).
3. **Stage 3 — Streaming sentence-buffered output filter:**
   - Wraps `IResponseSink` with a sliding sentence/clause buffer (up to sentence terminator or 80 chars) before flushing SSE tokens to the client.
   - Scans each buffered segment against the Refusal Topic Matrix, 20-locale profanity/slur list, external URL/URI patterns (`http://`, `https://`, `mailto:`, `ms-`, file paths), and PII patterns.
   - On hit mid-stream: cancels the engine generation token immediately, discards the buffered unsafe segment, logs the category count in the local Child Activity Summary, and emits a clean SSE termination with a calm fallback notice.

### 5.4 Parent-viewable local activity summary (and adult privacy boundary)

- **Child Activity Summary (`<data>/household-activity/<member_id>.json`):**
  - Retains rolling 7 local days (same retention window as `DeviceStatsStore.DaysKept = 7`).
  - Stores **only** per-day aggregate counts: requests, tokens, images, speech narrations, active devices used, high-level activity/topic category counts (when `RecordActivitySummary == true`), and safety-filter block counts grouped by refusal category (`self_harm`, `violence_weapons`, `adult_sexual`, `grooming_pii`, `illegal_substances`, `cheating_unsafe_diy`, `custom_topic`) with timestamp and age band.
  - **No raw prompts or transcripts** are stored on Host (consistent with `KidsPortal/docs/SPEC.md` §2.2.4 privacy minimisation and UK AADC Standard 11).
  - Parents can click **Clear activity** inside the PIN-protected Household view to delete `<member_id>.json` immediately (atomic/scoped delete restricted strictly to `<data>/household-activity/mem_*.json`).
- **Adult privacy boundary (`Admin` and `Member`):**
  - `household-activity/` files are **never created** for `Admin` or `Member` roles.
  - Adult profiles only surface existing `DeviceStatsStore` aggregate counters (requests/tokens/images/videos/last model/speed) on `DevicesPage.xaml` — zero chat content, zero topic labels, zero prompt visibility.
- **KidsPortal capability discovery:**
  - `GET /host/capabilities` adds an optional read-only `household` block for the calling device (`{ "member_role": "child", "age_band": "8-10", "bedtime_active": false, "allow_image_gen": false, "quotas": { "requests_remaining": 42, "images_remaining": 0 } }`) so `KidsPortal` can show accurate remaining budgets, hide disabled features (e.g., AI colouring pages when `allow_image_gen == false`), and display the UK AADC Standard 11 transparency banner without exposing any other household member's data (`ASSUMPTION`).

---

## 6. Reuse of existing `"busy while gaming"` switch (mandatory)

Per `inbox.md` line 206: *"The 'busy while gaming' switch already exists, so reuse it."*

- **Existing UI control:** `DevicesPage.xaml` lines 11–24 already render the PC-wide `DevicesGaming` `ToggleSwitch` bound to `DevicesViewModel.GamingMode` (`RemoteSettings.GamingMode`), with live status text (`GamingStatusText`).
- **Existing remote gate:** `DeviceGate.GamingBusyNow` (`_gamingMode() && _busy.IsBusy()`) already checks `RemoteSettings.GamingMode` + `IBusyDetector` and refuses calls with `503 host_busy_gaming` (`Retry-After: 30 s`).
- **Existing local media pause:** `GamingPause` (`Portal.AiHost.Core.Generation.GamingPause`, wired in `HostShell.cs` with `FullScreenGameDetector` and `PauseMediaJobsWhileGaming`) already pauses heavy video jobs with 5 s engage / 10 s release hysteresis.
- **Household integration rule:**
  - **Do NOT add a new gaming switch** to Household member cards, Household settings, or Child policy flyouts.
  - All household members on paired devices automatically respect the single existing `DevicesGaming` toggle via `DeviceGate.GamingBusyNow`.
  - When `GamingBusyNow` is true, `DeviceGate.Check` returns `503 host_busy_gaming` for every paired device (Adult, Member, and Child alike), and `KidsPortal` falls back seamlessly to its bundled offline stories, quizzes, colouring templates, and Windows `SpeechSynthesizer` (`KidsPortal/docs/SPEC.md` §2.4).
  - Unattended / Tier 3 batch jobs from household members continue to wait on `GamingPause` (`IMediaPause`) without duplicating detection logic.

---

## 7. Control pipe protocol (`Portal.AiHost.Contracts.Control`)

All Household mutations go through the existing authenticated Windows named-pipe control channel (`PipeHostControl` / `ControlPipeServer`), never over the LAN HTTP API (so paired devices cannot escalate their own roles or quotas):

| Pipe command | Request DTO | Behaviour |
|---|---|---|
| `household.get` | *(none)* | Returns `HouseholdStatus`: list of `HouseholdMemberSummary` (including bound `DeviceIds`, today's aggregated usage, active bedtime state, and `ChildActivitySummary` for `Child` members) + `PinConfigured` boolean. |
| `household.member_upsert` | `UpsertHouseholdMemberCommand` | Creates or updates a `HouseholdMember` (`DisplayName`, `Role`, `PriorityTier`, quotas, bedtime windows, `AllowedModels`, `ChildPolicy`). Validates ranges and fails closed on invalid inputs. |
| `household.member_remove` | `RemoveHouseholdMemberCommand` | Removes member, unbinds (and optionally pauses) their devices, and deletes any `household-activity/<member_id>.json`. |
| `household.device_assign` | `AssignDeviceMemberCommand` | Sets `PairedDevice.MemberId` + `CachedMemberRole`. Forces `ModelControl = false` and cancels active sessions if newly assigned to a `Child`. |
| `household.activity_clear` | `ClearChildActivityCommand` | Deletes `<data>/household-activity/<member_id>.json` for one `Child` member. |
| `household.pin_set` / `household.pin_verify` / `household.pin_reset` | `HouseholdPinCommand` | Sets, verifies, or recovers (via 16-char offline recovery code) the optional local Admin PIN. |

---

## 8. UI, PIN protection, accessibility & 20-locale localization

### 8.1 Placement and navigation (2-click rule)

Household management lives directly on the existing **Devices and apps** -> **Devices** page (`src/PortalAIHost.App/Pages/DevicesPage.xaml`), preserving the existing `DevicesGaming` card at the top:

1. **Existing `DevicesGaming` card** (untouched, reused as-is).
2. **Household card / section** (directly below `DevicesGaming`, above the paired devices list):
   - Header: `Household` + action buttons: **Add person** (`+`) and **Admin PIN** (lock/shield icon).
   - Compact member list showing each person's name, role badge (`Admin`, `Member`, `Child`), bound device count, today's usage summary (`requests / tokens / images`), bedtime status chip when active, and **Edit** / **Activity** (for `Child` only) / **Remove** buttons.
3. **Paired device cards** (existing `ItemsControl`):
   - Adds a compact **Person** `ComboBox` (options: `Unassigned` + household members) on each device card (inside the card or its **Limits** flyout) so assigning a device to a person takes 2 clicks.
   - When a device is bound to a `Child`, the card shows a clear `Kids-safe` badge and disables the `ModelControl` toggle with an explanatory tooltip.
4. **Member Editor dialog / flyout:**
   - Name (`TextBox`, max 40 chars), Role (`ComboBox`: `Admin` / `Member` / `Child`), Priority (`ComboBox`: `Standard` / `Equal` / `Child` / `Batch`).
   - Daily limits (`NumberBox` controls for Requests, Tokens, Images, Videos — blank = unlimited).
   - Bedtime / quiet window (`ToggleSwitch` + 24-hour `TimePicker` From/To + optional Weekend override toggle).
   - **Kids-safe section** (visible only when Role == `Child`): Age band (`5–7`, `8–10`, `11–13`), Socratic homework toggle, Allow image creation toggle (default Off) + Colouring pages only toggle, Approved voices checkboxes, Blocked words list (`TextBox` comma/line-separated).
5. **Child Activity Summary flyout / dialog** (visible only for `Child` members):
   - Today & 7-day request/token/image/speech counts, active topics, safety-block counts by category, and **Clear activity** button with confirmation.

### 8.2 PIN-protected admin controls

- **Optional by default** on single-user PCs; prompted when creating the first `Child` profile (`ASSUMPTION`: strongly recommended whenever a `Child` profile exists on a shared family PC).
- **Cryptographic design (identical to `KidsPortal/docs/SPEC.md` §2.2.1):**
  - 4–8 digit PIN hashed with `Rfc2898DeriveBytes.Pbkdf2` (HMAC-SHA256, `600,000` iterations, 16-byte random salt, 32-byte hash) and compared via `CryptographicOperations.FixedTimeEquals`.
  - Stored DPAPI-encrypted via `IHostKeyProtector` in `<data>/household-pin.bin` (never logged, never in `settings.json`).
  - Persisted exponential brute-force backoff: 1–3 immediate, 4–5 = `30 s`, 6–7 = `2 min`, 8–9 = `10 min`, 10+ = `30 min`.
  - One-time 16-character offline **Recovery Code** shown once on PIN creation (stored hashed in `household-pin.bin`) for 100% offline reset.
- **What the PIN guards (when enabled):** creating/editing/removing household members, reassigning a `Child` device, changing quotas/bedtime/Child policy, viewing or clearing Child Activity Summary, and disabling the PIN. Reading the current status on `DevicesPage` does not require the PIN; any mutating control or Child Activity button opens the modal PIN challenge and stays unlocked for 5 minutes (or until the user clicks **Lock now** or leaves the page).

### 8.3 Labels, tooltips & accessibility

- **Labels and tooltips only:** Every button, toggle, picker, and badge uses a short concise label (1–4 words) with explanatory detail placed in `ToolTipService.ToolTip` and `AutomationProperties.HelpText` — no walls of inline help prose.
- **Accessibility rules:**
  - Every interactive control (`Button`, `ToggleSwitch`, `ComboBox`, `NumberBox`, `TimePicker`, `TextBox`) has localized `AutomationProperties.Name` (and `HelpText` where helpful).
  - Every decorative `FontIcon` sets `AutomationProperties.AccessibilityView="Raw"`.
  - `ScrollViewer` on `DevicesPage.xaml` keeps `IsTabStop="False"` (verified unconditional focusable children: `DevicesGaming` toggle).
  - PIN errors, lock/unlock state changes, and saved quota updates announce via `AutomationPeer.RaiseNotificationEvent` so screen readers report status cleanly.
  - Full keyboard traversal (`Tab`, `Enter`, `Escape` to close flyouts/PIN modal).

### 8.4 Localization (20 locales, `.resw` middle-block rule)

All new UI strings (`Household_*` and `Vm_Household*` keys) must be added to **all 20** shipped `src/PortalAIHost.App/Strings/<locale>/Resources.resw` files:
`ar-SA` (RTL), `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.

- **`.resw` middle-block rule:** Insert new `<data>` entries in the existing middle block of each `Resources.resw` (never after `</root>` and preserving existing UTF-8 BOM and XML formatting).
- **`ar-SA` RTL:** Verified layout mirroring for member rows, badges, and bedtime `TimePicker` pairs.
- **USER-GUIDE.md:** Updated from the real implemented UI only (never ahead of code) during the implementation PR `fleet/host-household`.

---

## 9. Feedback & learning

Per the standing fleet feedback rule (`inbox.md` lines 302–317):

- **Global "Send feedback" entry:** Reuses Portal AI Host's existing **Send feedback** entry (Settings / Help) supporting **Idea / Problem / Praise**, an optional window-only screenshot (`PrintWindow` on the app's own `HWND`, never full-screen), a clear preview of what will be sent before submission, and the existing opt-out Sentry user-feedback channel.
- **Local-first safety & quota tuning loop:**
  - Inside the PIN-protected **Child Activity Summary**, a parent can mark a safety-filter block category event as **"Too strict (allow topic)"** to add a local parent-reviewed topic allowance or remove a custom blocked term on this PC.
  - Inside **Devices -> Household**, a parent can adjust quotas/bedtime directly from a "Limit reached today" indicator (`+15 min today` / `+10 requests today` one-day override `ASSUMPTION`).
  - All local tuning rules are stored in `<data>/household.json` (or `<data>/household-tuning.json`), viewable and clearable in **Settings -> Feedback & learning**.
- **Developer loop & child-privacy hard stop:**
  - Opt-in aggregated feedback never includes household member names, device names, prompts, replies, audio, or images.
  - **Child data is never eligible for upload:** the optional `"Include this example"` checkbox is **disabled/absent** for any `Child`-profile event so child inputs or outputs can never leave the PC under any circumstance.

---

## 10. Implementation slices (proposed for `fleet/host-household`)

1. **Core & Contracts:** `HouseholdRoles`, `HouseholdMember`, `ChildSafetyPolicy`, `HouseholdStore` (`household.json`), `PairedDevice.MemberId` + `CachedMemberRole` (`DeviceStore` schema v2), `DeviceStatsStore` image/video/speech counters + member roll-up, `ErrorCodes` (`household_quota_reached`, `household_bedtime`, `household_policy_blocked`, `household_safety_blocked`), and `HouseholdPinStore` (PBKDF2 + DPAPI + backoff).
2. **Server & Pipeline Enforcement:** `DeviceGate.Check` member/bedtime/quota/gaming-reuse updates, `LanServer` child route/relay/voice/image/video/model guards, 4-tier priority mapping, `IChildSafetyPipeline` (Stage 1/2/3), `ChildActivityStore`, and `GET /host/capabilities` `household` block.
3. **Control Pipe & Service Wiring:** `household.*` commands in `ControlPipeServer` / `PipeHostControl` / `HostShell.cs` (reusing existing `RemoteSettings.GamingMode` and `GamingPause`).
4. **UI & 20-Locale Strings:** `DevicesPage.xaml` Household card, device-to-person picker, Member Editor dialog, Child Activity Summary dialog, PIN gate dialog, accessibility pass, 20-locale `.resw` middle-block translations, and `docs/USER-GUIDE.md` update from real code.

---

## 11. Test plan

All tests run offline and deterministically (using injectable `TimeProvider`, `TimeZoneInfo`, `IBusyDetector`, temp data folders, and loopback-only test listeners):

### 11.1 Quota enforcement tests (`Portal.AiHost.Core.Tests`, `Portal.AiHost.Server.Tests`)
- Multi-device aggregation: two paired devices bound to the same `HouseholdMember` share `MaxRequestsPerDay`, `MaxTokensPerDay`, `MaxImagesPerDay`, and `MaxVideosPerDay`; hitting the member cap on Device A causes Device B to receive `429 household_quota_reached` with `Retry-After` and structured `details`.
- Local midnight rollover: advancing fake `TimeProvider` past local midnight resets member and device daily counters cleanly.
- Strictest-wins composition: lower device limit triggers `429 device_limit_reached`; lower member limit triggers `429 household_quota_reached`.
- Unassigned devices (`MemberId == null`): continue to behave identically to schema v1 with zero regressions.

### 11.2 Child-profile route & policy restriction tests
- Voice cloning blocked: `POST /host/voices`, `PATCH /host/voices/{id}`, `DELETE /host/voices/{id}` return `403 household_policy_blocked` (`voice_cloning_blocked`).
- Speech allowlist: `POST /host/speech/jobs` succeeds for built-in or `AllowedVoices` entries and returns `403 household_policy_blocked` (`voice_not_allowed`) for unapproved voices.
- Image generation default-off & opted-in wrapper: `POST /host/image/jobs` returns `403 household_policy_blocked` (`image_gen_blocked`) when `AllowImageGen == false`; when `AllowImageGen == true` and `ColouringPagesOnly == true`, Host enforces the safe wrapper, negative prompt, and 80-char subject cap.
- Video generation & Model control blocked: `POST /host/video/jobs`, `POST /host/models/load`, `POST /host/models/unload`, `POST /host/placement` return `403 household_policy_blocked`; assigning a device with `ModelControl = true` to a `Child` forces `ModelControl = false`.
- Relay blocked for `Child`: requests arriving with `viaBridge == true` return `403 household_policy_blocked` (`relay_blocked`).
- Uncensored / disallowed model blocked: requests naming an uncensored or non-allowlisted model return `403 household_policy_blocked` (`model_blocked`).
- Safety filter hooks: Stage 1 blocks PII, prompt injection, Refusal Topic Matrix terms, and parent `BlockedTerms` with `403 household_safety_blocked`; Stage 2 prepends age-band system prompt, caps `max_tokens` (`180`/`320`/`480`), and forces `reasoning_effort: "none"`; Stage 3 aborts mid-stream on unsafe output and increments only the local category counter.

### 11.3 Bedtime & quiet window tests
- Midnight-crossing window (e.g., `20:00` – `07:00`): `Child` requests at `20:00` and `06:59` return `403 household_bedtime` with exact `retry_after_ms` to `07:00`; requests at `07:00` and `19:59` are allowed.
- Weekend override (`WeekendBedtimeStart`/`End`): Saturday/Sunday uses weekend schedule; Monday–Friday uses weekday schedule.
- Adult quiet hours: `Member` / unassigned device in quiet hours continues to return `503 device_quiet_hours`.

### 11.4 Gaming-pause reuse tests
- Single switch verification: toggling `RemoteSettings.GamingMode` (`DevicesGaming`) with a fake `IBusyDetector` returning `true` causes `DeviceGate.Check` to return `503 host_busy_gaming` for `Admin`, `Member`, `Child`, and unassigned devices alike.
- Precedence check: pause and bedtime/quiet hours still evaluate before `host_busy_gaming`, and `host_busy_gaming` evaluates before daily quota checks (so gaming refusals do not burn daily quotas).
- Local media `GamingPause` hysteresis tests remain green with zero duplicate state or settings keys.

### 11.5 Priority, PIN, privacy & UI/localization tests
- Priority tiers: local PC interactive preempts adult remote interactive, which preempts child interactive, which preempts batch.
- PIN security: PBKDF2 hash verification with `FixedTimeEquals`, persisted exponential backoff across store reload, and offline 16-char recovery code reset.
- Privacy isolation: `Adult` / `Member` calls never create `household-activity/` files and never persist prompt/reply text; `ChildActivityStore` stores only category counts/timestamps and deletes cleanly on `ClearChildActivity`.
- Localization & XAML: all 20 `Resources.resw` files parse as valid XML with UTF-8 BOM and contain every new `Household_*` / `Vm_Household*` key; `DevicesViewModel` unit tests verify member CRUD, device binding, and PIN gating.
