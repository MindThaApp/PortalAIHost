# Portal AI Host — Wave I Specification: Live Video (`host-live-video`)

> **Status:** Specification only (no implementation code in this branch).
> **Target implementation branch:** `fleet/host-live-video` (after coordinator review).
> **Scope:** Real-time webcam background blur/replace, studio relighting, and low-latency denoise/upscale exposed as a Windows 11 user-mode virtual camera (`"Portal AI Camera"`) for Meeting Portal, Microsoft Teams, Zoom, OBS Studio, and browsers — engineered to run natively on AMD Radeon GPUs and Ryzen AI XDNA 2 NPUs as well as NVIDIA and Intel GPUs.

---

## 1. Goals & Non-Goals

### Goals
1. **Driverless Windows 11 Virtual Camera:** Expose a system-wide virtual webcam named `"Portal AI Camera"` using Microsoft Media Foundation's `MFCreateVirtualCamera` (`IMFVirtualCamera`) API (Windows 11 Build 22000+, matching `PortalAIHost.App\Package.appxmanifest`'s existing `MinVersion="10.0.22000.0"`). No kernel-mode AVStream/WDM driver, no EV driver signing, and no reboot required.
2. **AMD-First Real-Time Effects Pipeline:** Run background blur/replace, studio relighting, and 720p -> 1080p denoise/upscale within a strict **<= 33.3 ms (30 fps)** end-to-end frame budget on AMD Radeon 8060S and mid-range DX12 GPUs, using Windows ML / ONNX Runtime (`VitisAIExecutionProvider` for XDNA 2 NPU, `AMDGPUExecutionProvider` / `DmlExecutionProvider` for Radeon GPUs) plus Direct3D 11/12 HLSL compute shaders.
3. **Strict Privacy & On-Demand Capture:** Never open the physical webcam until a client app connects to `"Portal AI Camera"` or the user opens the Live Video preview. Release the physical camera immediately when the last consumer disconnects. Never write frames to disk or transmit them over any network.
4. **Store-Safe Licensing:** Ship only commercially permissive models and shaders (Apache 2.0 / MIT) in the Microsoft Store build; explicitly exclude GPL v3 / non-commercial weights (such as RobustVideoMatting) from bundled catalogues.
5. **Host Resource Harmony:** Respect Portal AI Host's existing "busy while gaming" ease-off switch and coordinate GPU memory with Wave D (`host-multi-model`) so live video never starves games or causes out-of-memory failures.

### Non-Goals (v1)
- Kernel-mode camera drivers or Windows 10 support (Portal AI Host already requires Windows 11 Build 22000+).
- Audio effects, noise suppression, or virtual microphones (handled separately by Voice / Meeting Portal audio pipelines).
- Recording, streaming-to-RTMP, or cloud relay of webcam video (zero frames saved to disk or sent over network).
- Modifying `catalogue/catalogue-gen.json` or `catalogue/catalogue-gen.json.sig` (any new catalogue entries for implementation must go in a `*.proposed.json` file per the signed-catalogue rule).

---

## 2. Windows 11 Virtual Camera Architecture (`MFCreateVirtualCamera`)

### 2.1 High-Level Component Topology

Windows 11 routes all camera consumers through the **Windows Camera Frame Server** service (`svchost.exe`, running under `LocalService` in Session 0). Instead of writing a kernel driver, Portal AI Host provides a lightweight user-mode **Custom Media Source COM DLL** instantiated by Frame Server, fed over zero-copy shared GPU memory by the Host's live-video processing pipeline.

```
[Physical Webcam]
      │ (Media Foundation IMFSourceReader, DXGI/D3D11 device manager)
      ▼
[PortalAIHost.LiveVideoWorker]  (User session, launched on demand by PortalAIHost.Service)
  ├─ Capture (NV12 -> RGBA D3D11 texture)
  ├─ Temporal-Spatial Denoise (HLSL Compute)
  ├─ Person Matting (ONNX Runtime: VitisAI NPU -> AMDGPU -> DirectML)
  ├─ Studio Relighting + Background Composite (HLSL Compute)
  ├─ Real-Time Upscale 720p -> 1080p (FSR 1.0 EASU+RCAS HLSL / optional Neural SR)
  └─ RGBA -> NV12 D3D11 output texture + Shared NT Handle (Keyed Mutex)
      │
      │  Zero-copy DXGI Shared NT Handle + Session IPC (Named Event / Control Pipe)
      ▼
[PortalAIHost.VirtualCameraSource.dll]  (In-process COM IMFMediaSourceEx loaded by Frame Server)
      │  Windows Camera Frame Server (mfsensorgroup.dll / svchost.exe)
      ▼
[Client Apps: Meeting Portal, Teams, Zoom, OBS, Edge/Chrome/Firefox, Windows Camera]
```

