# Portal AI Host — Linux UMA AI Server Architecture & Implementation Spec

- **Status:** `SPEC FIRST` — **`NEEDS-COORDINATOR`** review before any code implementation
- **Spec branch:** `fleet/host-linux-ai-server-spec`
- **Target document:** `docs/specs/linux-ai-server.md`
- **Related specs & docs:**
  - [remote-v1.md](../remote-v1.md) — LAN pairing, P-256 request signing, pinned TLS transport (`48123`)
  - [client-mode-v1.md](../client-mode-v1.md) — client mode routing, `serves_from`, and local fallback semantics
  - [gpu-vendors.md](gpu-vendors.md) — ROCm/HIP vs Vulkan backend selection and unified-memory policy
  - [host-dashboard.md](host-dashboard.md) — per-model speed, memory, and thermal telemetry
  - [SPEC-GAPS.md](../SPEC-GAPS.md) (§8 HomeLab dashboard tab & Wake-on-LAN design)

> **Scope & Safety Rules:**
> - This document is a specification only; no source code or catalogue files are modified here.
> - Unverified runtime or kernel behaviours are explicitly marked **`ASSUMPTION`** and must be verified on real hardware before implementation is marked complete.
> - Generic public terminology is used throughout (`UMA Linux server`, `direct 10GbE/USB4 link`, `workstation`, `peer host`).

---

## 1. Purpose & Goals

1. Let a high-memory **UMA Linux server** (for example, a 128 GiB unified-memory APU system connected to a Windows workstation over a **direct 10GbE or USB4 link**, plus optional trusted private LAN) act as the primary heavy-inference compute node for **Portal AI Host** on Windows.
2. Unlock **110–120 GiB of dynamic unified GPU memory (GTT)** on Linux for large LLMs (`~122B` Q4 MoE/dense), mid-tier models (`~30B`), and high-resolution image/video workflows without Windows' static BIOS carve-out and split shared-memory bottlenecks.
3. Deliver value in **two clean phases**:
   - **Phase 1 (Immediate, no full Host port):** Standard Linux inference services (`llama-server` Vulkan/HIP + `ComfyUI`) managed by `systemd` behind a small authenticated TLS shim, paired with Windows **Portal AI Host** UI (`Remote AI server` card, remote-budget fit checks, model picker indicator, remote NVMe download targeting, and `"Fall back to this PC"`).
   - **Phase 2 (Full parity port):** Headless **`PortalAIHost.Service`** compiled for Linux x64 (`.NET 10`), replacing the Phase-1 shim with full engine supervision, unified `/host/*` + `/v1/*` + MCP parity, and native `PeerHostHub` integration.

---

## 2. Why Linux UMA GTT vs Windows Carve-Out

On unified-memory APUs (128 GiB physical LPDDR5x shared between CPU and integrated GPU), Windows and Linux manage GPU memory fundamentally differently:

| Dimension | Windows 11 (WDDM + Static BIOS VGM) | Linux (`amdgpu` + `TTM` / GTT) |
|---|---|---|
| **BIOS / Firmware Carve-Out** | Typically set high (e.g., 96 GiB static VGM) so `VK_MEMORY_HEAP_DEVICE_LOCAL_BIT` (`heap1`) is large enough for big models. Memory carved out in BIOS is **permanently invisible** to Windows OS/CPU when AI is idle. | Set to **minimum** (e.g., 512 MiB–2 GiB for display/firmware). Nearly all physical RAM remains normal Linux OS memory until an engine actually allocates it. |
| **Shared / Spill Memory Pool** | WDDM exposes `SharedSystemMemory` (`heap0`, capped at ~50% of OS-visible RAM — e.g., ~15.8 GiB out of 31.6 GiB remaining on a 128 GiB system). Dedicated (`heap1`) and shared (`heap0`) are **two separate pools** with different bandwidth/WDDM paging paths. | `amdgpu` allocates GPU-mapped buffers dynamically into the **Graphics Translation Table (GTT)** backed by `TTM` page pools across system RAM, providing **one unified ~110–120 GiB GPU-addressable pool** on demand. |
| **Desktop / Display Reserve** | Windows Host must enforce a DWM/desktop reserve (`UmaDesktopReserveMinBytes` = 10 GiB or `10%`, plus `10%` headroom in `PlacementPlanner.cs`) and forbid automatic `heap0` spill (`AllowSharedMemorySpill` defaults to `false`). | On a headless or minimal-compositor Linux AI server, display reserve is negligible (< 1–2 GiB); reserving `8–16 GiB` for the Linux kernel, page cache, and daemons leaves **110–120 GiB** cleanly usable by Vulkan and ROCm/HIP. |
| **Large Model Impact (~122B Q4)** | A ~75–98 GiB weight + KV footprint either crowds the 96 GiB static carve-out after desktop reserve/headroom or spills into `heap0` with degraded throughput. | Fits cleanly inside a single contiguous/GTT-backed GPU allocation (`~110–120 GiB` budget) with full memory bandwidth and zero static idle waste. |

---

## 3. Existing Foundations in `PortalAIHost`

