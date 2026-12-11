# Linux host

Status: draft 1. Goal: a Linux build of Portal AI Host (headless service, optional loopback status page) that
Portal clients pair with and use exactly like the Windows host. Wire compatibility is the hard requirement:
the HTTP API (`api-v1.md`), pairing, QR and address sharing (`remote-v1.md`) and the end-to-end relay protocol
and crypto are unchanged. A client cannot tell the hosts apart.

## 1. What is shared

These libraries already target plain `net10.0` and build and test on Linux. Nothing in them changes behaviour.

| Library | Holds |
|---|---|
| `Portal.AiHost.Contracts` | wire types, error codes, JSON context |
| `Portal.AiHost.Models` | catalogue (signed, verified), store, planner, downloader, discovery scanner |
| `Portal.AiHost.Core` | auth and tokens, fair scheduler, runtime, pairing, device store, relay protocol, remote crypto, backends |
| `Portal.AiHost.Server` | Kestrel API, LAN listener, relay bridge, remote access |
| `Portal.AiHost.Engine` | supervised `llama-server`, GGUF reader, runtime probe, flavour download |

Shared code reaches the OS only through interfaces: `IHostKeyProtector`, `ISecretProtector`,
`ICallerIdentityResolver`, `IHardwareProbe`, `IProcessUsageProbe`, `IEaseOffSensors`. A build guard
(section 7) keeps Windows-only APIs out of the shared libraries.

## 2. What is per platform

| Concern | Windows | Linux (`Portal.AiHost.Platform.Linux`) |
|---|---|---|
| Key and secret storage | DPAPI | file protector: AES-256-GCM under a random master key kept in a `0600` file in a `0700` folder |
| Caller identity of a loopback request | TCP table plus process query | `/proc/net/tcp{,6}` socket inode, then `/proc/<pid>/fd`, `exe` and `status` |
| Hardware probe | DXGI, WMI | `/proc/meminfo`, `/proc/cpuinfo`, `/sys/class/drm` (amdgpu, i915, nvidia sysfs), `/sys/class/power_supply` |
| Data folders | LocalState or `%LOCALAPPDATA%` | XDG: `$XDG_DATA_HOME/portal-ai-host` (default `~/.local/share`), config in `$XDG_CONFIG_HOME`, state/logs in `$XDG_STATE_HOME`; system unit uses `/var/lib/portal-ai-host` |
| Shell | WinUI window, tray, MSIX, Store licensing | none; console host plus a loopback status page |
| Admin channel | named pipe | loopback admin endpoints on the status port, guarded by a `0600` token file; the `portal-ai-host` CLI uses them |
| Single instance | pipe name | exclusive lock file in the state folder |
| Auto start | MSIX startup task | systemd unit (system or user) |

The Windows app, tray, Store code and the Windows projects are not touched by this work.

## 3. Key storage

`LinuxFileSecretProtector` (`Portal.AiHost.Platform.Linux`) implements both `IHostKeyProtector` and `ISecretProtector`.
The master key (32 random bytes) lives in `<state>/secrets/master.key`, created with mode `0600` inside a `0700`
folder. A blob is `version(1) | nonce(12) | tag(16) | ciphertext`, bound to a purpose string as associated data so
a blob of one purpose cannot be swapped for another. A wrong or missing key raises `HostKeyDamagedException`
for definite damage (the same contract as DPAPI). The file protects against other local users and stray
backups of the data folder, not against root or the same user, the same boundary DPAPI gives. A libsecret
backed protector can replace it later behind the same interface.

## 4. Service

`src/PortalAIHost.LinuxService`: a console host (`linux-x64`, `linux-arm64`).

- Composition mirrors the Windows shell for everything the API needs: settings file, model store and downloader,
  client registry and scheduler, `AiHostRuntime`, `AiHostServer` (loopback API, discovery file),
  `RemoteAccess` (LAN listener, pairing, device sessions, relay). Pairing, QR payload and relay are the shared
  code; the host only supplies the interface implementations above.
