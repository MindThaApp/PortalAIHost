#!/usr/bin/env bash
# Publishes the Linux host and packs a tarball per runtime: artifacts/portal-ai-host-<version>-<rid>.tar.gz
#
#   scripts/publish-linux.sh [--rid linux-x64|linux-arm64]... [--framework-dependent]
#
# Self-contained by default (no .NET install needed on the target). The tarball holds the host, the signed
# catalogue files (byte for byte as in the repository), the systemd units and the install notes. Engine builds
# are not included; run scripts/fetch-engine-linux.sh on the target (or copy engine/<flavour> in).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
rids=()
self_contained=true
while [ $# -gt 0 ]; do
  case "$1" in
    --rid)
      # The rid becomes part of folder names that are removed and recreated below, so only these two are accepted.
      [[ "${2:?--rid needs a value}" =~ ^linux-(x64|arm64)$ ]] || { echo "unknown rid: $2 (linux-x64 or linux-arm64)" >&2; exit 2; }
      rids+=("$2"); shift 2 ;;
    --framework-dependent) self_contained=false; shift ;;
    -h|--help) sed -n '2,8p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done
[ ${#rids[@]} -gt 0 ] || rids=(linux-x64 linux-arm64)

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo_root/src/PortalAIHost.LinuxService/PortalAIHost.LinuxService.csproj" | head -n 1)"
out="$repo_root/artifacts"
mkdir -p "$out"

for rid in "${rids[@]}"; do
  stage="$out/stage-$rid"
  rm -rf "$stage"
  dotnet publish "$repo_root/src/PortalAIHost.LinuxService" -c Release -r "$rid" \
    --self-contained "$self_contained" -o "$stage/portal-ai-host" --nologo -v q
  cp "$repo_root"/packaging/linux/* "$stage/"
  tar -czf "$out/portal-ai-host-$version-$rid.tar.gz" -C "$stage" .
  rm -rf "$stage"
  echo "wrote $out/portal-ai-host-$version-$rid.tar.gz"
done