Every Phase-1 and Phase-2 feature builds on verified contracts, stores, and security primitives already present in `PortalAIHost`:

| Existing Component | Verified Repo Path | What Already Exists | How This Spec Builds on It |
|---|---|---|---|
| **Remote LAN Backends & Fallback** | `src/Portal.AiHost.Core/Backends/ExternalBackendHub.cs`, `BackendStore.cs`, `LoopbackGuard.cs` | `ExternalBackendHub` (30 s `HealthCheckInterval`, `RetryAfterMs = 5000`, `IsRemoteBackend`, `SetFallbackToLocal`), `BackendStoreData.FallbackToLocal` in `backends.json`, `LoopbackGuard.IsPrivateLanAddress` (RFC1918, IPv4/IPv6 link-local, ULA `fc00::/7`). | Reuses private-LAN enforcement, 30 s health check loop, offline state tracking, and non-blocking `"Fall back to this PC"` semantics. |
| **Paired Peer Hosts & E2E Routing** | `src/Portal.AiHost.Core/Remote/Peers/PeerHostStore.cs`, `PeerHostHub.cs`, `PeerHostRouter.cs` | `PeerHostStore` (`peers.json`, per-peer `ClientStateStore`), `PeerHostHub.VerifyPairedPeer` (enforces pinned SHA-256 cert fingerprint + P-256 device key before dispatch, rejects unpaired targets with 403), `PeerHostRouter.TryHandleAsync` (routes chat, embeddings, image, video, speech; honours `X-Portal-Local-Only` and `X-Portal-Peer-Host`; shares `FallbackToLocal`). | Phase-1 Linux server registers/pairs using the same `RemoteHostLink` / `PeerHostHub` security model; Phase-2 Linux `PortalAIHost.Service` becomes a native `StoredPeerHost`. |
| **LAN Pairing & Request Signing** | `src/Portal.AiHost.Core/Remote/Client/RemoteHostLink.cs`, `RemoteNetwork.cs`, `docs/remote-v1.md`, `src/Portal.AiHost.Contracts/RemoteDtos.cs` | TLS 1.2/1.3 on `RemoteApi.DefaultPort` (`48123`), 12-char Crockford base32 pairing code (`POST /pair/start`, `/pair/finish`), pinned cert fingerprint, `PORTALAI1` ECDSA P-256 request signatures, `RemoteLinkState` (`Connected`, `Connecting`, `Unreachable`, `Revoked`, `FingerprintChanged`). | Phase-1 Linux shim implements the minimal `remote-v1.md` TLS + pairing + `PORTALAI1` verification surface so Windows Host reuses `RemoteHostLink` without weakening auth. |
| **ComfyUI Connector** | `src/Portal.AiHost.Core/Backends/ComfyUi/ComfyUiBackend.cs`, `ComfyUiGuard.cs`, `ComfyUiStore.cs` | `ComfyUiBackend` (`POST /prompt`, `GET /history/{id}`, `GET /view`, `GET /system_stats`) with `ComfyUiGuard` private-address checks. | Linux ComfyUI service runs bound to `127.0.0.1` behind the authenticated Phase-1 TLS shim (or native Phase-2 Host connector), never exposed unauthenticated. |
| **Memory Budget & Model Fit Check** | `src/Portal.AiHost.Models/Planning/ModelFitCheck.cs`, `PlacementPlanner.cs`, `PerformanceModel.cs`, `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Memory.cs`, `src/Portal.AiHost.Contracts/HostDtos.cs` | `MemoryBudgetStatus` (`IsUnifiedMemory`, `VariableGraphicsMemoryBytes`, `DedicatedVramBytes`, `DedicatedVramFreeBytes`, `SharedVramBytes`, `SharedVramFreeBytes`, `DesktopReserveBytes`, `DedicatedFitBudgetBytes`), `ModelFitCheck.Evaluate`, `PerformanceModel.BestGpuProfile`. | Extended to evaluate fit against the **remote Linux server's `MemoryBudgetStatus`** (GTT budget) when targeting the remote AI server. |
| **Hardware Probe & Vulkan Heaps** | `src/Portal.AiHost.Models.Windows/Hardware/WindowsHardwareProbe.cs`, `VulkanMemoryReader.cs`, `src/Portal.AiHost.Models/Abstractions/ModelsAndHardware.cs` | `GpuProfile`, `HardwareProfile`, `MemorySnapshot`, `VK_EXT_memory_budget` heap probing. | Defines the cross-platform `IHardwareProbe` contract that Phase-2 `LinuxHardwareProbe` will implement via `/sys/class/drm`, `/proc/meminfo`, and `libvulkan.so.1`. |
| **Model Store, Split GGUF & Downloader** | `src/Portal.AiHost.Models/Store/ModelStore.cs`, `SplitGguf.cs`, `src/Portal.AiHost.Models/Download/ModelDownloader.cs` | `SplitGguf.TryParse` / `OrderFiles` (`*-0000N-of-0000M.gguf`), `.part` + `.part.json` resume sidecars, incremental SHA-256 verification, `2% + 2 GiB` headroom check. | Linux NVMe layout preserves exact split-GGUF ordering, `.part` atomic rename, and SHA-256 verification semantics for remote download targeting. |
| **WinUI Surfaces & HomeLab Spec** | `src/PortalAIHost.App/Pages/Settings/WorksWithSettings.xaml`, `DevicesSettings.xaml`, `Pages/HomePage.xaml`, `ViewModels/WorksWithViewModel.cs`, `ViewModels/WorksWithRows.cs`, `ViewModels/ModelsViewModel.cs`, `docs/SPEC-GAPS.md` (§8) | WorksWith (`PeerHosts`, `FallbackToLocal`), `PeerHostRowViewModel.CardOpacity` (`0.5` when offline), `ModelsViewModel` fit badges (`ModelRowViewModel.FitBadgeTooltip`), Home client-mode banner, HomeLab + opt-in WoL spec (`SPEC-GAPS.md` §8.5). | Hosts the `"Remote AI server"` card, dynamic model picker indicator, remote fit badges, and remote download target selector. |