- LAN discovery: the protocol has no automatic discovery in v1 (`remote-v1.md`): a device learns the address from
  the pairing QR or typing. Nothing to port; the discovery file for local clients is written under the XDG data folder.
- Status page: `127.0.0.1` only, separate port, read-only HTML plus `/status.json`: host version, engine state,
  loaded models, paired devices count, LAN address and port, pairing QR payload text for an admin on the same
  machine. No tokens are shown. Terminal mode prints the same data with `status`.
- Shutdown on SIGTERM and SIGINT, clean engine stop. Exit codes follow the Windows host (4 start failed).
- Units under `packaging/linux/`: `portal-ai-host.service` (system, dedicated user, hardened) and
  `portal-ai-host.user.service` (user level), plus a sample environment file.

## 5. Model backends

`llama-server` is a child process (`Portal.AiHost.Engine`, already cross-platform apart from the `.exe` suffix and
the Windows job object). The Linux composition uses `engine/<flavour>/llama-server` with flavours `vulkan`,
`rocm`, `cpu` and the same placement and fallback rules. Process containment uses `PR_SET_PDEATHSIG`-style
supervision through the existing supervisor kill-on-dispose path. `scripts/fetch-engine-linux.sh` downloads a pinned
llama.cpp release and verifies SHA-256 against `engine/engine.linux.lock.json`; hashes are placeholders until the
owner pins real ones. Voice, vision, upscaling and music helpers are Windows-only for now and report
`engine_missing` exactly like a Windows host without them. Signed catalogue files are untouched; any new entries are
proposed in `docs/*.proposed.json` with `"placeholder": true`.

## 6. Packaging

`dotnet publish -r linux-x64|linux-arm64`, framework-dependent or self-contained, plus `scripts/publish-linux.sh`
producing a tarball with the unit files and the install notes. No Windows dependency in the tarball.

## 7. Test plan

1. Unit tests for every Linux platform class (protector round trip, tamper, wrong purpose, file modes, XDG paths,
   `/proc` parsing with fixtures, hardware probe parsing with fixture trees).
2. Protocol compatibility suite (`tests/Portal.AiHost.Compat.Tests`): an in-process Linux host with the shared fake
   engine, driven only through HTTP and the public client library: ping, discovery file, token request and approval,
   chat and streaming, error shapes, pairing request and device session crypto, relay frame crypto vectors.
   The fixture is an interface, so a Windows host fixture can run the same tests.
3. Shared-library guard (`tests/Portal.AiHost.PlatformGuard.Tests`): shared projects must target plain `net10.0`,
   must not reference Windows projects, and their sources must not use banned Windows APIs (DPAPI, registry,
   `DllImport` of Windows DLLs, WMI).
4. CI (`.github/workflows/linux-host.yml`): restore, build and test the cross-platform projects on `ubuntu-latest`
   and `windows-latest`, and publish `linux-x64` and `linux-arm64` on Ubuntu.

## 8. Windows re-verification

The Windows projects are unchanged. Re-check on Windows: full solution build, the existing test suites, and a
smoke run of the Windows host (the new projects only add files and solution entries).

## 9. Notes from the security review

- The admin CLI checks the listener's uid before it sends the token, so root cannot use it against the system unit
  (see packaging/linux/README.md for the `sudo -u` form). Kept on purpose.
- Linux caller keys keep the case of the executable path. A Linux client paired before this change under a mixed-case
  path is asked to approve again once. No Linux clients exist yet, so this costs nothing. Windows keys are unchanged.
- Owner check for the first Linux boot on the AI Max: run `systemd-analyze verify` on the unit, then run a GPU engine
  under the hardened unit. If `SystemCallFilter=@system-service` or `ProtectClock=yes` blocks the engine, loosen only
  that line.