### 2.2 Media Foundation Virtual Camera API Contract

Verified against official Microsoft Learn documentation:
- **API:** `MFCreateVirtualCamera` (`mfvirtualcamera.h`, links `mfsensorgroup.lib`, runtime `mfsensorgroup.dll`, minimum OS Windows 11 Build 22000).
  - Reference: https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nf-mfvirtualcamera-mfcreatevirtualcamera
  - Interface: `IMFVirtualCamera` — https://learn.microsoft.com/en-us/windows/win32/api/mfvirtualcamera/nn-mfvirtualcamera-imfvirtualcamera
  - Custom source interface: `IMFMediaSource` / `IMFMediaSourceEx` — https://learn.microsoft.com/en-us/windows/win32/api/mfidl/nn-mfidl-imfmediasource

| Parameter | Chosen Value | Rationale |
| :--- | :--- | :--- |
| `type` | `MFVirtualCameraType_SoftwareCameraSource` | Standard user-mode software camera source backed by a COM `IMFMediaSource`. |
| `lifetime` | `MFVirtualCameraLifetime_Session` (default) | Automatically unregisters `"Portal AI Camera"` if `PortalAIHost.Service` exits or crashes, preventing orphaned broken cameras in Teams/Zoom. |
| `access` | `MFVirtualCameraAccess_CurrentUser` | Works without administrator elevation and isolates the virtual camera to the signed-in Windows user. (`AllUsers` requires elevation and is unnecessary for a per-user Host.) |
| `friendlyName` | `L"Portal AI Camera"` | Clear, branded device name visible in Meeting Portal, Teams, Zoom, OBS, and browser camera pickers. |
| `sourceId` | `{CLSID}` string of `PortalAIHost.VirtualCameraSource.dll` | Matches the COM `InProcessServer` CLSID declared in the MSIX manifest (or registry for unpackaged builds). |
| `categories` | `{ KSCATEGORY_VIDEO_CAMERA }` | Ensures enumeration by WinRT `DeviceInformation`, Media Foundation `MFEnumDeviceSources`, DirectShow/OBS, and Chromium WebRTC. |

#### Critical Threading & Lifecycle Rules
1. **Never call `MFCreateVirtualCamera` on the UI thread:** Microsoft Learn explicitly warns that invoking `MFCreateVirtualCamera` on a packaged app's UI thread can deadlock when the Capability Access Manager prompts for webcam consent. All `MFCreateVirtualCamera`, `Start`, `Stop`, and `Remove` calls execute on a dedicated MTA background thread inside `PortalAIHost.Service` (or a dedicated helper).
2. **Webcam privacy errors (`E_ACCESSDENIED`):** If the user disabled camera access in Windows Settings (`Privacy & security > Camera`), `MFCreateVirtualCamera` or `IMFVirtualCamera::Start` returns `E_ACCESSDENIED`. Surface a localized status banner with a deep-link button to `ms-settings:privacy-webcam`.
3. **Clean teardown:** Call `IMFVirtualCamera::Stop()` followed by `IMFVirtualCamera::Remove()` and `Shutdown()` whenever the user turns off the virtual camera toggle, exits Host cleanly, or uninstalls.

### 2.3 Custom COM Media Source (`PortalAIHost.VirtualCameraSource.dll`)

Implemented in native C++20 (using WRL/WIL, zero .NET runtime loaded into Frame Server to keep `svchost.exe` memory footprint tiny and avoid CLR-in-service hazards):
- Implements `IMFMediaSourceEx`, `IMFMediaStream2`, `IMFGetService`, `IKsControl`, and `IMFMediaEventGenerator`.
- Advertises standard capture media types:
  - `1920x1080 @ 30 fps` (`MFVideoFormat_NV12`, `MFVideoFormat_YUY2`, `MFVideoFormat_RGB32`)
  - `1280x720 @ 30 fps` (`MFVideoFormat_NV12`, `MFVideoFormat_YUY2`, `MFVideoFormat_RGB32`)
  - Optional `1280x720 @ 60 fps` when user enables high-frame-rate mode.