---

## 4. Phase 1 — Linux Side Architecture (No Full Host Port Required)

Phase 1 runs standard Linux inference engines under `systemd` behind a small authenticated TLS gateway (`portal-ai-shim`), requiring zero `.NET` Linux port to get started.

### 4.1 Target OS & Firmware Preparation

1. **OS baseline:** Modern Linux distribution with **kernel `6.12+` (recommended `6.18+` or latest HWE)** and up-to-date `linux-firmware` (`amdgpu` firmware blobs) + Mesa `RADV` Vulkan ICD (and ROCm `7.x+` if using HIP).
2. **BIOS / UEFI settings:**
   - Set **UMA Frame Buffer Size / Dedicated GPU Carve-Out** to **Minimum** (typically `512 MiB` or `1 GiB` — only enough for early boot/TTY framebuffer).
   - Enable **Wake-on-LAN (PCIe / onboard LAN)** if using optional WoL (see §4.5).
   - Select **Performance / Balanced AC** power profile (never aggressive acoustic throttling when acting as a dedicated server).

### 4.2 Verified GTT / TTM Kernel Parameter Guidance

> **CRITICAL IMPLEMENTATION RULE:** Linux kernel `amdgpu` and `ttm` module parameters have changed across kernel versions (for example, `amdgpu.gttsize` is measured in MiB and was deprecated/removed or made read-only in some modern kernels, whereas `ttm.pages_limit` and `ttm.page_pool_size` are measured in **4 KiB pages**, and newer kernels may already size GTT dynamically or enforce different caps). **Never hardcode or guess deprecated kernel flags.**

Both the setup guide and the Phase-1 setup script MUST follow this **probe-first algorithm**:

1. **Inspect the actual installed kernel before writing any config:**
   ```bash
   uname -r
   modinfo -p amdgpu
   modinfo -p ttm
   ```
   Also inspect live sysfs parameters if modules are already loaded:
   ```bash
   grep -H . /sys/module/amdgpu/parameters/* 2>/dev/null || true
   grep -H . /sys/module/ttm/parameters/* 2>/dev/null || true
   ```
2. **Compute target memory limits dynamically from `/proc/meminfo`:**
   - Read `MemTotal` (in KiB).
   - Compute OS reserve: `os_reserve_kib = max(12 * 1024 * 1024, MemTotal / 10)` (keeps at least 12 GiB or 10% for Linux kernel, filesystem cache, and services; yields ~115 GiB GPU-allocatable on a 128 GiB server).
   - Compute target GTT bytes: `gtt_bytes = (MemTotal - os_reserve_kib) * 1024`.
   - Convert to 4 KiB pages: `ttm_pages = gtt_bytes / 4096` (using actual `getconf PAGESIZE`, falling back only if non-4K).
3. **Apply only parameters confirmed present in `modinfo -p`:**
   - If `modinfo -p ttm` lists `pages_limit` and `page_pool_size`, write `/etc/modprobe.d/portal-amdgpu-uma.conf`:
     ```text
     # Generated after verifying `modinfo -p ttm` on kernel <uname -r>
     options ttm pages_limit=<ttm_pages> page_pool_size=<ttm_pages>
     ```
   - Only add `options amdgpu gttsize=<gtt_mib>` if `modinfo -p amdgpu` explicitly lists `gttsize` AND it is writable/honoured on the installed kernel. Otherwise omit it so the kernel never logs unknown-parameter warnings or fails module options.
   - Ensure `memlock` ulimit is raised for the service user (`/etc/security/limits.d/90-portal-ai.conf`: `portal-ai soft/hard memlock unlimited`) if ROCm/HIP or pinned host buffers are used.
