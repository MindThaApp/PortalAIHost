#!/usr/bin/env bash
# Configure UFW on the Linux media server: default-deny incoming, allow SSH and
# media-server ports only from trusted home LAN and direct NAS link subnets.
#
# Usage:
#   sudo ./ufw-firewall.sh --dry-run   # Print commands without applying
#   sudo ./ufw-firewall.sh             # Apply firewall rules
set -euo pipefail

# Adjust these subnets to match your network before running.
LAN_SUBNET="${LAN_SUBNET:-192.168.4.0/24}"
NAS_SUBNET="${NAS_SUBNET:-10.10.10.0/24}"

DRY_RUN=0
if [[ "${1:-}" == "--dry-run" ]]; then
    DRY_RUN=1
fi

run_ufw() {
    if (( DRY_RUN == 1 )); then
        echo "[dry-run] ufw $*"
    else
        ufw "$@"
    fi
}

if (( DRY_RUN == 0 )) && [[ "${EUID}" -ne 0 ]]; then
    echo "Run as root (sudo) or pass --dry-run to preview." >&2
    exit 1
fi

echo "Configuring UFW for LAN_SUBNET=${LAN_SUBNET} and NAS_SUBNET=${NAS_SUBNET}"

run_ufw default deny incoming
run_ufw default allow outgoing

# Allowed TCP ports:
#   22    SSH
#   1234  LM Studio
#   7801  SwarmUI (optional)
#   8000  Speaches (faster-whisper)
#   8002  WhisperX
#   8004  Chatterbox TTS
#   8005:8007  Seed-VC / Demucs / Lip-sync workers
#   8080  llama-server
#   8090  Health & control API
#   8188  ComfyUI
#   50000 CosyVoice2 (optional)
TCP_PORTS=(
    "22"
    "1234"
    "7801"
    "8000"
    "8002"
    "8004"
    "8005:8007"
    "8080"
    "8090"
    "8188"
    "50000"
)

for subnet in "$LAN_SUBNET" "$NAS_SUBNET"; do
    for port in "${TCP_PORTS[@]}"; do
        run_ufw allow from "$subnet" to any port "$port" proto tcp
    done
done

run_ufw --force enable
run_ufw status verbose