- **Zero-copy frame handoff:** When `PortalAIHost.LiveVideoWorker` produces a processed frame, it writes to a triple-buffered `ID3D11Texture2D` created with `D3D11_RESOURCE_MISC_SHARED_NTHANDLE | D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX` and signals a named event. `VirtualCameraSource.dll` opens the shared handle on its own `IMFDXGIDeviceManager` D3D11 device and wraps it in an `IMFSample` via `MFCreateDXGISurfaceBuffer`. If a downstream app requests CPU memory (e.g., legacy DirectShow consumer), Frame Server or the source stages to a system-memory NV12 buffer on demand.
- **Session 0 / `LocalService` safety:** Because Frame Server loads the DLL under `LocalService` in Session 0:
  - The DLL performs **zero writes** to `HKCU`, `%USERPROFILE%`, or disk.
  - Shared NT handles, named events, and the lightweight control pipe created by `PortalAIHost.LiveVideoWorker` apply a restricted DACL granting access **only** to the current user SID and `NT AUTHORITY\LOCAL SERVICE` (`S-1-5-19`), scoped with a per-user/per-session unique nonce passed via `IMFAttributes` on `IMFVirtualCamera` (`MF_VIRTUALCAMERA_CONFIGURATION_APP_PACKAGE_FAMILY_NAME` / custom attribute).
  - **Client connection notification:** When Frame Server calls `IMFMediaSource::Start` (first client connects) or `Stop`/`Shutdown` (last client disconnects), the DLL signals the control pipe so `PortalAIHost.LiveVideoWorker` opens or releases the physical webcam immediately.

### 2.4 Packaged MSIX vs. Unpackaged Registration

| Aspect | Packaged MSIX (Store & Signed MSIX) | Unpackaged (Personal ZIP / Dev Build) |
| :--- | :--- | :--- |
| **OS Requirement** | Windows 11 Build 22000+ (already set in `Package.appxmanifest`: `MinVersion="10.0.22000.0"`). | Windows 11 Build 22000+. |
| **Capabilities** | Keep existing `<rescap:Capability Name="runFullTrust" />`; add `<DeviceCapability Name="webcam" />`. | No manifest capability needed; still governed by Windows desktop app webcam privacy toggle. |
| **COM Registration** | Declarative in `Package.appxmanifest` via `xmlns:com="http://schemas.microsoft.com/appx/manifest/windows10/com"` and `<com:Extension Category="windows.comServer">` -> `<com:InProcessServer>` pointing to `PortalAIHost.VirtualCameraSource.dll` (`ThreadingModel="Both"`). Ref: https://learn.microsoft.com/en-us/uwp/schemas/appxpackage/uapmanifestschema/element-com-inprocessserver | `HKLM\SOFTWARE\Classes\CLSID\{...}\InprocServer32` (`ThreadingModel="Both"`), registered once via elevated `regsvr32` or a sparse MSIX package. |
| **Frame Server Visibility** | Windows resolves packaged `InProcessServer` CLSIDs for Frame Server when declared in the MSIX manifest. `ASSUMPTION`: Requires end-to-end validation in a Store-signed MSIX on Windows 11 24H2/25H2 to confirm `LocalService` activation permissions without extra ACL steps on the package folder (`WindowsApps` already grants `ALL APPLICATION PACKAGES` and `LocalService` read/execute on packaged binaries, to be verified in spike). | `ASSUMPTION`: `LocalService` in Session 0 reads `HKLM` COM registrations reliably, whereas `HKCU`-only COM registration is typically invisible to `LocalService`. Therefore unpackaged builds should prompt once for UAC elevation to register `HKLM` (or use a sparse MSIX identity) and clearly explain why before prompting. |
| **Uninstall Cleanup** | `MFVirtualCameraLifetime_Session` ensures no stale device remains after app exit/uninstall. | Uninstaller / Settings "Uninstall virtual camera" calls `IMFVirtualCamera::Remove()` and `regsvr32 /u`. |

#### Proposed `Package.appxmanifest` Additions (Implementation Phase)
```xml
<!-- Added namespace on <Package>: -->
<!-- xmlns:com="http://schemas.microsoft.com/appx/manifest/windows10/com" -->
<!-- Add "com" to IgnorableNamespaces -->

<!-- Inside <Application Id="App"> <Extensions>: -->
<com:Extension Category="windows.comServer">
  <com:ComServer>
    <com:InProcessServer ClassId="TBD-GUID-PORTAL-AI-VCAM-SOURCE">
      <com:Path>PortalAIHost.VirtualCameraSource.dll</com:Path>
      <com:ThreadingModel>Both</com:ThreadingModel>
    </com:InProcessServer>
  </com:ComServer>
</com:Extension>

<!-- Inside <Capabilities>: -->
<DeviceCapability Name="webcam" />
```