4. **Regenerate initramfs and verify post-reboot:**
   - Rebuild initramfs (`update-initramfs -u` on Debian/Ubuntu or `dracut --force` on Fedora/RHEL) and reboot.
   - Verify effective GTT and VRAM limits directly from sysfs and Vulkan:
     ```bash
     cat /sys/class/drm/card*/device/mem_info_gtt_total
     cat /sys/class/drm/card*/device/mem_info_gtt_used
     cat /sys/class/drm/card*/device/mem_info_vram_total
     vulkaninfo --summary | grep -E "deviceName|heap|DEVICE_LOCAL"
     ```
   - Check `dmesg | grep -iE 'amdgpu|ttm'` to confirm zero parameter errors and expected GTT size.

### 4.3 Systemd Deployment Script & Service Topology

A dedicated idempotent setup script (planned for implementation at `scripts/linux/setup-uma-ai-server.sh` after spec approval) provisions:

- **Dedicated unprivileged service account:** `portal-ai` with membership in `video` and `render` groups (no `sudo`, no login shell).
- **Direct-link network configuration:**
  - Configures the dedicated 10GbE / USB4 point-to-point interface (e.g., dedicated static RFC1918 `/30` or IPv6 link-local/ULA subnet) with optional MTU 9000 jumbo frames on 10GbE.
  - Never touches default-route / internet-facing interfaces.
- **Engine isolation (`127.0.0.1` loopback-only engines + TLS gateway on direct link):**
  - `portal-llama-vulkan.service` (or `portal-llama-hip.service`, selectable via `/etc/portal-ai/server.env`):
    - Runs `llama-server --host 127.0.0.1 --port 8081 --models-dir /var/lib/portal-ai/models/portal-store ...` (or single active model slot managed by the shim).
    - Supports both **Vulkan (`RADV`)** and **ROCm/HIP** binaries installed under `/opt/portal-ai/engines/{vulkan,hip}/`.
    - `ASSUMPTION`: Specific ROCm environment overrides (such as `HSA_ENABLE_SDMA=0` or `ROCBLAS_USE_HIPBLASLT=1`) depend on the installed ROCm 7.x minor release and kernel `amdkfd` driver and will be verified on target hardware during benchmarking (§8).
  - `portal-comfyui.service`:
    - Runs ComfyUI headless (`python main.py --listen 127.0.0.1 --port 8188 --base-directory /var/lib/portal-ai/comfyui`) using `/var/lib/portal-ai/models/comfyui/` via `extra_model_paths.yaml`.
  - `portal-ai-shim.service`:
    - Lightweight authenticated HTTPS/TLS 1.2–1.3 gateway listening on `<direct-link-ip>:48123` (`RemoteApi.DefaultPort`).
    - Hardened `systemd` unit settings on all three units: `NoNewPrivileges=yes`, `PrivateTmp=yes`, `ProtectSystem=strict`, `ProtectHome=yes`, `ReadWritePaths=/var/lib/portal-ai`, `MemoryAccounting=yes`, `Restart=on-failure`, `RestartSec=3`.

### 4.4 Models Storage Layout on Fast Local Linux NVMe

All weights reside on fast local Linux NVMe under `/var/lib/portal-ai/models/` (`PORTAL_MODELS_DIR`), structured to match `Portal.AiHost.Core.Store` invariants:

```text
/var/lib/portal-ai/
├── config/
│   ├── server.env                  # interface name, bind IP, active llama flavour (vulkan|hip)
│   ├── server-cert.pem / key.pem   # P-256 / ECDSA self-signed TLS cert (0600 portal-ai)
│   └── paired-devices.json         # paired Windows Host device_ids, P-256 public keys, tokens
└── models/
    ├── .portal-store-marker        # store ownership marker (matching ModelStore rules)
    ├── store.json                  # inventory manifest (model_id, kind, sha256, state)
    ├── portal-store/               # LLM / embedding / sd.cpp models
    │   └── <model-id>/
    │       ├── model-00001-of-00003.gguf
    │       ├── model-00002-of-00003.gguf
    │       ├── model-00003-of-00003.gguf
    │       └── *.part / *.part.json   # resumable partial downloads only
    └── comfyui/                    # ComfyUI checkpoints / diffusion_models / vae / loras
```

- **Split-GGUF integrity:** Mirrors `SplitGguf.TryParse` / `OrderFiles` rules (`*-0000N-of-0000M.gguf`); incomplete shard sets are flagged `split_incomplete` and never marked ready.
- **Catalogue SHA-256 validation:** Every file downloaded or uploaded to `/var/lib/portal-ai/models/` is written to a `.part` file, verified incrementally against the signed catalogue SHA-256, and atomically renamed into place only after hash match.

### 4.5 Optional Wake-on-LAN (WoL) Path

Building on `docs/SPEC-GAPS.md` §8.5:

1. **Linux NIC setup:**
   - Enable magic-packet wake on the wired direct-link / LAN Ethernet NIC via `ethtool -s <iface> wol g`, persisted via a `systemd-networkd` `.link` file (`WakeOnLan=magic`) or `udev` rule.
   - **USB4 / Thunderbolt caveat:** Direct USB4/USB-C IP-over-Thunderbolt links typically tear down during S5 power-off and cannot receive standard Ethernet magic packets unless the firmware exposes wake-on-USB4. Therefore, **wired PCIe/onboard Ethernet (10GbE / 2.5GbE)** is the primary WoL path, with **manual power-on fallback** clearly shown in the Windows UI whenever WoL is unconfigured or times out.
