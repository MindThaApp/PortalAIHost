# Strix Halo Media Server — Linux Setup Files

Owner-reviewable configuration templates and helper scripts for the AMD Strix Halo (`gfx1151`, 128 GB UMA) Linux media server, matching `docs/media-server-linux.md`.

> **Review before running:** Nothing in this directory is installed or executed automatically. Review each file, adjust local values (LAN/NAS subnets, NAS IP/export path, container image tags), and apply steps in order.

## Files in this directory

| File | Purpose |
|---|---|
| `grub-gtt-check.sh` | Read-only check for Linux kernel 6.17+, GRUB GTT/TTM/IOMMU flags, and live GTT memory size |
| `fstab-nas-mount.example` | `/etc/fstab` systemd automount snippet (NFSv4 primary, SMB/CIFS fallback) |
| `ufw-firewall.sh` | Default-deny incoming UFW rules allowing only trusted LAN and NAS subnets |
| `quadlets/comfyui.container` | Podman Quadlet for ComfyUI (`8188`, ROCm `gfx1151`) |
| `quadlets/speaches.container` | Podman Quadlet for Speaches / `faster-whisper` (`8000`) |
| `quadlets/whisperx.container` | Podman Quadlet for WhisperX alignment & diarization (`8002`, ROCm `gfx1151`) |
| `quadlets/chatterbox-tts.container` | Podman Quadlet for Chatterbox TTS (`8004`, ROCm `gfx1151`) |
| `backup-configs.sh` | Nightly `rsync` backup of `/srv/infra/` to `/mnt/nas`, excluding model weights |

## Owner-approved install order

1. **Verify kernel and GTT memory**
   - Confirm Linux 6.17/6.18+ with matching `linux-firmware` and a small static BIOS UMA allocation (512 MB–8 GB).
   - Run `./grub-gtt-check.sh` to verify kernel version, GRUB parameters (`amdgpu.gttsize=114688 ttm.pages_limit=32768000 iommu=pt`), and live GTT size (~112 GB).
   - If GRUB parameters are missing, update `/etc/default/grub`, regenerate GRUB config, reboot, and re-run `./grub-gtt-check.sh`.

2. **Mount NAS and create `/srv` directory layout**
   - Create local directories:
     ```bash
     sudo mkdir -p /mnt/nas \
       /srv/models/{comfyui,llm,whisper,tts,voice,demucs,lipsync} \
       /srv/cache/{hf,torch} \
       /srv/infra/quadlets \
       /srv/outputs/comfyui
     ```
   - Adapt `fstab-nas-mount.example` with your NAS IP and export/share name, append it to `/etc/fstab`, then reload systemd:
     ```bash
     sudo systemctl daemon-reload
     sudo systemctl restart mnt-nas.automount
     ls /mnt/nas
     ```

3. **Lock down firewall (UFW)**
   - Review `LAN_SUBNET` and `NAS_SUBNET` in `ufw-firewall.sh`.
   - Preview rules with `sudo ./ufw-firewall.sh --dry-run`, then apply with `sudo ./ufw-firewall.sh`.

4. **Install Podman and verify ROCm `gfx1151` passthrough**
   - Install Podman and add the service user to `video` and `render`:
     ```bash
     sudo usermod -aG video,render "$USER"
     ```
   - Log out and back in, then verify `/dev/kfd` and `/dev/dri` are accessible from a test ROCm container.

5. **Phase 1 services (fast audio and text)**
   - Copy `quadlets/speaches.container`, `quadlets/whisperx.container`, and `quadlets/chatterbox-tts.container` into `/etc/containers/systemd/` (or `~/.config/containers/systemd/` for rootless).
   - Pin your preferred image tags, then reload and start:
     ```bash
     sudo systemctl daemon-reload
     sudo systemctl enable --now speaches.service whisperx.service chatterbox-tts.service
     ```

6. **Health and control API (`8090`)**
   - Deploy the LAN-only health API service on port `8090` with a shared bearer token and pair it with Windows `PortalAIHost`.

7. **Phase 2 and 3 services (lip-sync and video)**
   - Copy `quadlets/comfyui.container` into `/etc/containers/systemd/`, reload systemd, and start `comfyui.service`.
   - Enforce the heavy-tier mutual-exclusion rule: unload 70B+ LLMs before running Wan 2.2 14B, InfiniteTalk, or LatentSync queues.

8. **Enable nightly config backup**
   - Keep declarative configs tracked under `/srv/infra/`.
   - Test with `./backup-configs.sh --dry-run`, then schedule `backup-configs.sh` via cron or a systemd timer to run nightly.
