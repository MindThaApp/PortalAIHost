# Strix Halo Media Server — Linux AI Max Specification (Ledger 311)

This document specifies the Linux services, ROCm `gfx1151` configuration, 128 GB unified-memory budgets, NAS mounts, firewall rules, health API, and owner-approved install order for the AI Max media server. **This is a specification only; do not install, download, or start anything on the AI Max without owner approval.**

## 1. Platform baseline (AMD Strix Halo `gfx1151`, 128 GB UMA)

- **Kernel & firmware:** Linux **6.17/6.18+** with matching `linux-firmware` to avoid early `gfx1151` GPU reset and TTM regressions.
- **BIOS UMA vs GTT:** Keep static BIOS UMA small (**512 MB–8 GB**) so CPU/OS memory is not starved; expose the bulk of the 128 GB pool dynamically via GTT.
- **GRUB kernel parameters** (`/etc/default/grub`):
  - `amdgpu.gttsize=114688 ttm.pages_limit=32768000 iommu=pt` (~112 GB usable GTT, ~16 GB reserved for OS/CPU/page cache; `iommu=pt` prevents `HIP illegal memory access` under concurrent compute).
  - Verify after reboot: `dmesg | grep -i "GTT memory"`.
- **ROCm & PyTorch:** Prefer **ROCm 7.x+** and native `gfx1151` PyTorch wheels (`https://rocm.nightlies.amd.com/v2/gfx1151/`). Use `HSA_OVERRIDE_GFX_VERSION=11.0.0` only as a temporary fallback for older ROCm 6.x wheels.
- **Container GPU passthrough (Podman / Docker):** Host user in `video,render` groups; pass `--device=/dev/kfd --device=/dev/dri --group-add video --group-add render --ipc=host --cap-add=SYS_PTRACE --security-opt seccomp=unconfined`.

---

## 2. Services, ports, deployment & memory budgets

| Service | Port | Deployment | ROCm `gfx1151` notes | Model storage path | Memory budget (128 GB UMA) | Concurrency tier |
|---|---|---|---|---|---|---|
| **ComfyUI** (`--listen 0.0.0.0`) | `8188` | Podman/Docker container | Native `gfx1151` PyTorch wheel; hosts Wan 2.2 / Wan S2V / InfiniteTalk workflows | `/srv/models/comfyui` | 8–16 GB (image) / 24–65+ GB (Wan 2.2 14B) | Heavy (video) / Light (image) |
| **SwarmUI** *(optional)* | `7801` | systemd or container | Wraps ComfyUI backend on same ROCm stack | `/srv/models/comfyui` | ~1 GB + ComfyUI | Light (UI only) |
| **LM Studio / `llama-server`** | `1234` (LM Studio) / `8080` (`llama-server`) | systemd (`llama-server` with HIP `-ngl 99`) or LM Studio CLI | HIP backend runs natively on `gfx1151` (Vulkan fallback available) | `/srv/models/llm` | 10–24 GB (14B–32B Q4/Q8) / 45–80 GB (70B+ Q4) | Light (14B–32B) / Heavy (70B+) |
| **Speaches** (`faster-whisper`) | `8000` | Podman/Docker container | `CTranslate2` has no native ROCm backend; run on **CPU** (fast on 16 Zen 5 cores) or swap to `whisper.cpp` HIP | `/srv/models/whisper` | 2–5 GB | Light (always-on) |
| **WhisperX** (FastAPI wrapper) | `8002` | Podman/Docker container | Whisper stage on CPU (`CTranslate2`); wav2vec2 alignment + pyannote diarization on PyTorch ROCm | `/srv/models/whisper` | 3–6 GB | Light (on-demand) |
| **TTS server** (Chatterbox / CosyVoice2) | `8004` (Chatterbox) / `50000` (CosyVoice2) | Podman/Docker container | Pure PyTorch ROCm `gfx1151` | `/srv/models/tts` | 3–8 GB | Light (always-on or idle-unload) |
| **Seed-VC / RVC** *(Personal)* | `8005` | Podman/Docker container | PyTorch ROCm `gfx1151` | `/srv/models/voice` | 2–8 GB | Light (on-demand) |
| **Demucs** *(Personal)* | CLI / `8006` worker | Podman/Docker container | PyTorch ROCm (`-d cpu` fallback when GPU is busy) | `/srv/models/demucs` | 2–4 GB | Light (on-demand) |
| **Lip-sync workers** (MuseTalk / LatentSync) | `8007` or ComfyUI node | Podman/Docker container | PyTorch ROCm `gfx1151` | `/srv/models/lipsync` | 7.5–8 GB (MuseTalk) / 16–20+ GB (LatentSync) | Medium / Heavy |