2. **Windows trigger & safety:**
   - Strictly opt-in (`homelab.wol_set_mac` / `homelab.wol_wake` control-pipe only, never automatic on launch or health check, never exposed on HTTP).
   - Sends standard 102-byte UDP port 9 magic packet on the private link subnet, polls `GET /host/ping` every 3 s for up to 90 s, and falls back gracefully to offline status + manual guidance if unanswered.

### 4.6 Tiny Authenticated Status & Control Endpoint (Phase 1 Shim)

`portal-ai-shim` terminates TLS on `<direct-link-ip>:48123`, verifies `remote-v1.md` device signatures (`PORTALAI1`), and exposes:

1. **Authenticated proxy routes** to local-only `127.0.0.1` engines:
   - `POST /v1/chat/completions`, `POST /v1/embeddings`, `GET /v1/models` -> `llama-server` (`127.0.0.1:8081`)
   - ComfyUI job relay (`POST /host/image/jobs`, `POST /host/video/jobs`, or signed ComfyUI `/prompt`, `/history/{id}`, `/view`, `/system_stats` tunnel) -> `ComfyUI` (`127.0.0.1:8188`)
2. **Read-only status & memory budget endpoint (`GET /host/status` compatible + `GET /host/linux/status`):**
   Returns JSON with `snake_case` fields matching `HostStatus` / `MemoryBudgetStatus`:
   ```json
   {
     "api_version": "1",
     "server_mode": "linux-uma-shim-v1",
     "state": "ready",
     "hardware": {
       "os": "linux",
       "arch": "x64",
       "cpu_cores": 32,
       "ram_bytes": 137438953472,
       "gpus": [
         {
           "name": "AMD UMA GPU",
           "vendor": "amd",
           "backend": "vulkan",
           "is_unified_memory": true,
           "vram_bytes": 124554051584,
           "dedicated_vram_bytes": 536870912,
           "dedicated_vram_free_bytes": 490000000,
           "shared_vram_bytes": 124017180672,
           "shared_vram_free_bytes": 120259084288
         }
       ]
     },
     "memory": {
       "is_unified_memory": true,
       "ram_limit_bytes": 124554051584,
       "ram_planned_bytes": 0,
       "ram_free_bytes": 120259084288,
       "vram_total_bytes": 124554051584,
       "vram_planned_bytes": 0,
       "vram_free_bytes": 120259084288,
       "gtt_total_bytes": 124554051584,
       "gtt_used_bytes": 4294967296,
       "gtt_free_bytes": 120259084288,
       "bios_carveout_bytes": 536870912
     },
     "loaded_models": [
       {
         "slot": "chat",
         "model_id": "example-122b-q4",
         "engine": "llama-server-vulkan",
         "state": "loaded",
         "gtt_used_bytes": 74000000000
       }
     ],
     "queue": { "running": 0, "waiting": 0 },
     "storage": {
       "models_free_bytes": 1650000000000,
       "models_total_bytes": 2000000000000
     },
     "models_directory": [
       {
         "model_id": "example-122b-q4",
         "kind": "chat",
         "total_bytes": 71800000000,
         "complete": true,
         "split_parts": 2
       }
     ]
   }
   ```
   - **Data sources on Linux:** `gtt_total_bytes` and `gtt_used_bytes` read directly from `/sys/class/drm/card*/device/mem_info_gtt_total` and `mem_info_gtt_used`; `ram_free_bytes` from `/proc/meminfo` `MemAvailable`; `storage` from `os.statvfs(PORTAL_MODELS_DIR)`; `models_directory` lists model IDs, byte sizes, and split completeness only (never arbitrary host filesystem paths outside the store).
3. **Authenticated model transfer endpoints (for §5.4):**
   - `POST /host/models/download` (pull catalogue-pinned files directly on server by `model_id` + catalogue file hashes, returning progress via `GET /host/models/downloads/{id}`).
   - `PUT /host/models/upload/{model_id}/{filename}?offset=<bytes>` (authenticated chunked stream from Windows Host for air-gapped servers without internet access).

---

## 5. Windows Host Side Design

### 5.1 `"Remote AI server"` Card & Discovery

Surface a `"Remote AI server"` card inside **PortalAIHost.App** (in **Settings > Works with** alongside `PeerHosts`, on **Home** when active, and in the planned **HomeLab** tab from `SPEC-GAPS.md` §8):

1. **Direct-link & private-LAN auto-discovery:**
   - Off-interface scanning is strictly forbidden. When the user clicks **"Look for server"** (or while the card is open and enabled), Windows Host discovers peers **exclusively** on local private/link-local NICs returned by `RemoteNetwork.LanAddresses()` (prioritising point-to-point direct 10GbE/USB4 interfaces without default gateways, then gateway private LANs).
   - Discovery uses mDNS (`_portalai-host._tcp.local`, TXT carrying `proto=1`, `os=linux`, `caps=uma-gtt` — no secrets or tokens in mDNS!) scoped to those private interfaces, plus **manual add / pair** via pairing code or QR link (`portalai://pair?...`).
   - Discovered servers still require explicit user confirmation and `remote-v1.md` pairing before any trust or model routing occurs (`PeerHostHub.VerifyPairedPeer`).
