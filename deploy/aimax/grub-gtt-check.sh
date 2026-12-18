#!/usr/bin/env bash
# Read-only verification of Linux kernel (6.17+), GRUB GTT/TTM/IOMMU flags,
# and live AMDGPU GTT memory size on Strix Halo (gfx1151, 128 GB UMA).
set -euo pipefail

MIN_MAJOR=6
MIN_MINOR=17
MIN_GTT_GIB=100

failures=0

echo "=== 1. Kernel version check (require ${MIN_MAJOR}.${MIN_MINOR}+) ==="
krel="$(uname -r)"
kmajor="$(echo "$krel" | cut -d. -f1)"
kminor="$(echo "$krel" | cut -d. -f2)"
echo "Detected kernel: ${krel}"

if (( kmajor > MIN_MAJOR )) || { (( kmajor == MIN_MAJOR )) && (( kminor >= MIN_MINOR )); }; then
    echo "[OK] Kernel meets ${MIN_MAJOR}.${MIN_MINOR}+ requirement."
else
    echo "[FAIL] Kernel ${krel} is older than ${MIN_MAJOR}.${MIN_MINOR}."
    failures=$((failures + 1))
fi

echo
echo "=== 2. GRUB kernel command line check (/proc/cmdline) ==="
cmdline="$(cat /proc/cmdline)"
for param in "amdgpu.gttsize=114688" "ttm.pages_limit=32768000" "iommu=pt"; do
    if grep -qw -- "$param" <<< "$cmdline"; then
        echo "[OK] Found ${param}"
    else
        echo "[WARN] Missing ${param} in /proc/cmdline"
        failures=$((failures + 1))
    fi
done

echo
echo "=== 3. Live GTT memory check ==="
gtt_found=0
for f in /sys/class/drm/card*/device/mem_info_gtt_total; do
    if [[ -r "$f" ]]; then
        gtt_bytes="$(cat "$f")"
        gtt_gib=$(( gtt_bytes / 1024 / 1024 / 1024 ))
        echo "Detected ${f}: ${gtt_gib} GiB (${gtt_bytes} bytes)"
        gtt_found=1
        if (( gtt_gib >= MIN_GTT_GIB )); then
            echo "[OK] GTT memory (${gtt_gib} GiB) meets >= ${MIN_GTT_GIB} GiB target."
        else
            echo "[FAIL] GTT memory (${gtt_gib} GiB) is below ${MIN_GTT_GIB} GiB target."
            failures=$((failures + 1))
        fi
    fi
done

if (( gtt_found == 0 )); then
    echo "[WARN] /sys/class/drm/card*/device/mem_info_gtt_total not readable; trying dmesg..."
    if dmesg 2>/dev/null | grep -i "GTT memory"; then
        echo "[INFO] Review the dmesg GTT memory line above."
    else
        echo "[FAIL] Could not read GTT memory from sysfs or dmesg (try running with sudo)."
        failures=$((failures + 1))
    fi
fi

echo
if (( failures > 0 )); then
    cat <<'EOF'
Recommended /etc/default/grub addition:
  GRUB_CMDLINE_LINUX_DEFAULT="quiet splash amdgpu.gttsize=114688 ttm.pages_limit=32768000 iommu=pt"

After editing /etc/default/grub, update GRUB (e.g. sudo update-grub or sudo grub2-mkconfig) and reboot.
EOF
    exit 1
fi

echo "All kernel and GTT checks passed."