### Concurrency rules (~112 GB usable GTT, ~16 GB OS headroom)
- **Safe concurrently (Light tier, ~15–35 GB total):** Speaches (CPU) + Chatterbox/CosyVoice2 + on-demand WhisperX/Demucs + medium LLM (14B–32B Q4/Q8).
- **Mutually exclusive (Heavy tier):** Never run **Wan 2.2 14B / InfiniteTalk (40–65+ GB)** or **LatentSync (20+ GB)** at the same time as a **70B+ LLM (45–80 GB)**. Unload the large LLM before starting overnight video queues.
- **Storage layout:** Hot active weights on local NVMe (`/srv/models/...`, bind-mounted `:ro` into containers, shared `/srv/cache/hf` and `/srv/cache/torch`); cold archives and rendered media on NAS (`/mnt/nas/...`).

---

## 3. NAS mounts, firewall & config backup

- **NAS mounts (direct link):** Prefer **NFSv4** over the direct point-to-point NAS link (lower CPU overhead than SMB); use SMB/CIFS with `credentials=/etc/samba/nas-creds` (`chmod 600`) only if the share is SMB-only. Mount via systemd automount in `/etc/fstab` (`noauto,x-systemd.automount,_netdev,x-systemd.device-timeout=10`) so the AI Max never hangs on boot if the NAS is offline.
- **Firewall (UFW / nftables):**
  - Default deny incoming (`ufw default deny incoming`).
  - Allow SSH (`22`) and media-server ports (`8188`, `7801`, `1234`, `8080`, `8000`, `8002`, `8004`, `50000`, `8005`–`8007`, and the health API port `8090`) **only** from the trusted home LAN subnet (e.g., `192.168.4.0/24`) and the direct NAS link subnet. Never expose to the WAN or use port forwarding.
- **Config backup:** Store all declarative configs (Podman Quadlets `/etc/containers/systemd/`, systemd units, `/etc/fstab` mount snippets, UFW rules script, ComfyUI `extra_model_paths.yaml`) in `/srv/infra/` (Git-tracked) and run a nightly `rsync`/`restic` backup of `/srv/infra/` (excluding `/srv/models/` weights) to the NAS.

---

## 4. Health & control API (called by Windows `PortalAIHost`)

A small, LAN-only HTTP service (port `8090`, authenticated with a shared bearer token stored in `HomeLabSecrets` / DPAPI on Windows) exposing four read/control endpoints:
- `GET /aimax/status` — per-service systemd/container state (`running`, `stopped`, `starting`, `failed`), uptime, GPU/GTT memory usage, and active concurrency tier (`light` vs `heavy`).
- `POST /aimax/services/{name}/restart` — restarts an allow-listed systemd unit or Podman container (rejects unknown service names; returns honest error if restart fails).
- `GET /aimax/models` — lists available models under `/srv/models/{llm,comfyui,whisper,tts,voice,lipsync,demucs}` with file sizes and track tags.
- `GET /aimax/disk` — reports free/total space on local NVMe (`/srv`) and NAS mount (`/mnt/nas`), plus mount health.

Unit files and setup scripts for the owner to review and approve will be placed in `PortalAIHost/deploy/aimax/` (never executed remotely without approval).

---

## 5. Owner-approved install order

1. **Verify kernel & GTT:** Confirm Linux 6.17/6.18+, set GRUB `amdgpu.gttsize=114688 ttm.pages_limit=32768000 iommu=pt`, reboot, and check `dmesg | grep -i "GTT memory"`.
2. **Mount NAS & create `/srv` layout:** Configure `/etc/fstab` systemd automount for `/mnt/nas` and create `/srv/models/*`, `/srv/cache/*`, and `/srv/infra/`.
3. **Lock down firewall:** Enable UFW default-deny incoming and allow only the home LAN and NAS direct-link subnets.
4. **Install Podman + ROCm `gfx1151` base:** Add service user to `video,render` and verify `/dev/kfd` + `/dev/dri` inside a test ROCm container.
5. **Phase 1 services (fast audio/text):** Bring up Speaches (`8000`), WhisperX (`8002`), and Chatterbox/CosyVoice2 (`8004`/`50000`) alongside existing LM Studio / `llama-server`.
6. **Health API (`8090`):** Deploy the read/restart/models/disk helper unit and pair it with Windows `PortalAIHost`.
7. **Phase 2 & 3 services (lip-sync & video):** Bring up ComfyUI (`8188`) with Wan 2.2 / Wan S2V / MuseTalk workflows and (optionally) SwarmUI (`7801`), enforcing the heavy-tier mutual-exclusion rule.
8. **Enable nightly config backup:** Schedule `rsync`/`restic` of `/srv/infra/` to `/mnt/nas`.