---

## 3. Real-Time Effects Pipeline (AMD-First Design)

### 3.1 Execution Provider Selection Hierarchy

To ensure strong, low-latency performance on AMD Radeon 8060S, mid-range AMD/NVIDIA/Intel GPUs, and Ryzen AI XDNA 2 NPUs without CUDA lock-in:

1. **Windows ML / ONNX Runtime** (`Microsoft.WindowsAppSDK.ML` / `Microsoft.Windows.AI.MachineLearning` on Windows 11 24H2+):
   - Reference: https://learn.microsoft.com/en-us/windows/ai/new-windows-ml/overview
   - Supported EPs: https://learn.microsoft.com/en-us/windows/ai/new-windows-ml/supported-execution-providers
   - **Tier 1 (NPU offload — Ryzen AI / XDNA 2):** `VitisAIExecutionProvider` for INT8/BF16 person matting. Running matting on the XDNA 2 NPU leaves the Radeon GPU nearly untouched for games or concurrent local chat/image workloads.
   - **Tier 2 (AMD GPU native):** `AMDGPUExecutionProvider` (requires AMD Software: Adrenalin Edition 24.12.1+ on Windows 11 24H2+).
   - **Tier 3 (Universal DX12 GPU fallback):** `DmlExecutionProvider` (DirectML via ONNX Runtime) — works across all DirectX 12 GPUs (AMD Radeon 8060S, RDNA 2/3/3.5, Intel Arc, NVIDIA) and Windows 11 22H2/23H2+.
   - **Tier 4 (CPU emergency fallback):** `CPUExecutionProvider` (XNNPACK/MLAS) — only when no DX12 GPU/NPU is available; caps resolution to 720p @ 15–20 fps and disables neural SR with a clear UI status label.
2. **Direct3D 11 / Direct3D 12 HLSL Compute Shaders:**
   - All pixel-level operations (NV12 <-> RGBA conversion, temporal-spatial denoise, alpha temporal smoothing, background blur/composite, studio relighting, and FSR 1.0 upscaling) run as HLSL compute shaders on the same DXGI adapter as the ONNX Runtime DirectML/AMDGPU device, avoiding CPU readbacks between stages.

### 3.2 Stage 1: Background Blur & Replace (Person Matting)

#### Model Selection & License Audit (Store vs. Personal)

| Model | License | Training Data / Restrictions | Store Build | Personal Build | Role |
| :--- | :--- | :--- | :---: | :---: | :--- |
| **MediaPipe Selfie Segmentation** (Landscape 256x144 / General 256x256, ONNX) | **Apache License 2.0** | Commercial use permitted under Apache 2.0. | **Yes (Default)** | **Yes (Default)** | Primary low-latency matte; runs easily on XDNA 2 NPU, DirectML, or even CPU fallback. |
| **MODNet** (Webcam 512x288 / 384x256 FP16 ONNX) | **Apache License 2.0** | Commercial use permitted under Apache 2.0 (include copyright & license notice). | **Yes (High Quality)** | **Yes (High Quality)** | Higher hair/glasses/shoulder edge fidelity on Radeon 8060S and mid-range GPUs. |
| **RobustVideoMatting (RVM)** | **GNU GPL v3.0** | Copyleft; official weights trained on non-commercial *VideoMatte240K* dataset. | **No (EXCLUDED)** | **No (EXCLUDED from bundled catalogue)** | Explicitly excluded to protect closed-source/Store compliance and non-commercial weight terms. |

#### Edge Refinement & Compositing (HLSL)
- **Temporal alpha stabilization:** Motion-aware exponential moving average (EMA) on the matte mask (`alpha_t = lerp(alpha_prev, alpha_curr, k(motion))`) eliminates background edge shimmer without needing a recurrent GPL model.
- **Guided edge filter:** Lightweight fast guided filter (3x3 / 5x5 HLSL pass) aligns the low-res matte (256x144 or 512x288) to full-resolution luminance edges so hair and glasses stay crisp.
- **Background modes:**
  - **Off:** Bypasses matting entirely (0 ms).
  - **Blur:** Separable dual-pass Kawase/Gaussian bokeh blur with user-controlled strength (0–100%) and foreground feathering.
  - **Replace:** Composites foreground over a solid color, built-in studio preset, or user-picked image (aspect-fill crop, optional subtle background blur for depth realism).

### 3.3 Stage 2: Studio Relighting

