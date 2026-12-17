# Host-to-Host Pairing (Upstream Backend Host) — Specification

**Status:** Spec (Step 0)  
**Target:** Portal AI Host (`Portal.AiHost.Contracts`, `Portal.AiHost.Core`, `Portal.AiHost.Server`, `PortalAIHost.App`)

## 1. Goal

Allow one Portal AI Host instance (for example, an always-on NAS or lightweight PC) to pair with a stronger Portal AI Host on the LAN (for example, an AI Max workstation) and forward inference jobs to it transparently, reusing the existing LAN pairing protocol (`Portal.AiHost.Client`) and per-app compute routing.

## 2. Reuse & Architecture

- **Transport & Pairing:** Reuse `Portal.AiHost.Client` device-pairing tokens and TLS/LAN discovery (`s17` LAN access) — the downstream Host registers as a paired device on the upstream Host with `device_kind = "host"`.
- **Loop Prevention:** Every forwarded request carries an `X-Portal-Hop-Count` header (max = 1) and `X-Portal-Origin-Host` ID. A Host receiving `hop >= 1` or its own `Origin-Host` ID rejects forwarding (`400 loop_detected`) and never re-forwards.
- **Capabilities Aggregation:** Downstream `GET /host/capabilities` merges local capabilities with upstream capabilities (tagging upstream-only models/modalities with `provider = "upstream:<hostName>"`) so client apps (AI Portal, Voice Portal, Music Portal, Studio Portal) need zero protocol changes.
- **Fallback Policy:**
  - `PreferUpstream` (default when paired): route to upstream Host when online; optionally fall back to local engine if upstream is asleep/offline.
  - `UpstreamOnly`: never load heavy models locally; return clear `upstream_offline` status when the upstream Host is unreachable.
  - `LocalOnly`: keep pairing saved but run all jobs locally.

## 3. State Model (Controls Rule)

`UpstreamHostStateModel` in `Portal.AiHost.Core`:

| State | Honest status line | Primary action | Secondary controls |
|---|---|---|---|
| `NotPaired` | Running on this PC only. Pair with a faster PC on your network to offload heavy models. | Pair upstream Host | — |
| `Connecting` | Connecting to <hostName>… | Cancel | — |
| `Connected` | Offloading to <hostName> (<summary of GPU/RAM>). | Test connection | Fallback policy, Unpair |
| `UpstreamOffline` | <hostName> is offline. Running locally / waiting per fallback setting. | Retry | Fallback policy, Unpair |
| `AuthExpired` | Pairing with <hostName> was revoked or expired. | Re-pair | Unpair |

## 4. Phased Implementation

1. **Step 1 (Core contracts & state model):** Add `UpstreamHostConfig`, `UpstreamFallbackPolicy`, `HopGuard` (loop prevention), and `UpstreamHostStateModel` with full unit tests in `Portal.AiHost.Core.Tests`.
2. **Step 2 (Server forwarding):** Wire `UpstreamForwarder` into `Portal.AiHost.Server` for `/v1/chat/completions`, `/host/music/jobs`, `/host/stems/jobs`, `/host/speech/*`, and `/host/capabilities` merge.
3. **Step 3 (UI):** Add "Upstream Host" card in `PortalAIHost.App` Settings / Devices page bound to `UpstreamHostStateModel`.