2. **Card status & controls:**
   - **Online state:** Server name, transport badge (`Direct link` / `LAN`), RTT chip (`< 1 ms`), engine flavour chip (`Vulkan` / `HIP`), and live GTT memory chip (e.g., `"112 GB available of 116 GB GTT"`).
   - **Offline state:** Calm muted card (`CardOpacity = 0.5`, matching `PeerHostRowViewModel` in `WorksWithRows.cs` / `WorksWithSettings.xaml`), `Offline` chip, last-seen timestamp, optional `"Wake server"` button (if WoL MAC is configured), and zero blocking modal errors.
   - **`"Fall back to this PC"` toggle:** Bound directly to the existing `FallbackToLocal` setting (`ExternalBackendHub.SetFallbackToLocal` / `PeerHostHub.SetFallbackToLocal`). When enabled and the remote AI server is offline (or a request carries `X-Portal-Local-Only: 1`), `PeerHostRouter.TryHandleAsync` returns `false` so local `AiHostRuntime` serves the request seamlessly if a local model fits; when disabled, requests fail fast with `503 remote_unreachable` + `Retry-After`.

### 5.2 Model Fit Pre-Checks Against Remote Server Memory Budget

Today `ModelFitCheck.Evaluate` (`src/Portal.AiHost.Models/Planning/ModelFitCheck.cs`) only accepts local `_hardwareProfile` and `_o.Hardware?.GetMemory()`. Extend fit evaluation cleanly with a target-budget abstraction:

1. **Remote budget construction (`RemoteMemoryBudgetAdapter`, proposed):**
   - When the user selects the paired Linux AI server as the active target (or views catalogue compatibility for the remote server), Host constructs a `HardwareProfile` + `MemorySnapshot` + `PlannerSettings` from the server's latest authenticated `GET /host/status` `hardware` + `memory` payload:
     - `GpuProfile` with `IsIntegrated = true`, `DedicatedVramBytes = memory.GttTotalBytes` (or `memory.VramTotalBytes` when Linux reports unified GTT as the unified GPU pool), `SharedMemoryBytes = 0` (avoid double-counting Linux GTT!), and `VramBudgetBytes = memory.GttFreeBytes` (with live committed/loaded reservations accounted for).
     - `PlannerSettings` override for Linux UMA headless mode: `UmaDesktopReserveMinBytes = 0` and `UmaDesktopReserveFraction = 0.0` (because the Linux `os_reserve` is already excluded from `gtt_total_bytes` / `ram_limit_bytes` reported by the Linux server).
2. **Planner & UI consistency:**
   - `ModelFitCheck.Evaluate(fitModel, remoteHw, remoteMem, remoteSettings)` uses the exact same `PlacementPlanner` math, so a `~122B` Q4 model that reports `No (VramShort / RamShort)` on a 16–32 GiB Windows laptop reports **`Yes`** (or `Tight`) against the remote Linux server's ~112–118 GiB GTT budget.
   - `ModelsViewModel` exposes both `LocalFit` and `RemoteFit` (proposed properties when a remote AI server is paired), never falsely claiming a 122B model fits locally if the user switches back to `"This PC"`.

### 5.3 Model Picker & Row Indicator

- Every model row (`ModelRowViewModel`) and the active model picker clearly shows where the model will execute and the live available remote memory, formatted dynamically from `MemoryBudgetStatus`:
  - **Remote online & model available on server:**
    `"Runs on Linux server (112 GB available)"` *(using dynamic `Fmt.Bytes(remoteFreeBytes)`, localized across all 20 `.resw` locales as `"Runs on {0} ({1} available)"`)*.
  - **Remote offline + `"Fall back to this PC"` ON + fits locally:**
    `"Linux server offline — runs on this PC"`
  - **Remote offline + fallback OFF (or too large for this PC):**
    `"Linux server offline"` (with calm status chip; never silently queued).

### 5.4 Remote Model Download Targeting

When downloading a catalogue model in Windows Host (`ModelsPage` -> `ModelCenter`):