- **v1 Default (Store + Personal, zero extra model weights):** Real-time HLSL compute shader using the person matte + lightweight face/skin luminance estimator:
  - **Key Light / Brightness:** Lifts underexposed foreground faces with highlight roll-off (Reinhard/ACES-like soft knee) so white shirts or windows do not clip.
  - **Warmth / Color Balance:** Smooth Kelvin tint adjustment on foreground only (leaves virtual background untouched).
  - **Rim / Edge Separation:** Uses the alpha matte gradient to add subtle studio rim illumination around shoulders/hair, separating the speaker from dark rooms.
  - **Optional Subtle Vignette:** Gently darkens background corners to draw focus to the speaker.
- **Phase 2 Optional Neural Relight (`ASSUMPTION`):** A lightweight ONNX portrait relighting model may be added later to the Personal build first and Store build only after full license verification (Apache 2.0 / MIT) and benchmarking within the <= 33.3 ms budget.

### 3.4 Stage 3: Real-Time Denoise & Upscale (720p -> 1080p)

Many built-in laptop webcams and low-light USB cameras capture noisy 720p @ 30 fps feeds.

1. **Pre-Matte Temporal-Spatial Denoise (HLSL Compute):**
   - Edge-preserving bilateral + motion-gated temporal denoise operating on luma/chroma before matting and upscaling.
   - Reduces low-light sensor grain, which also improves matting stability and downstream video compression in Teams/Zoom/Meeting Portal.
2. **Default Upscaler — AMD FidelityFX Super Resolution 1.0 (FSR 1.0):**
   - **License:** **MIT License** (`GPUOpen-Effects/FidelityFX-FSR`), safe for both Store and Personal builds.
   - **Pipeline:** Two HLSL compute passes — **EASU** (Edge-Adaptive Spatial Upsampling) followed by **RCAS** (Robust Contrast-Adaptive Sharpening) with conservative sharpening tuned for faces (avoids over-sharpening skin pores).
   - Runs natively in D3D11/D3D12 on AMD Radeon 8060S, mid-range AMD/NVIDIA/Intel GPUs with sub-2 ms latency.
3. **Optional Neural Super-Resolution (Personal / High-Tier GPU):**
   - `ASSUMPTION`: Optional lightweight FP16 ONNX 2x SR model (e.g., SPAN-tiny or compact Real-ESRGAN variant, subject to per-model MIT/BSD license audit in `*.proposed.json`) running via `AMDGPUExecutionProvider` / `DmlExecutionProvider` when the user selects "High Quality (Neural)" and GPU headroom allows.

### 3.5 Frame-Time Budget (`<= 33.3 ms` @ 30 fps)

All estimates below are marked `ASSUMPTION` until measured on hardware during implementation:

| Pipeline Stage | Target Execution | Est. Time — Radeon 8060S (`ASSUMPTION`) | Est. Time — Mid-Range DX12 GPU (`ASSUMPTION`) |
| :--- | :--- | :---: | :---: |
| Webcam capture + NV12 -> RGBA | D3D11 Video / HLSL | 1.0 ms | 1.5 ms |
| Temporal-Spatial Denoise | HLSL Compute | 1.2 ms | 2.0 ms |
| Person Matting (Selfie Seg / MODNet) | XDNA 2 NPU (VitisAI) or AMDGPU/DirectML | 3.5 ms (Selfie) / 8.5 ms (MODNet) | 5.0 ms (Selfie) / 14.0 ms (MODNet) |
| Alpha Temporal Smooth + Guided Filter | HLSL Compute | 0.8 ms | 1.2 ms |
| Studio Relighting + BG Blur/Composite | HLSL Compute | 1.5 ms | 2.5 ms |
| Upscale 720p -> 1080p (FSR 1.0 EASU+RCAS) | HLSL Compute | 1.2 ms | 2.0 ms |
| RGBA -> NV12 + Shared Texture Handoff | HLSL + DXGI KeyedMutex | 1.0 ms | 1.5 ms |
| **Total (Selfie Seg + Relight + FSR 1.0)** | **End-to-end** | **~10.2 ms** (30 fps budget: 33.3 ms) | **~14.7 ms** (30 fps budget: 33.3 ms) |
| **Total (MODNet + Relight + FSR 1.0)** | **End-to-end** | **~15.2 ms** (30 fps budget: 33.3 ms) | **~24.2 ms** (30 fps budget: 33.3 ms) |

#### Automatic Quality Shedding (Overload Protection)
If rolling P95 frame processing time exceeds **28 ms** for more than **2 consecutive seconds**:
1. Step down Neural SR (if active) -> FSR 1.0.
2. If still > 28 ms, step down MODNet -> MediaPipe Selfie Segmentation.
3. If still > 28 ms, drop output to native 720p (bypass upscale) and show a non-intrusive status badge ("Reduced quality to keep video smooth").
4. Hysteresis: Wait at least 15 seconds of P95 < 18 ms before stepping back up, preventing oscillation.

