# Portal AI Host for Linux

A headless host: the same HTTP API, pairing and relay as the Windows host. Portal apps pair with it and use it the
same way. Release tarballs are built by `scripts/publish-linux.sh` for `linux-x64` and `linux-arm64`.

## Install (user service, simplest)

```sh
mkdir -p ~/.local/opt && tar -xzf portal-ai-host-*-linux-x64.tar.gz -C ~/.local/opt portal-ai-host
mkdir -p ~/.config/systemd/user && cp portal-ai-host.user.service ~/.config/systemd/user/portal-ai-host.service
systemctl --user daemon-reload && systemctl --user enable --now portal-ai-host
```

For a system-wide service use `portal-ai-host.service` (see the comments at its top).

## Engines

The host needs a `llama-server` build in `engine/<flavour>/` beside the executable: `vulkan` (also AMD and Intel
GPUs), `rocm` (AMD compute) or `cpu`. `scripts/fetch-engine-linux.sh` downloads pinned builds once the hashes in
`engine/engine.linux.lock.json` are pinned (they ship as placeholders). You can also copy your own llama.cpp build.

## Use

```sh
portal-ai-host models add ~/models/some-model.gguf   # registers the file where it is (stop the host first)
portal-ai-host models use <id>                       # choose the active model
portal-ai-host remote on                             # let other devices use this PC (LAN listener)
portal-ai-host pair                                  # prints a pairing code and the link a device scans or opens
portal-ai-host requests / approve <id>               # apps ask for access; you approve here
portal-ai-host status                                # or open http://127.0.0.1:41880/ in a browser on this machine
```

## Files

Data, config and state follow the XDG folders (`~/.local/share/portal-ai-host`, `~/.config/portal-ai-host`,
`~/.local/state/portal-ai-host`), or one folder set with `PORTALAIHOST_DATA_ROOT`. Secrets (`state/secrets`) are
owner-only (`0700` folder, `0600` files). The host never moves or deletes your model files.

## Admin commands and the service user

The command line admin commands (`pair`, `requests`, `approve`, `models`, `remote`) talk to the running host over
loopback and refuse to send the admin token unless the listener belongs to the same user as the command. With the
system unit the host runs as a dynamic service user, so root cannot drive them directly; run them as the service
user (`sudo -u <service user> portal-ai-host status`) or manage the host with `systemctl`. This is deliberate and
there is no opt-in to relax it.
