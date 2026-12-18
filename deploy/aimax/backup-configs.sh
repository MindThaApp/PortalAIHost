#!/usr/bin/env bash
# Nightly rsync backup of declarative server configuration (/srv/infra/)
# to the NAS (/mnt/nas/backups/aimax-infra/), excluding model weights and caches.
#
# Usage:
#   ./backup-configs.sh --dry-run
#   ./backup-configs.sh
#
# Example cron entry (03:15 daily):
#   15 3 * * * /srv/infra/backup-configs.sh >> /var/log/aimax-config-backup.log 2>&1
set -euo pipefail

SRC_DIR="${SRC_DIR:-/srv/infra/}"
NAS_MOUNT="${NAS_MOUNT:-/mnt/nas}"
DEST_DIR="${DEST_DIR:-${NAS_MOUNT}/backups/aimax-infra/}"

DRY_RUN_FLAG=()
if [[ "${1:-}" == "--dry-run" ]]; then
    DRY_RUN_FLAG=(--dry-run)
fi

if [[ ! -d "$SRC_DIR" ]]; then
    echo "[ERROR] Source directory not found: ${SRC_DIR}" >&2
    exit 1
fi

# Trigger systemd automount if configured, then verify mount is active.
ls "$NAS_MOUNT" >/dev/null 2>&1 || true
if ! mountpoint -q "$NAS_MOUNT"; then
    echo "[ERROR] NAS mount is not active at ${NAS_MOUNT}; aborting backup." >&2
    exit 1
fi

if (( ${#DRY_RUN_FLAG[@]} == 0 )); then
    mkdir -p "$DEST_DIR"
fi

echo "[$(date -u +"%Y-%m-%dT%H:%M:%SZ")] Syncing ${SRC_DIR} -> ${DEST_DIR}"

rsync -avh --itemize-changes \
    "${DRY_RUN_FLAG[@]}" \
    --exclude='models/' \
    --exclude='cache/' \
    --exclude='*.safetensors' \
    --exclude='*.gguf' \
    --exclude='*.bin' \
    --exclude='*.pt' \
    --exclude='*.pth' \
    --exclude='*.ckpt' \
    --exclude='*.onnx' \
    "$SRC_DIR" "$DEST_DIR"

echo "[$(date -u +"%Y-%m-%dT%H:%M:%SZ")] Backup complete."