---

## 4. Privacy, Safety & Resource Coordination

### 4.1 Hard Privacy Invariants
1. **Never open the webcam unprompted:** Registering `"Portal AI Camera"` with `MFCreateVirtualCamera` does **not** open the physical webcam. Physical capture starts strictly when:
   - An external client connects to `"Portal AI Camera"` via Frame Server, **or**
   - The user opens the Live Video preview inside `PortalAIHost.App`.
2. **Immediate hardware release:** As soon as the last external client disconnects (including abrupt client crash, detected via Frame Server `Shutdown`/`Stop` or missed heartbeat) AND the Host preview is closed, `PortalAIHost.LiveVideoWorker` releases `IMFSourceReader` and the physical `IMFMediaSource` within **<= 500 ms**, turning off the physical webcam LED.
3. **Visible camera-active indicator:** Whenever the physical webcam is open, `PortalAIHost.App` displays a high-visibility indicator (icon + text, e.g., `"Camera active · 1 app connected"` or `"Camera active · Preview only"`) in the Live Video header and the Host status bar/tray tooltip, alongside Windows 11's native taskbar camera indicator.
4. **Zero frames saved to disk or sent over network:**
   - Raw and processed video frames exist solely in transient D3D11 textures and bounded in-memory ring buffers.
   - Crash dump handlers (`Portal.AiHost.CrashReports`) never capture GPU frame buffers or video memory.
   - Live Video never binds to the Host LAN port (`48123–48133`) or E2E relay; it is 100% local to the Windows session.
5. **Non-destructive background image handling:** When the user selects a custom virtual background image, Host copies it into `%LOCALAPPDATA%\PortalAIHost\live-video\backgrounds\<guid>.<ext>` (validating format and capping decoded resolution to 4K to prevent memory bombs). The user's original file is **never** modified, moved, locked, or deleted. Deleting a custom background deletes only Host's own copy inside its `backgrounds\` directory.
6. **Instant Privacy Kill-Switch:** Toggling `"Portal AI Camera"` off while a call is active immediately closes the physical webcam and outputs a clean dark `"Camera off"` slate (or stops the stream) so the user is never caught on camera unexpectedly.

### 4.2 Gaming Ease-Off & Multi-Model GPU Budget Coordination
- **Gaming ease-off ("Busy while gaming"):** Reuses Portal AI Host's existing gaming ease-off switch (`inbox.md` line 206).
  - If only the Host preview is open when a fullscreen game starts: automatically pause preview and release the webcam.
  - If a video call client is actively connected when gaming ease-off triggers: **never** break the user's call; instead, shift matting to the XDNA 2 NPU (if available) or gracefully degrade to lightweight shader/passthrough (~1–2% GPU) and show a subtle status label.
- **Wave D (`host-multi-model`) GPU budget coordination:**
  - Live Video registers an active workload reservation with Host's GPU memory coordinator (estimated **~150–400 MB VRAM** `ASSUMPTION` for FP16 matting + DX11/DX12 triple-buffered 1080p textures + FSR 1.0 scratch buffers).
  - When multi-model LRU eviction runs (default 70% GPU-visible memory cap), Live Video's active reservation is treated as pinned-while-streaming so background chat/image models yield before the user's live video call can OOM.
  - When Live Video stops streaming, the reservation is released immediately (within <= 1 s) and ONNX Runtime sessions are unloaded after a short idle timeout (default 30 s) so VRAM returns to 0 MB.

---

## 5. UI, Localization & Accessibility

### 5.1 Live Video Page (`PortalAIHost.App`)

Follows Portal AI Host's strict **labels and tooltips only** rule (no walls of instructional text):

- **Header bar:**
  - Title: `"Live Video"`
  - Master toggle: `"Portal AI Camera"` (On / Off)
  - Status pill (icon + text): `"Idle"` / `"Camera active · Preview"` / `"Camera active · Connected"` / `"Privacy blocked"` (with `"Open Windows Settings"` button when `E_ACCESSDENIED`)
- **Left / Main pane — Live Preview:**
  - Zero-copy `SwapChainPanel` preview (16:9 letterboxed) with `"Pause preview"` / `"Resume preview"` toggle and `"Before / After"` split-compare toggle.
  - Compact telemetry strip (tooltip explains each metric): Input camera dropdown, Output format (`1080p · 30 fps`), Active provider (`NPU` / `AMD GPU` / `DirectML` / `CPU`), Frame time (`14 ms`).
- **Right pane — Effect Controls (labels & tooltips only):**
  1. **Background:** Segmented selector (`Off` / `Blur` / `Replace`), `Blur strength` slider (0–100%), `Quality` selector (`Fast` / `High`), and `Backgrounds` thumbnail strip with `"Add image"` button (copies only) and per-custom-image `"Remove"` button (removes Host copy only).
  2. **Studio Relighting:** Toggle (`On` / `Off`), sliders for `Brightness`, `Warmth`, and `Rim light`.
  3. **Upscale & Denoise:** Toggle (`On` / `Off`), `Denoise` slider (0–100%), `Upscale` mode (`Off` / `Fast (FSR)` / `Neural` when available).
  4. **Performance:** Toggle `"Respect gaming ease-off"`, toggle `"Auto-adjust quality under load"`.

### 5.2 Localization (20 Locales, `.resw` Middle-Block Rule)

All UI labels, tooltips, status pills, error messages, and `AutomationProperties` strings must be localized across all **20 locales** present in `src\PortalAIHost.App\Strings\`:
`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.

