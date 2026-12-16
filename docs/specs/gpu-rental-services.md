# Spec: GPU Rental Services (API & MCP) for Portal AI Host

## 1. Goal
Allow Portal AI Host to connect to user-configured on-demand GPU rental services (such as RunPod, Vast.ai, Lambda Labs, and Modal) as an optional, explicitly opted-in external compute tier when local GPU/VRAM is insufficient for a requested workload (large LLMs, high-res video/image generation, or LoRA training).

## 2. Non-goals & Guardrails
- **Off by default, opt-in only**: no network calls to any rental provider until the user explicitly adds an API key and enables a provider.
- **No billing or resale**: the user brings their own account and API key. Portal AI Host never stores payment methods or marks up compute.
- **Zero-secret logging**: provider API keys are stored in Windows Credential Manager (or DPAPI-protected local store) and are never logged, sent in crash reports, or exposed to client apps.
- **Strict spend & idle protection**: every rented instance requires a user-configured hourly cap, session cap, and idle auto-terminate timer (default 15 minutes) before provisioning is allowed.

## 3. Architecture
Reuse `Portal.AiHost.Core` external backend profiles (`BuiltInProfiles`, `ExternalBackendRegistry`) and `PortalAIHost.Mcp` rather than building a parallel routing stack:

1. **Provider Adapter (`IGpuRentalProvider`)**
   - `ListOffersAsync(GpuOfferFilter filter, CancellationToken ct)` — GPU model, VRAM, region, hourly rate, availability.
   - `StartInstanceAsync(GpuRentalRequest request, CancellationToken ct)` — provisions a container running an OpenAI-compatible inference server (vLLM, TabbyAPI, llama.cpp server, or ComfyUI) with a per-session bearer token.
   - `GetInstanceStatusAsync(string instanceId, CancellationToken ct)` — state (`Starting`, `Ready`, `Stopping`, `Stopped`, `Error`), endpoint URL, elapsed cost estimate.
   - `StopInstanceAsync(string instanceId, CancellationToken ct)` — terminates the instance and verifies billing has stopped.
2. **Lifecycle & Safety Supervisor (`GpuRentalSupervisor`)**
   - Tracks active rented instances, last-request timestamp, and estimated spend.
   - Auto-terminates any instance that exceeds the idle timeout or session spend cap.
   - Registers the ready instance's HTTPS endpoint as a temporary external backend profile so all Portal client apps (AI Portal, Media Studio, Voice Portal, etc.) can route to it through existing `ModelNegotiationService` and `RouteCapabilities` without app-specific code.
   - On Host shutdown, warns the user and offers immediate termination (default: terminate on exit unless the user explicitly marks the instance persistent).
3. **MCP Tool Surface (`PortalAIHost.Mcp`)**
   - Expose read-only discovery tools by default (`gpu_rental_list_offers`, `gpu_rental_status`).
   - Provisioning and termination tools (`gpu_rental_start`, `gpu_rental_stop`) require explicit user confirmation (never silent spend) and enforce the same spend/idle caps as the UI.

## 4. UI State Model (Portal AI Host Settings > External Compute)
One explicit, unit-tested state model (`GpuRentalStateModel`):
- `NotConfigured`: no provider API key saved. Primary action: **Add provider key**.
- `Ready`: provider key verified, no active instance. Primary action: **Browse GPUs** (shows live hourly rates and caps).
- `Provisioning`: instance starting; shows elapsed time and **Cancel & terminate**.
- `Running`: shows GPU model, hourly rate, session spend estimate, idle countdown, and **Stop instance**.
- `CapReached` / `Error`: honest status line naming the real cause (cap reached, auth failed, provider unavailable) with one recovery action.

## 5. Rollout Phases
1. **Phase 1**: `IGpuRentalProvider` contract, `GpuRentalSupervisor` (idle/spend guard + unit tests), and `GpuRentalStateModel`.
2. **Phase 2**: First provider adapter (RunPod Serverless / Pod API) wired into `ExternalBackendRegistry` + Settings UI.
3. **Phase 3**: Additional adapters (Vast.ai, Lambda Labs, Modal) and MCP tool exposure with confirmation gate.