1. **Destination selector:** If a paired Remote AI server is online and reports writable `storage.models_free_bytes`, the download action offers **"Download to this PC"** or **"Download to Linux server (NVMe · X GB free)"** (remembering the user's preferred target for remote-only large models).
2. **Execution flow:**
   - **Pre-flight disk check:** Verify `remote.storage.models_free_bytes >= entry.TotalBytes + max(2 GiB, entry.TotalBytes * 0.02)` (matching `ModelDownloader`).
   - **Signed-catalogue integrity:** Windows Host sends only the verified catalogue model ID, file names, pinned commit URLs, exact byte sizes, and expected SHA-256 hashes from the signed local catalogue (never arbitrary user URLs).
   - **Path A (Direct server pull, preferred):** Linux server downloads `.part` files with `.part.json` resume state, verifies SHA-256 per shard, commits atomically, and streams progress back to Windows Host (`EventDownloadProgress`).
   - **Path B (Host-relayed stream, air-gapped server):** If the Linux server has no internet access (direct link only), Windows Host downloads using `ModelDownloader` and streams verified shards over TLS `PUT /host/models/upload/{model_id}/{filename}?offset=...` with resume support and per-shard SHA-256 verification on the Linux server before atomic commit.

---

## 6. Security Model

The Linux AI server handles multi-gigabyte model files and private inference traffic; it MUST obey every security invariant in `docs/remote-v1.md`, `LoopbackGuard.cs`, and `PeerHostHub.cs`:

| Control | Requirement | Enforcement |
|---|---|---|
| **Private Link & Trusted LAN Only** | Never bind or accept connections on public internet interfaces or non-private source IPs. | Linux engines (`llama-server`, `ComfyUI`) bind strictly to `127.0.0.1`. `portal-ai-shim` (Phase 1) and `PortalAIHost.Service` (Phase 2) bind strictly to the named direct-link / private LAN interface IP and drop non-RFC1918 / non-link-local / non-ULA sources before TLS handshake (`RemoteNetwork.IsPrivateAddress`). |
| **Zero Default Open Ports** | No open ports on any interface by default until pairing/service is explicitly enabled; no unauthenticated engine ports (`8080`, `8188`) exposed on the NIC. | Linux `nftables`/`ufw` setup rule denies all incoming traffic except TCP `48123` strictly on the configured direct-link interface (plus optional mDNS UDP `5353` on that interface only if discovery is enabled). |
| **Mandatory Pairing & Cryptographic Auth** | Reuse existing Host pairing + E2E auth (`docs/remote-v1.md` + `PeerHostHub`). | 12-char Crockford base32 pairing code (5-min expiry, 5-attempt lockout), self-signed TLS cert pinned by 32-byte SHA-256 fingerprint, P-256 device keypair, `PORTALAI1` signed request headers (`X-Portal-Device`, `X-Portal-Timestamp`, `X-Portal-Nonce`, `X-Portal-Signature`), and scoped `pah_` bearer token. |
| **Fail-Closed Dispatch** | Never route to an unpaired, removed, or cert-changed server. | Windows Host runs `PeerHostHub.VerifyPairedPeer` before every request (`403` on unpaired/revoked/fingerprint mismatch; never silent re-pinning). |
| **No Remote WoL or Path Traversal** | Prevent remote wake abuse and filesystem escape. | WoL remains strictly local control-pipe only (`SPEC-GAPS.md` §8.5). Linux `models/` endpoints validate `model_id` and `filename` against strict allowlists, reject symlinks/junctions (`SourceIsLink` invariant), and never accept arbitrary paths. |

---

## 7. Phase 2 — Headless Linux `PortalAIHost.Service` Port

Phase 2 replaces the Phase-1 `portal-ai-shim` + standalone engine units with a native headless build of `PortalAIHost.Service` on Linux x64, eliminating protocol translation and giving full feature parity:

1. **Project & Target Framework Split:**
   - Keep `Portal.AiHost.Contracts`, `Portal.AiHost.Core`, `Portal.AiHost.Models`, `Portal.AiHost.Server`, and `Portal.AiHost.Engine` strictly `net10.0` (OS-agnostic; zero Win32 P/Invoke).
   - `PortalAIHost.Service` multi-targets `net10.0-windows` and `net10.0` (`linux-x64` RID), selecting `Portal.AiHost.Platform.Windows` on Windows and a new **`Portal.AiHost.Platform.Linux`** assembly on Linux.
2. **Linux Platform Implementations (`Portal.AiHost.Platform.Linux`):**
   - `LinuxHardwareProbe : IHardwareProbe` — reads `/proc/meminfo`, `/sys/class/drm/card*/device/mem_info_*`, Vulkan heaps (`libvulkan.so.1` `VK_EXT_memory_budget`), optional ROCm/HIP target detection (`rocminfo` / `libamdhip64.so` `gfx*`), and `statvfs` drives.
   - `LinuxMemorySnapshot` — maps `amdgpu` GTT pool cleanly into `GpuProfile` + `MemoryBudgetStatus` without Windows DWM/shared-split distortions.
   - `LinuxProcessUsageProbe : IProcessUsageProbe` — reads `/proc/<pid>/statm` (RSS) and `/sys/class/drm/card*/device/mem_info_gtt_used` / `/proc/<pid>/fdinfo/*` (`drm-memory-gtt`, `drm-memory-vram`) for per-engine telemetry fed into `UsageSampler` (`src/Portal.AiHost.Core/Runtime/UsageSampler.cs`).
   - `LinuxSecretProtector : ISecretProtector` — stores device/app secrets with `0600` permissions encrypted via systemd `LoadCredentialEncrypted=` or kernel/user keyring (never plaintext when encrypted credential storage is available).
   - `UnixSocketControlTransport` — replaces Windows Named Pipes (`\\.\pipe\PortalAIHost.Control.<UserSID>`) with a `0600` Unix domain socket (`$XDG_RUNTIME_DIR/portal-ai-host.sock` or `/run/portal-ai-host/control.sock`) for headless CLI management (`portal-host-ctl`).
3. **Engine & API Parity:**
   - `EngineSupervisor` manages Linux `llama-server` (Vulkan and ROCm/HIP), `stable-diffusion.cpp` (or `ComfyUI`), `whisper-server`, and `voice-server` with identical idle-unload, restart-backoff, and queue priority semantics.
   - Full parity for `/host/*`, `/v1/*`, Model Control (`client.remote_load`), MCP tools, and `PeerHostHub` / `PeerHostRouter` on Windows — Windows Host requires zero changes between late Phase 1 and Phase 2 because both speak the same `remote-v1.md` + `HostStatus` contract on port `48123`.

---

## 8. Benchmark Plan: Windows Vulkan vs Linux Vulkan vs Linux HIP

Once Linux is installed by the owner on the UMA server hardware, the same models will be benchmarked side-by-side under controlled conditions to guide `Auto` backend defaults and published speed estimates.

> **Integrity Rule:** All cells below are intentionally blank (`PENDING`) until real measurements are captured on physical hardware. Never fill in estimated or extrapolated numbers as measured results.

### 8.1 Controlled Test Protocol

- **Environment record:** Exact Linux kernel (`uname -r`), Mesa/RADV version, ROCm/HIP version, `llama.cpp` commit/tag, `ComfyUI` / `sd.cpp` commit, Windows Adrenalin driver version, BIOS UMA carve-out setting, and link type (direct 10GbE / USB4).
- **Fixed inference parameters:** Deterministic seed, `temperature = 0.0`, identical context length (`n_ctx = 8192` for chat), identical prompt suite (short ~256 tok and long ~4096 tok prefill), 1 warm-up run discarded, **median of 3 measured runs**.
- **Thermal & power capture:** Record idle baseline, peak package/APU power (W), and peak GPU temperature (°C), plus a sustained 10-minute stability check to verify zero clock throttling or `amdgpu` ring/VM resets (`dmesg`).

### 8.2 Comparison Matrix

| Workload | Model & Quant | Backend / OS | Prompt Prefill (`tok/s`) | Generation (`tok/s`) | TTFT (`ms`) | Cold Load (`s`) | Peak GTT / VRAM (`MiB`) | Peak RAM (`MiB`) | Thermal / Power Stability |
|---|---|---|---|---|---|---|---|---|---|
| **Large LLM (~122B MoE/Dense)** | `~122B` Q4 | Windows Vulkan | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Large LLM (~122B MoE/Dense)** | `~122B` Q4 | Linux Vulkan (RADV) | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Large LLM (~122B MoE/Dense)** | `~122B` Q4 | Linux ROCm / HIP | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Mid LLM (~30B)** | `~30B` Q4_K_M | Windows Vulkan | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Mid LLM (~30B)** | `~30B` Q4_K_M | Linux Vulkan (RADV) | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Mid LLM (~30B)** | `~30B` Q4_K_M | Linux ROCm / HIP | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Image Gen (SDXL 1024×1024, 30 steps)** | SDXL FP16 / Q8 | Windows (`sd.cpp` Vulkan / ComfyUI) | — | `PENDING` (`s/step` + total `s`) | — | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Image Gen (SDXL 1024×1024, 30 steps)** | SDXL FP16 / Q8 | Linux Vulkan (`sd.cpp` / ComfyUI) | — | `PENDING` (`s/step` + total `s`) | — | `PENDING` | `PENDING` | `PENDING` | `PENDING` |
| **Image Gen (SDXL 1024×1024, 30 steps)** | SDXL FP16 / Q8 | Linux ROCm / HIP (ComfyUI) | — | `PENDING` (`s/step` + total `s`) | — | `PENDING` | `PENDING` | `PENDING` | `PENDING` |

---

## 9. Open Assumptions & Verification Checklist

1. **`ASSUMPTION` — Kernel-specific GTT/TTM parameter names:** Target kernel `modinfo -p amdgpu` and `modinfo -p ttm` output will be captured on the installed Linux kernel before finalizing `scripts/linux/setup-uma-ai-server.sh`.
2. **`ASSUMPTION` — ROCm/HIP stability vs Vulkan on Linux UMA:** `llama.cpp` HIP and ComfyUI ROCm stability on the target UMA GPU architecture will be validated against Linux `RADV` Vulkan using the §8 benchmark matrix before making HIP the default over Vulkan.
3. **`ASSUMPTION` — USB4 vs 10GbE Wake-on-LAN:** Standard S3/S5 magic-packet WoL requires wired Ethernet NIC wake support; USB4/Thunderbolt point-to-point links may require manual wake or a secondary wired LAN NIC.
4. **Coordinator gate before code:** Implementation branches (Phase-1 Linux scripts/shim, Windows Host `"Remote AI server"` card + remote fit/download wiring, and Phase-2 Linux `.NET` platform project) must wait for coordinator sign-off on this spec.