- Follow the `.resw` middle-block rule: insert new `LiveVideo_*` keys cleanly into the middle resource block of each `Resources.resw`, preserving XML validity and UTF-8 without BOM.
- RTL mirroring (`ar-SA`): preview controls, sliders, and split-compare handle mirror naturally via WinUI `FlowDirection`; the video preview itself mirrors horizontally only when the user enables `"Mirror preview"` (never flips the output sent to remote callers unless explicitly requested).

### 5.3 Accessibility
- **Keyboard navigation:** Every toggle, dropdown, slider, background tile, and action button is reachable via `Tab` / `Shift+Tab`, operable via `Space` / `Enter` / Arrow keys, with visible focus rings.
- **Screen readers (Narrator / NVDA):** Every control defines localized `AutomationProperties.Name` and `AutomationProperties.HelpText` (matching its tooltip). Sliders announce percentage values.
- **Live regions:** Camera-active transitions (`Idle` <-> `Active`), `E_ACCESSDENIED` privacy blocks, and automatic quality-shedding notices fire `AutomationLiveSetting.Polite` announcements.
- **High Contrast & Non-Color-Only Status:** Camera-active pill uses both a distinct icon glyph and text label (never relies solely on a colored dot) and respects Windows High Contrast theme brushes.

---

## 6. Feedback & Learning

Per the fleet-wide standing rule (`inbox.md` lines 302–317):

