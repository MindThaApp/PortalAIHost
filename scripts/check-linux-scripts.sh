#!/usr/bin/env bash
# Checks the input guards of the Linux scripts and the hardening lines of the system unit. Downloads nothing,
# builds nothing and writes only to a temp folder it removes again.
#
#   scripts/check-linux-scripts.sh        (needs bash, jq; run in CI on Linux)
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
fetch="$repo_root/scripts/fetch-engine-linux.sh"
publish="$repo_root/scripts/publish-linux.sh"
unit="$repo_root/packaging/linux/portal-ai-host.service"
tmp="$(mktemp -d "${TMPDIR:-/tmp}/portalaihost-check.XXXXXX")"
trap 'rm -rf "$tmp"' EXIT
failures=0

# expect <exit code> <text the error must contain> <command...>
expect() {
  local want="$1" text="$2"; shift 2
  local got=0 out
  out="$("$@" 2>&1)" || got=$?
  if [ "$got" -ne "$want" ] || [[ "$out" != *"$text"* ]]; then
    echo "FAIL: $* -> exit $got (want $want), output: $out" >&2
    failures=$((failures + 1))
  else
    echo "ok: $*"
  fi
}

# A lock file with one build; the hash stays a placeholder so nothing would ever be installed.
lock_with() {
  local flavour="$1" asset="$2" tag="${3:-b1234}"
  jq -n --arg f "$flavour" --arg a "$asset" --arg t "$tag" '{
    source: "https://github.com/ggml-org/llama.cpp/releases/download", tag: $t,
    builds: [{flavour: $f, arch: "x64", asset: $a, sha256: "PLACEHOLDER-SHA256"}]}' > "$tmp/lock.json"
}

export PORTALAIHOST_ENGINE_ROOT="$tmp/engine"
export PORTALAIHOST_ENGINE_LOCK="$tmp/lock.json"

# publish-linux.sh: only linux-x64 and linux-arm64 (it stops before dotnet runs).
expect 2 "unknown rid" bash "$publish" --rid ../../etc
expect 2 "unknown rid" bash "$publish" --rid "linux-x64/../x"
expect 2 "unknown rid" bash "$publish" --rid win-x64

# fetch-engine-linux.sh: flavour and arch on the command line.
expect 2 "unknown flavour" bash "$fetch" --flavour ../evil
expect 2 "unknown flavour" bash "$fetch" --flavour "cpu "
expect 2 "unknown arch" bash "$fetch" --arch ../x

# fetch-engine-linux.sh: names in the lock file are checked before any download.
lock_with "../evil" "llama.tar.gz"
expect 1 "unknown flavour" bash "$fetch" --arch x64
lock_with cpu "../llama.tar.gz"
expect 1 "contains '/' or '..'" bash "$fetch" --arch x64
lock_with cpu "sub/llama.tar.gz"
expect 1 "contains '/' or '..'" bash "$fetch" --arch x64
lock_with cpu "llama.tar.gz" "../tag"
expect 1 "contains '/' or '..'" bash "$fetch" --arch x64
lock_with cpu "llama.tar.gz"
expect 1 "placeholder" bash "$fetch" --arch x64
[ ! -e "$tmp/engine" ] || { echo "FAIL: the engine folder was created" >&2; failures=$((failures + 1)); }

# Downloads are HTTPS-only with TLS 1.2 or newer.
grep -q -- "--proto '=https' --proto-redir '=https' --tlsv1.2" "$fetch" || { echo "FAIL: curl is not pinned to HTTPS" >&2; failures=$((failures + 1)); }

# The system unit carries the sandbox lines (a folder in DeviceAllow= is silently ignored by systemd).
for line in "DeviceAllow=char-drm rw" "CapabilityBoundingSet=" "RestrictNamespaces=yes" "ProtectKernelLogs=yes" \
            "ProtectClock=yes" "SystemCallFilter=@system-service" "SystemCallErrorNumber=EPERM"; do
  grep -qx -- "$line" "$unit" || { echo "FAIL: $unit lacks: $line" >&2; failures=$((failures + 1)); }
done
if grep -q '^DeviceAllow=/dev/dri' "$unit"; then echo "FAIL: DeviceAllow=/dev/dri is ignored by systemd" >&2; failures=$((failures + 1)); fi

if [ "$failures" -gt 0 ]; then
  echo "$failures check(s) failed" >&2
  exit 1
fi
echo "all Linux script checks passed"
