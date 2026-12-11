#!/usr/bin/env bash
# Downloads the pinned llama.cpp Linux builds into engine/<flavour>/ and verifies SHA-256.
#
#   scripts/fetch-engine-linux.sh [--flavour vulkan|rocm|cpu]... [--arch x64|arm64] [--force] [--print-hash]
#
# Reads engine/engine.linux.lock.json (tag + SHA-256 per asset). Downloads only from the official
# ggml-org/llama.cpp release URL named in the lock file. A flavour folder is replaced only when it carries
# the .engine-fetch marker this script writes; any other folder is left alone and reported.
#
# The lock file ships with PLACEHOLDER hashes. The script refuses to install an asset whose hash is a
# placeholder. --print-hash downloads an asset and prints its SHA-256 so the owner can pin it (it installs nothing).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
engine_root="${PORTALAIHOST_ENGINE_ROOT:-$repo_root/engine}"
lock="${PORTALAIHOST_ENGINE_LOCK:-$repo_root/engine/engine.linux.lock.json}"
marker=".engine-fetch"
flavours=()
arch=""
force=0
print_hash=0

# Flavour names become folder names under engine/, so only these exact names are accepted (here and in the lock file).
valid_flavour() { [[ "$1" =~ ^(vulkan|rocm|cpu)$ ]]; }
# Asset names and the tag become a URL path and a file name in the work folder: no folders, no "..".
valid_name() { [ -n "$1" ] && [[ "$1" != */* ]] && [[ "$1" != *..* ]]; }
# Downloads: HTTPS only, also after redirects, and TLS 1.2 or newer.
fetch() { curl --proto '=https' --proto-redir '=https' --tlsv1.2 --fail --location --silent --show-error --output "$1" "$2"; }

while [ $# -gt 0 ]; do
  case "$1" in
    --flavour)
      valid_flavour "${2:?--flavour needs a value}" || { echo "unknown flavour: $2 (vulkan, rocm or cpu)" >&2; exit 2; }
      flavours+=("$2"); shift 2 ;;
    --arch)
      arch="${2:?--arch needs a value}"
      [[ "$arch" =~ ^(x64|arm64)$ ]] || { echo "unknown arch: $arch (x64 or arm64)" >&2; exit 2; }
      shift 2 ;;
    --force) force=1; shift ;;
    --print-hash) print_hash=1; shift ;;
    -h|--help) sed -n '2,13p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done

for tool in jq curl tar sha256sum; do
  command -v "$tool" >/dev/null 2>&1 || { echo "missing tool: $tool" >&2; exit 2; }
done

if [ -z "$arch" ]; then
  case "$(uname -m)" in
    x86_64|amd64) arch=x64 ;;
    aarch64|arm64) arch=arm64 ;;
    *) echo "unsupported machine: $(uname -m)" >&2; exit 2 ;;
  esac
fi

source_url="$(jq -r '.source' "$lock")"
if [ "$source_url" != "https://github.com/ggml-org/llama.cpp/releases/download" ]; then
  echo "Lock file source is not the official llama.cpp release URL." >&2
  exit 1
fi
tag="$(jq -r '.tag' "$lock")"

is_placeholder() { case "$1" in PLACEHOLDER*|"") return 0 ;; *) return 1 ;; esac; }

work="$(mktemp -d "${TMPDIR:-/tmp}/portalaihost-fetch.XXXXXX")"
trap 'rm -rf "$work"' EXIT

jq -c --arg arch "$arch" '.builds[] | select(.arch == $arch)' "$lock" | while read -r build; do
  flavour="$(jq -r '.flavour' <<<"$build")"
  asset="$(jq -r '.asset' <<<"$build")"
  sha="$(jq -r '.sha256' <<<"$build")"
  if ! valid_flavour "$flavour"; then
    echo "Lock file names an unknown flavour ($flavour); only vulkan, rocm and cpu are allowed." >&2
    exit 1
  fi
  if ! valid_name "$asset" || ! valid_name "$tag"; then
    echo "$flavour: the asset name or tag in the lock file contains '/' or '..'; refusing to use it." >&2
    exit 1
  fi
  if [ ${#flavours[@]} -gt 0 ] && ! printf '%s\n' "${flavours[@]}" | grep -qx "$flavour"; then continue; fi

  if is_placeholder "$tag" || is_placeholder "$asset"; then
    echo "$flavour: tag or asset name is a placeholder; pin them in $lock first." >&2
    exit 1
  fi
  url="$source_url/$tag/$asset"

  if [ "$print_hash" -eq 1 ]; then
    echo "$flavour: downloading $asset to compute its SHA-256 (nothing is installed)"
    fetch "$work/$asset" "$url"
    echo "$flavour $asset $(sha256sum "$work/$asset" | cut -d' ' -f1)"
    continue
  fi

  if is_placeholder "$sha"; then
    echo "$flavour: the SHA-256 in the lock file is a placeholder; refusing to install. Run with --print-hash and pin it." >&2
    exit 1
  fi

  dest="$engine_root/$flavour"
  if [ -f "$dest/$marker" ] && [ "$force" -eq 0 ] && [ "$(cat "$dest/$marker")" = "$tag $sha" ]; then
    echo "$flavour: up to date ($tag)"
    continue
  fi
  if [ -e "$dest" ] && [ ! -f "$dest/$marker" ]; then
    echo "$flavour: $dest exists but was not created by this script; skipping." >&2
    continue
  fi

  echo "$flavour: downloading $asset"
  fetch "$work/$asset" "$url"
  got="$(sha256sum "$work/$asset" | cut -d' ' -f1)"
  if [ "$got" != "$sha" ]; then
    echo "$asset: SHA-256 mismatch (got $got, expected $sha). Nothing was installed." >&2
    exit 1
  fi

  stage="$work/stage-$flavour"
  mkdir -p "$stage"
  # GNU tar strips leading slashes and skips members whose names contain "..", but it does extract symbolic links
  # whatever they point at, so an archive with a link that leaves the stage (absolute or with "..") is refused.
  tar -xzf "$work/$asset" -C "$stage" --no-same-owner
  if [ -n "$(find "$stage" -type l \( -lname '/*' -o -lname '*..*' \) -print -quit)" ]; then
    echo "$asset: the archive holds a link that points outside it; nothing was installed." >&2
    exit 1
  fi
  exe="$(find "$stage" -type f -name llama-server | head -n 1)"
  if [ -z "$exe" ]; then
    echo "$asset: no llama-server in the archive; nothing was installed." >&2
    exit 1
  fi

  # Replace only a folder this script made (it carries the marker); never anything else.
  if [ -f "$dest/$marker" ]; then rm -rf "$dest"; fi
  mkdir -p "$dest"
  cp -a "$(dirname "$exe")/." "$dest/"
  chmod +x "$dest/llama-server"
  printf '%s %s' "$tag" "$sha" > "$dest/$marker"
  echo "$flavour: installed $tag into $dest"
done
