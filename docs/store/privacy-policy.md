# Portal AI Host privacy policy

Last updated: 22 November 2026. Applies to Portal AI Host 1.0 for Windows.

Portal AI Host runs an AI model on your own PC and lets the apps you approve use it. It is built so that your
text stays on your PC.

## In short

- Your prompts and the model's answers are processed on your PC only by default. They are never sent to us or to anyone else unless you turn on "Other devices" for your own paired devices or connect an external backend on your network.
- Prompts and answers are never saved or logged.
- No account, no sign-in, no advertising, no telemetry and no analytics.
- If the app crashes it sends a short crash report so we can fix the problem. This is on by default and you can turn it off at any time (see "Crash reports" below). Reports never include your files or what you type.
- By default, the app connects to the internet only to check the Microsoft Store for updates, send optional scrubbed crash reports (unless turned off), and download the AI model files or optional NVIDIA CUDA engine files you choose.

## What the app does with your text

When you or an approved app sends a request, the text goes to the AI engine that runs inside the app on your PC.
The answer comes back the same way. Requests are held in memory only while they are being answered. They are not
written to disk, not kept in a history and not logged. The "Try it" box works the same way: nothing typed there is
saved.

The app keeps only counts and timings in memory (for example how many requests are waiting), never their content.

## Which apps can use the model

By default, the host listens on your PC only (the loopback address 127.0.0.1), and other computers on your network cannot reach it until you turn on "Other devices" in Settings.

An app on your PC must ask first. Portal AI Host shows the app's name and whether its publisher is verified, and
you decide whether to allow it. You can remove an app's access at any time on the "Devices and apps" page. An app
running under another Windows user account is refused.

When you choose to turn on "Other devices" in Settings, the packaged app declares a Windows Firewall rule that:
- Allows connections from your home (Private) network only, for sharing with your own devices.
- Public networks stay blocked, and sharing is off by default until you turn it on.

## What is stored on your PC

The app stores, in its own data folder on your PC:
- your settings (for example the models folder, start with Windows, and when to free memory);
- the list of apps you allowed, with their name, publisher or program path, and the date they were added and last
  used;
- the access keys for those apps, protected with Windows data protection (DPAPI) for your user account;
- a list of the model files it downloaded, with their sizes and checksums;
- a small file that tells approved apps on this PC how to reach the host.

Model files are saved in the app's own data folder, or in another models folder you choose. None of this leaves
your PC. Uninstalling the app removes its data folder, including the models in it; models in a folder you chose
yourself stay until you delete them.

## Internet connections

By default, the app connects to the internet only for:
- **Model downloads:** The list of models is built into the app and signed, and every download address in it points to huggingface.co (Hugging Face, which hosts the models). A download request contains the file address and a user agent of the form "PortalAIHost/1.0"; like any web request, Hugging Face sees your IP address. Hugging Face's own privacy policy applies to those requests: https://huggingface.co/privacy
- **Optional NVIDIA CUDA engine downloads:** If you choose to install an optional CUDA runtime flavour for NVIDIA graphics cards, the app downloads the SHA-256-verified archive from its pinned GitHub release URL (`github.com`).
- **Crash reports:** On by default and scrubbed on your PC before sending (see "Crash reports" below). Turning it off stops crash reports immediately.
- **Microsoft Store update checks:** Queries the Microsoft Store for pending app updates (it never downloads or installs updates automatically).

Optional connections (off by default):
- **Other devices relay:** Only when you turn on "Other devices" and relay access in Settings does the host connect outbound to `portal-relay.portalai.workers.dev` (or a relay address you configure) to pass end-to-end encrypted traffic between your PC and your paired devices.
- **External backends:** If you add external AI servers in Settings, the app connects only to the addresses you configured. Cloud rendering in Settings is disabled in the Microsoft Store edition.

The app does not send prompts, answers, hardware details, usage statistics or any identifier to us or to any other
service. The hardware check on first run (memory, graphics card, free disk space) happens on your PC and is used
only to recommend a model.

## Children

The app does not collect personal information from anyone, including children.

## Changes

If a future version adds a feature that changes any of the above, this policy will be updated before that version is released, and any new network-sharing feature will be off until you turn it on.

## Contact

Questions or concerns: mindthaapp@gmail.com

## Crash reports

Portal AI Host sends a crash report when the window or the host stops unexpectedly, so that we can find and fix
the cause. This is on by default.

What is sent: the error type and where in the app it happened (function and module names, never the error text), the app
version, the Windows version and the kind of build (store or development). Whether the report came from the window or
the host.

What is never included by the app: your prompts or the model's answers, any file names or folder paths (including your Windows user name and the models folder), your computer's name, your account name, error message text, or request contents. Paths, names and anything that looks like typed text are removed on your PC before a report leaves it, and default PII fields and machine names are disabled in the app (`SendDefaultPii = false`, `ServerName = null`). Like any HTTPS connection, the crash-reporting endpoint receives a network connection from your IP address; server-side IP discarding is configured in the Sentry project settings on sentry.io rather than verified from app code.

How to turn it off: open Settings > Privacy and switch off "Send crash reports". It stops straight away and the app
never asks again. You can also untick it on the welcome screen the first time you run the app.

How long we keep it: configured for 90-day retention in the publisher's Sentry project settings on sentry.io (managed server-side, not enforced in app code).

Questions or deletion requests: mindthaapp@gmail.com.