1. **Global Feedback Entry:** Accessible from the title bar / Settings menu and Help page (`"Send feedback"` — types: `Idea` / `Problem` / `Praise`). Optional screenshot uses `PrintWindow` on `PortalAIHost.App`'s own HWND only, and **automatically masks/blanks the live webcam preview rectangle** by default so the user's face is never captured accidentally unless they explicitly tick `"Include current preview frame"`.
2. **Per-Effect Quick Rating:** Compact thumbs-up / thumbs-down button in the Live Video preview footer (with optional reason tags: `Edge halo`, `Flicker`, `Lighting`, `Slow / stutter`, `Camera not detected`).
3. **Local-First Self-Improvement:**
   - Feedback and manual adjustments are stored locally in `%LOCALAPPDATA%\PortalAIHost\feedback\live-video.json`, viewable and clearable in `Settings > Feedback & learning`.
   - Local preferences learn per-webcam / per-lighting defaults on this PC (e.g., if the user repeatedly lowers blur or switches to Selfie Segmentation on a specific USB camera, Host remembers that camera's preferred preset locally).
4. **Opt-In Developer Loop:**
   - Aggregated, non-identifying diagnostics (selected execution provider, P95 frame time bucket, effect toggles enabled, reason tag) are sent via the existing Sentry user-feedback channel only when the user opts in and after showing the exact payload preview before sending.
   - **Hard rule:** Never send video frames, snapshots, or face data unless the user explicitly ticks `"Include this example"` on that single feedback submission.

---

## 7. Verification & Test Plan

The implementation PR (`fleet/host-live-video`) must satisfy the following automated and manual verification gates before merge:

### 7.1 Automated Unit & Integration Tests
1. **AMD DirectML / Windows ML Frame-Time Budget Benchmark:**
   - Feed deterministic synthetic 720p NV12 frames through `Denoise -> Matting (Selfie Seg & MODNet) -> Relight -> FSR 1.0 (1080p)` on AMD Radeon 8060S (and mid-range GPU / CPU fallback).
   - Assert P95 frame time **<= 33.3 ms** (30 fps) on Radeon 8060S and mid-range DX12 GPUs.
   - Inject synthetic GPU stall (> 28 ms for > 2 s) and assert automatic quality shedding steps down cleanly without dropping the stream, then recovers after hysteresis window.
2. **Virtual Camera Enumeration & Frame Delivery:**
   - Register `"Portal AI Camera"` via `MFCreateVirtualCamera` on an MTA thread.
   - Enumerate video capture devices via `MFEnumDeviceSources` (`MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID`) and assert `"Portal AI Camera"` is present.
   - Open the virtual camera as a client via `IMFSourceReader`, read >= 30 consecutive `1920x1080` NV12 frames, and verify valid timestamps, non-zero pixel variance, and clean `Stop()` / `Remove()`.
3. **Privacy & Clean Camera Release Tests:**
   - Assert physical webcam open count is **0** after `MFCreateVirtualCamera` + `IMFVirtualCamera::Start()` while no client is connected and preview is closed.
   - Connect a mock client -> assert physical webcam opens (`count == 1`) and `IsCameraActive == true`.
   - Disconnect mock client (and separately simulate abrupt client process termination) -> assert physical webcam closes within **<= 500 ms** and `IsCameraActive == false`.
   - Assert zero files are created or modified in `%TEMP%` or `%LOCALAPPDATA%\PortalAIHost` during 60 seconds of active streaming.
   - Assert custom background import copies the file into Host's `backgrounds\` folder and leaves the original file's SHA-256 hash and modification timestamp unchanged.
4. **Gaming Ease-Off & Multi-Model Budget Tests:**
   - Simulate gaming ease-off activation during (a) preview-only mode (asserts preview pauses and camera releases) and (b) active external call (asserts stream stays alive and shifts to NPU/lightweight mode).
   - Verify GPU budget reservation is registered on stream start and released on stream stop.
5. **License & Catalogue Compliance Tests:**
   - Assert Store model list contains only Apache-2.0 / MIT entries (MediaPipe Selfie Segmentation, MODNet, FSR 1.0) and explicitly rejects GPL / non-commercial entries (e.g., RVM).
   - Assert `catalogue/catalogue-gen.json` and `catalogue/catalogue-gen.json.sig` are untouched.
6. **Localization & Accessibility Checks:**
   - Validate all 20 `Resources.resw` files: well-formed XML, UTF-8 without BOM, identical `LiveVideo_*` key set across all 20 locales.
   - Verify every interactive XAML control on the Live Video page has a localized `AutomationProperties.Name`.

### 7.2 Manual Interop Matrix (Pre-Release QA)
Verify `"Portal AI Camera"` selection, 1080p/720p video quality, effect switching, and clean camera-LED release on disconnect across:
- **Meeting Portal** (primary first-party consumer)
- **Microsoft Teams** (New Teams desktop client)
- **Zoom** (desktop client)
- **OBS Studio** (Video Capture Device source)
- **Windows Camera** app
- **Microsoft Edge & Google Chrome** (`navigator.mediaDevices.getUserMedia`)

---

## 8. Open Assumptions Requiring Early Spike Validation

Before full implementation on `fleet/host-live-video`, a short spike should confirm:
1. **`ASSUMPTION` (MSIX Store Activation):** Verify that Windows Camera Frame Server (`LocalService`, Session 0) instantiates `PortalAIHost.VirtualCameraSource.dll` via declarative `<com:InProcessServer>` inside a signed MSIX package on Windows 11 24H2/25H2 without requiring extra registry keys or elevation.
2. **`ASSUMPTION` (Unpackaged COM Scope):** Confirm whether `HKCU`-registered COM media sources are visible to Frame Server or whether unpackaged Personal builds strictly require one-time `HKLM` registration (or sparse MSIX identity).
3. **`ASSUMPTION` (Radeon 8060S & XDNA 2 NPU Timings):** Measure actual per-stage latencies for `VitisAIExecutionProvider` (XDNA 2 NPU) vs. `AMDGPUExecutionProvider` vs. `DmlExecutionProvider` for MediaPipe Selfie Segmentation and MODNet alongside HLSL FSR 1.0 to tune default quality tiers.
4. **`ASSUMPTION` (VRAM Reservation):** Measure exact peak GPU-visible memory usage of ONNX Runtime + D3D11 triple-buffered 1080p textures to set an accurate Wave D (`host-multi-model`) budget reservation.
