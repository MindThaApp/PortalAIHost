# PortalAIHost "Home" — Smart Home, Security, Cat Deterrent, Recording & Clip Management Spec

- **Status:** Draft v1.0 (Spec-first — coordinator review required before implementation)
- **Target Repo:** `PortalAIHost` (`docs/specs/home.md`)
- **Scope:** Smart home control, local security camera monitoring, phone alerts, humane cat deterrent, NAS/cloud recording, full clip management, outward ecosystem bridges, and local-first feedback/learning.
- **Conventions:**
  - Every unverified estimate or platform assumption is explicitly tagged `ASSUMPTION`.
  - All network examples use RFC 5737 documentation addresses (`192.0.2.x`) and placeholder hostnames/paths (`homeassistant.local`, `frigate.local`, `\\nas.local\cameras`). No real IPs, hostnames, device names, share paths, or tokens appear anywhere in code, docs, or tests.

---

## 1. Overview & Goals

The **Home** section extends PortalAIHost from a local model runner into a **private, local-first smart home and security hub** running on the user's Windows PC:

1. **Broadest possible device and camera compatibility** without locking the user into one vendor's cloud or subscription.
2. **Local-first intelligence:** object detection, optional face recognition, individual animal re-identification, plain-English automation drafting, daily summaries, and natural-language footage search run on the user's own hardware.
3. **Hard physical-security and humane-deterrent guardrails:** autonomous actions can never unlock doors, open garages, disarm alarms, or physically contact an animal.
4. **Ring/Blink-class remote experience without cloud lock-in:** rich phone alerts, E2E-encrypted remote viewing via the existing Portal relay (`docs/remote-v1.md`), NAS continuous recording, optional client-side encrypted cloud backup, and full clip management.
5. **Bidirectional ecosystem support:** control devices from 23 ecosystems inside PortalAIHost and expose cameras/devices outward to Apple Home, Google Home, Amazon Alexa, and SmartThings.

---

## 2. Device & Camera Compatibility Layers (Priority Order)

Compatibility is built as five composable layers, implemented and tried in priority order:

| Priority | Layer | Protocol / Transport | Auth & Secret Storage | Coverage & Role |
|---|---|---|---|---|
| **1 (Primary)** | **Home Assistant Connector** | REST API (`http://homeassistant.local:8123/api/`) + WebSocket API (`ws://homeassistant.local:8123/api/websocket`) | Long-Lived Access Token stored **only** in Windows Credential Manager (never in settings JSON or logs) | Unlocks 2,000+ integrations: Tapo, Tuya (local & cloud), Blink, Ring, Alexa bridges, Bluetooth via ESPHome proxies, Zigbee (ZHA/Zigbee2MQTT), Z-Wave JS, Sonos, Shelly, Hue, IKEA, Aqara, Hive, Netatmo, Ecobee. Official docs: [HA REST API](https://developers.home-assistant.io/docs/api/rest/), [HA WebSocket API](https://developers.home-assistant.io/docs/api/websocket/). |
| **2** | **Direct Matter Controller** | Matter over IPv6 (Wi-Fi / Ethernet / Thread via Border Router) | Commissioning fabric credentials in Windows Credential Manager | Direct local control for users who do **not** run Home Assistant; supports lights, plugs, sensors, thermostats, locks (confirm-gated), and Matter 1.5+ cameras. Official spec: [CSA Matter](https://csa-iot.org/all-solutions/matter/). |
| **3** | **Direct Cameras (ONVIF + RTSP)** | WS-Discovery / ONVIF Profile S & T + RTSP/RTSPS (`rtsp://192.0.2.10:554/stream1`) | Per-camera username/password in Windows Credential Manager | Direct local video ingest for Tapo C-series, Reolink, Hikvision, Dahua, Amcrest, Ubiquiti UniFi Protect (RTSPS), and generic ONVIF cameras. Supports dual-stream (sub-stream for AI detection, main stream for recording). Official spec: [ONVIF Profiles](https://www.onvif.org/profiles/). |
| **4 (Optional)** | **Frigate NVR Connector** | Frigate HTTP API (`http://frigate.local:5000/api/...`) + optional MQTT event feed | Optional Bearer/Basic credentials in Windows Credential Manager | For users already running Frigate NVR; ingests existing camera streams, motion/object events, snapshots, and clip references without duplicating RTSP decode load. Official docs: [Frigate NVR Docs](https://docs.frigate.video/). |
| **5** | **Amazon Alexa Bridge** | Home Assistant Alexa integration (Nabu Casa or manual) or local Matter bridge | Managed inside Home Assistant | **No custom Alexa skill in v1.** Devices and cameras are exposed to Alexa through Home Assistant's Alexa or Matter bridge (see Section 3.2). Official docs: [HA Alexa Integration](https://www.home-assistant.io/integrations/alexa/). |

### 2.1 Cloud-Only Camera Limitations (Explicitly Documented in UI & Docs)

Some popular consumer cameras do **not** expose local ONVIF or continuous RTSP streams:

- **Blink:** Cloud-polling API only via Home Assistant ([HA Blink](https://www.home-assistant.io/integrations/blink/)). PortalAIHost receives arm/disarm state, motion events, battery/temperature, and recent thumbnails/clips. Continuous 24/7 local recording and low-latency live AI detection are **not** supported by Blink hardware.
- **Ring:** Cloud API only via Home Assistant ([HA Ring](https://www.home-assistant.io/integrations/ring/)). Provides doorbell ding/motion events, snapshots, floodlight control, and cloud clip access (requires an active Ring Home / Protect plan for recordings). No native local RTSP stream.
- **Google Nest:** Cloud-only via Google Smart Device Management (SDM) API ([HA Nest](https://www.home-assistant.io/integrations/nest/)), requiring a one-time \$5 USD Google Device Access registration fee. Provides events and cloud-relayed WebRTC/RTSP live streams, not local LAN RTSP.

When a user adds a cloud-only camera, the UI displays a clear capability badge (`Events & snapshots via Home Assistant — no local continuous RTSP`) so expectations are set up front.

---

## 3. 23-Ecosystem Bidirectional Compatibility Table & Outward Bridges

### 3.1 Ecosystem Compatibility Matrix

Legend:
- **Control IN:** Control their devices / read their sensors or cameras from PortalAIHost.
- **Expose OUT:** Show PortalAIHost-managed cameras and devices inside their app/voice assistant.
- **Route:** Primary recommended path (`HA` = via Home Assistant, `Direct` = built-in PortalAIHost controller/ONVIF, `Bridge` = via HA bridge or Matter).

| # | Ecosystem | Control IN (from PortalAIHost) | Expose OUT (in their app) | Local vs Cloud | Paid API / Account / Hardware Requirement | Official Source |
|---|---|---|---|---|---|---|
| 1 | **Google Home / Nest** | Yes (via HA Nest SDM + Matter for newer Nest thermostats) | Yes (devices & cameras via HA Google Assistant / Nabu Casa or Matter bridge) | Cloud (SDM & Google Assistant); Local (Matter thermostats) | Google account + one-time **\$5 USD** Device Access SDM fee for Nest API; Nabu Casa optional for easiest outward sync | [HA Nest](https://www.home-assistant.io/integrations/nest/), [Google Device Access](https://developers.google.com/nest/device-access), [HA Google Assistant](https://www.home-assistant.io/integrations/google_assistant/) |
| 2 | **Apple Home (HomeKit)** | Yes (via HA HomeKit Device — pairs HomeKit accessories locally without Apple hub) | Yes (devices & H.264 cameras via HA HomeKit Bridge or Matter) | **Local** (LAN mDNS/HAP) | Free; Apple Home Hub (HomePod / Apple TV) needed only for Apple remote access | [HA HomeKit Device](https://www.home-assistant.io/integrations/homekit_controller/), [HA HomeKit Bridge](https://www.home-assistant.io/integrations/homekit/) |
| 3 | **Samsung SmartThings** | Yes (via HA SmartThings integration) | Yes (devices via Matter bridge; camera exposure limited `ASSUMPTION`) | Cloud (SmartThings API); Local (Matter hub) | Free Samsung account + Personal Access Token; SmartThings Hub for Matter/Zigbee/Z-Wave | [HA SmartThings](https://www.home-assistant.io/integrations/smartthings/), [SmartThings Matter](https://developer.smartthings.com/docs/devices/matter/matter-overview) |
| 4 | **Amazon Alexa** | Partial (status/TTS/routines via HA community Alexa Media or Matter; no native Alexa device-pull API) | Yes (devices & cameras via HA Alexa / Nabu Casa or local Matter bridge; **no custom skill in v1**) | Cloud (Alexa Smart Home API); Local (Matter with Echo hub) | Amazon account; Nabu Casa subscription (optional) or self-hosted AWS Lambda + HTTPS | [HA Alexa](https://www.home-assistant.io/integrations/alexa/), [Alexa CameraStreamController](https://developer.amazon.com/en-US/docs/alexa/device-apis/alexa-camerastreamcontroller.html) |
| 5 | **Philips Hue** | Yes (via HA Hue Bridge API v2, Matter, or direct Zigbee) | No (Hue app manages Hue-paired lights only) | **Local** | Free; Hue Bridge (or universal Zigbee USB coordinator) | [HA Philips Hue](https://www.home-assistant.io/integrations/hue/) |
| 6 | **Tapo / Kasa (TP-Link)** | Yes (Direct ONVIF/RTSP for Tapo C-series cameras; HA TP-Link Smart Home for plugs/bulbs/cameras; Matter on newer models) | No (vendor app only) | **Local** (polling + RTSP/ONVIF; Tapo app needed once to create local camera credentials) | Free TP-Link account for initial onboarding; no recurring API fee | [HA TP-Link](https://www.home-assistant.io/integrations/tplink/), [TP-Link RTSP Guide](https://www.tp-link.com/support/faq/2680/) |
| 7 | **Tuya / Smart Life** | Yes (via HA official Tuya Cloud, community LocalTuya / Tuya Local, or direct Zigbee for Tuya Zigbee devices) | No (vendor app only) | Cloud (official); **Local** (LocalTuya / Zigbee) | Free Tuya Smart / Smart Life account; Tuya IoT developer account needed for cloud/local-key extraction (trial renewals apply for cloud IoT) | [HA Tuya](https://www.home-assistant.io/integrations/tuya/) |
| 8 | **IKEA (DIRIGERA / TRÅDFRI)** | Yes (via HA DIRIGERA / Matter bridge, HA TRÅDFRI, or direct Zigbee) | No (IKEA Home smart app manages DIRIGERA devices only) | **Local** | Free; DIRIGERA hub or universal Zigbee USB coordinator | [HA IKEA TRÅDFRI](https://www.home-assistant.io/integrations/tradfri/), [HA Matter](https://www.home-assistant.io/integrations/matter/) |
| 9 | **Aqara** | Yes (via HA HomeKit Device / Matter through Aqara Hub, or direct Zigbee via ZHA/Zigbee2MQTT) | No (Aqara Home app manages Aqara/Matter-commissioned devices) | **Local** (Zigbee / HomeKit / Matter) | Free; Aqara Hub or universal Zigbee USB coordinator | [HA ZHA](https://www.home-assistant.io/integrations/zha/), [HA HomeKit Device](https://www.home-assistant.io/integrations/homekit_controller/) |
| 10 | **Ring** | Partial — events, snapshots, lights, arm/disarm via HA Ring (no local RTSP) | No (closed vendor app) | **Cloud-only** | Ring account; **Ring Home / Protect subscription** required for cloud video history | [HA Ring](https://www.home-assistant.io/integrations/ring/) |
| 11 | **Blink** | Partial — arm/disarm, motion events, thumbnails, battery/temp via HA Blink (no local RTSP) | No (closed vendor app) | **Cloud-only** (Sync Module 2 offers USB clip backup, not live RTSP) | Blink account; optional Blink Subscription Plan for cloud storage | [HA Blink](https://www.home-assistant.io/integrations/blink/) |
| 12 | **Eufy** | Partial — select mains-powered models expose local RTSP; community `eufy-security-ws` HACS bridge for events/WebRTC (battery cams sleep) | No (closed vendor app) | Hybrid (**Local** RTSP on supported models; Cloud auth/P2P for battery cams) | Free Eufy account (dedicated secondary account recommended for bridge); no mandatory subscription | [Eufy RTSP Support](https://support.eufy.com/s/article/Using-NAS-Storage-Step-by-Step) |
| 13 | **Arlo** | Limited — cloud polling via community `aarlo` integration; **no native RTSP/ONVIF** (unsuitable for real-time local AI) | No (closed vendor app) | **Cloud-only** | Arlo account; **Arlo Secure subscription** required for cloud clip history & AI features | [Arlo Support](https://kb.arlo.com/) |
| 14 | **Reolink** | Yes — **tier-1 local** (Direct ONVIF/RTSP + official HA Reolink integration: PoE/Wi-Fi/NVR, PTZ, floodlights, doorbell, local AI sensors) | No (vendor app only) | **Local** | Free; no cloud account or subscription required | [HA Reolink](https://www.home-assistant.io/integrations/reolink/) |
| 15 | **Sonos** | Yes (via HA Sonos — playback, grouping, volume, TTS & deterrent alarm chimes) | No (audio playback target only) | **Local** (LAN UPnP/WebSocket) | Free Sonos account for initial speaker setup; no API fee | [HA Sonos](https://www.home-assistant.io/integrations/sonos/) |
| 16 | **Shelly** | Yes (via HA Shelly local CoIoT/RPC/MQTT; Matter on Gen3/Gen4) | No (vendor app only) | **Local** | Free; no cloud account required | [HA Shelly](https://www.home-assistant.io/integrations/shelly/) |
| 17 | **SwitchBot** | Yes (via HA SwitchBot Bluetooth locally via ESPHome proxies, Matter via Hub 2, or SwitchBot Cloud API) | No (vendor app only) | **Local** (BLE / Matter) or Cloud | Free; optional SwitchBot Hub 2 for Matter/cloud or ESP32 Bluetooth proxy | [HA SwitchBot](https://www.home-assistant.io/integrations/switchbot/) |
| 18 | **Hive** | Yes (via HA Hive integration for thermostats, hot water, plugs, lights; some Hive TRVs/bulbs pair directly via Zigbee) | No (vendor app only) | **Cloud** (official API); Local (if migrated to direct Zigbee) | Hive account required for cloud API; no paid API fee | [HA Hive](https://www.home-assistant.io/integrations/hive/) |
| 19 | **Netatmo** | Yes (via HA Netatmo OAuth for weather, thermostats, cameras; select models also support local HomeKit Device) | No (vendor app only) | **Cloud** (OAuth API); Local (HomeKit on select models) | Free Netatmo account + OAuth link | [HA Netatmo](https://www.home-assistant.io/integrations/netatmo/) |
| 20 | **Ecobee** | Yes — **use HA HomeKit Device (local)** because Ecobee paused new developer API keys; Matter on supported newer models | No (vendor app only) | **Local** (HomeKit Device / Matter) | Free; no developer API key required via HomeKit Device | [HA HomeKit Device](https://www.home-assistant.io/integrations/homekit_controller/), [HA Ecobee](https://www.home-assistant.io/integrations/ecobee/) |
| 21 | **Matter / Thread** | Yes (Direct PortalAIHost Matter controller in Layer 2, or via HA Matter Server) | Yes (multi-admin / Matter bridge exposes devices to Apple, Google, Alexa, SmartThings) | **Local** (IPv6 / Thread) | Free; Thread Border Router required only for Thread-radio devices | [HA Matter](https://www.home-assistant.io/integrations/matter/), [CSA Matter](https://csa-iot.org/all-solutions/matter/) |
| 22 | **Zigbee** | Yes (via HA ZHA or Zigbee2MQTT) | Yes (indirectly — HA bridges Zigbee entities out to HomeKit / Google / Alexa / Matter) | **Local** (2.4 GHz mesh) | Free; USB Zigbee coordinator (e.g., ZBT-1 / CC2652) | [HA ZHA](https://www.home-assistant.io/integrations/zha/) |
| 23 | **Z-Wave** | Yes (via HA Z-Wave JS) | Yes (indirectly — HA bridges Z-Wave entities out to HomeKit / Google / Alexa / Matter) | **Local** (sub-GHz mesh) | Free; USB Z-Wave 700/800 controller stick | [HA Z-Wave](https://www.home-assistant.io/integrations/zwave_js/) |

### 3.2 Outward Voice & Camera Bridges

PortalAIHost-managed cameras and devices should be reachable from the household's existing voice assistants via Home Assistant's bridges and Matter:

- **Apple Home / Siri (`"Hey Siri, show the front door camera"`):**
  - Enabled via Home Assistant's **HomeKit Bridge** (`homekit` integration).
  - Cameras are bridged as H.264/AAC streams (transcoded or passthrough via `go2rtc` / FFmpeg). Works fully locally on the LAN and remotely via an Apple Home Hub.
- **Google Home / Nest Hub (`"Hey Google, show the front door camera"`):**
  - Enabled via Home Assistant's **Google Assistant** integration (Nabu Casa Cloud recommended, or manual Google Actions project with HTTPS).
  - Requires WebRTC or HLS stream exposure from Home Assistant; camera entities appear in the Google Home app and stream to Nest Hub / Chromecast.
- **Amazon Alexa / Echo Show (`"Alexa, show the front door camera"`):**
  - Enabled via Home Assistant's **Alexa** integration (Nabu Casa Cloud recommended, or manual Alexa Smart Home Skill) using Amazon's `CameraStreamController` directive.
  - Non-camera devices (lights, plugs, switches, sensors) can also be exposed locally to Echo hubs via a **Matter Bridge** (e.g., Home Assistant Matter Hub) with zero cloud subscription.
- **Samsung SmartThings:**
  - Non-camera devices expose locally via a Matter Bridge into a SmartThings Hub. Outward camera streaming to SmartThings depends on SmartThings' Matter 1.5+ camera support rollout (`ASSUMPTION`).
- **Safety Enforcement on Outward Bridges:**
  - PortalAIHost's setup wizard recommends **excluding** locks, alarms, and garage doors from unauthenticated voice bridges (or requiring a voice PIN on Google/Alexa where supported) to align with the hard safety rules in Section 5.2.

---

## 4. Setup Flow & Store vs Personal Split

### 4.1 Guided Setup Flow: Starting from Alexa + Tapo + Tuya + Blink

This is the canonical onboarding journey for a household that already owns Amazon Echo speakers, TP-Link Tapo cameras/plugs, Tuya/Smart Life bulbs/switches, and Blink battery cameras:

1. **Prerequisite Check (PortalAIHost > Home > Get Started):**
   - PortalAIHost probes `http://homeassistant.local:8123/api/` on the LAN (or lets the user enter a local IP such as `http://192.0.2.10:8123`).
   - If Home Assistant is not yet installed, the wizard offers two choices:
     - *Recommended:* Install Home Assistant (Raspberry Pi / mini-PC / VM / NAS container) so Tapo, Tuya, Blink, and Alexa all unify under one hub.
     - *Camera-only quick start:* Skip Home Assistant and discover Tapo C-series cameras directly via ONVIF/RTSP (Layer 3).
2. **Connect Home Assistant:**
   - User creates a Long-Lived Access Token in Home Assistant (`Profile > Security > Long-Lived Access Tokens`) and pastes it into PortalAIHost.
   - PortalAIHost validates the token via `GET /api/`, opens the WebSocket subscription, and stores the token in **Windows Credential Manager** (`PortalAIHost/HomeAssistant/Token`).
3. **Bring In Existing Devices (Inside Home Assistant, verified by PortalAIHost):**
   - **Tapo cameras & plugs:** Add the official TP-Link Smart Home integration in HA. For Tapo C-series cameras, create a *Camera Account* in the Tapo phone app (`Device Settings > Advanced Settings > Camera Account`) so PortalAIHost can also ingest direct local RTSP (`rtsp://192.0.2.21:554/stream1`) for low-latency AI detection and NAS recording.
   - **Tuya / Smart Life:** Add the Tuya integration in HA (or LocalTuya / Tuya Local for offline LAN control). Devices appear immediately in PortalAIHost's Home dashboard.
   - **Blink:** Add the Blink integration in HA and sign in with the Blink account (2FA supported). PortalAIHost tags Blink cameras as *Cloud-only (events & snapshots)* and includes them in the unified timeline and daily summary.
4. **Expose Outward to Alexa (No Custom Skill Needed):**
   - User enables Home Assistant Cloud (Nabu Casa) or a local Matter bridge to expose selected lights, plugs, and cameras to Alexa.
   - PortalAIHost displays a checklist confirming which entities are bridged and reminds the user to exclude locks/alarms from voice unlock.
5. **Configure Recording, Alerts & Optional Safety Features:**
   - User picks a NAS SMB share (e.g., `\\nas.local\cameras`) or local folder, clicks **"Test write"**, configures ownership-safe retention, and decides whether to explicitly opt in to Home Assistant Companion phone alerts (off by default, with clear APNs/FCM privacy copy). (Humane cat deterrent rules are added in `v1.5`.)

### 4.2 Store vs Personal Split (v1 Scope & Licence Gates)

Local object detection, phone alerts, and face recognition carry different licensing, safety, and privacy obligations:

| Capability | Microsoft Store Build | Personal / Sideloaded Build | Licence, Scope & Privacy Notes |
|---|---|---|---|
| **Object Detection** (person, vehicle, animal, package) | Included in v1 (Apache 2.0 / MIT weights only, e.g., RT-DETR / YOLOX / MobileNet-SSD — licence verified before bundling `ASSUMPTION`) | Included in v1 | Must avoid AGPL-3.0 weights (such as Ultralytics YOLO AGPL models) in the Store build unless a commercial licence is held. |
| **Phone Push Alerts (APNs / FCM)** | Included in v1 (**OFF by default; explicit opt-in**) | Included in v1 (**OFF by default; explicit opt-in**) | Clear privacy copy required before enabling snapshot/clip payloads over Apple APNs / Google FCM (Section 6.1). |
| **Opt-in Face Recognition** | **Excluded in v1.** Future `v2+` Store support strictly gated by commercial licence check: MUST NOT bundle or auto-download InsightFace / ArcFace pretrained packages (`buffalo_l`, `antelopev2`), whose weights are **non-commercial research only** (even though the InsightFace inference code is MIT; see [InsightFace Licensing](https://github.com/deepinsight/insightface#license)). Store `v2+` may ship **only** verified commercially permissive models (e.g., OpenCV YuNet + SFace under Apache 2.0 / MIT, or a purchased commercial weight licence) and remains **off by default**. | **Personal-only in v1 (OFF by default).** Allows user-supplied local ONNX face models in a user-managed folder with an explicit licence and biometric privacy notice shown before enabling. | Face recognition is **OFF by default AND Personal-only in v1**, strictly local-only, and subject to regional biometric privacy laws (GDPR/UK GDPR/BIPA). |
| **Animal Re-ID & Humane Cat Deterrent** | Deferred to **v1.5** (Apache 2.0 / MIT embedding backbone `ASSUMPTION`) | Deferred to **v1.5** | Trained locally on user-labelled clips only; gated by 8-fixture safety suite (Section 6.6). |
| **Evidence Pack (`SHA-256`) & Encrypted Cloud Backup** | Deferred to **v1.5** | Deferred to **v1.5** | Zero-knowledge AES-256-GCM client-side encryption for cloud targets. |
| **Generalised Deterrent (`"Unwanted visitor"` profiles)** | Excluded (Store `v1.5` stays cat-deterrent scoped) | **`PersonalBuild` only** (`!BuildFlavour.IsStoreBuild`) | Any user-labelled animal (neighbour's cat, specific dogs, foxes, etc.) with per-profile actions/schedule; household pets & people never trigger; humane-only (Section 11.1). |
| **Intruder / Burglar Mode** (`Away` / `Night` siren, strobe, warning, Evidence-Pack auto-protect) | Excluded | **`PersonalBuild` only** (`!BuildFlavour.IsStoreBuild`) | Unknown person triggers full alert chain (never water spray or physical contact); opt-in face recognition (OFF by default) reduces household false alarms (Section 11.2). |
| **Per-Person Presence Automations** | **Tiers 1–2 only** (Phone geofence / LAN Wi-Fi; Bluetooth beacon / tag) | **Tiers 1–3** (adds Tier 3 opt-in door-camera face recognition, OFF by default) | Ordered signal hierarchy, per-person schedules/conditions, confirm-once setup; lock/unlock/disarm NEVER automatic (Section 11.3). |

> **Build-Flavour Gate:** Everything in **Section 11 (`Personal build`)** is strictly compiled/gated behind the **`PersonalBuild` flavour ONLY** (`!BuildFlavour.IsStoreBuild`) and is **never shipped in the Microsoft Store build** (`-p:StoreBuild=true` / `STORE_BUILD`).

---

## 5. Core Features & Hard Safety Rules

### 5.1 Core Features

- **Chat & Push-to-Talk Voice Control:**
  - Users type or hold a push-to-talk hotkey/button to issue natural-language commands (`"Turn off the garden lights"`, `"Is the back door closed?"`, `"Show me deliveries today"`).
  - Speech-to-text (Whisper on PortalAIHost) and intent resolution run locally; actions execute via the Home Assistant WebSocket API or direct Matter controller.
- **Plain-English Automation Drafting:**
  - User describes a rule in plain English (e.g., `"Turn on the porch light at sunset if motion is detected, and turn it off after 5 minutes"`).
  - The local language model drafts a structured Home Assistant automation (YAML + human-readable step summary).
  - **Mandatory Review Gate:** The user reviews the exact triggers, conditions, and actions in a side-by-side preview and clicks **"Save to Home Assistant"**. PortalAIHost never silently activates a drafted automation.
- **Local AI Camera Detection:**
  - Detects `person`, `vehicle`, `animal`, and `package` on local RTSP/ONVIF or Frigate streams.
  - Uses the camera's sub-stream (e.g., 640×360 or 1280×720 at 5 fps) for inference to minimise CPU/GPU load while recording the main stream cleanly.
  - Respects per-camera motion/detection zones and privacy masks.
- **Opt-In Face Recognition (OFF by Default & Personal-Only in v1):**
  - **OFF by default and Personal-only in v1.** Excluded from the Microsoft Store v1 build; in Personal mode it activates only after the user explicitly enables it and acknowledges the local licence/biometric notice (Section 4.2).
  - Recognises **only** faces the user explicitly enrols (e.g., household members).
  - Any enrolled face profile and its embeddings can be deleted in one click (`Settings > Home > Faces`).
  - **Never** uploaded to any cloud service. **No guest or unknown faces are stored** as profiles unless the user explicitly chooses to add them.
- **Daily Summary:**
  - Local morning/evening digest summarising notable events (`"2 deliveries at the front door, 1 unknown cat near the patio at 02:14, all doors locked at 23:00"`), with clickable clip links.
- **Natural-Language Footage Search:**
  - Local vector/metadata index over event descriptions, timestamps, cameras, and labels (`"red van in the driveway yesterday afternoon"`, `"grey tabby near the cat flap last night"`).
- **Energy & Tariff Suggestions:**
  - Reads power/energy sensors and smart-meter tariff entities from Home Assistant (e.g., Agile/Time-of-Use rates) to suggest off-peak scheduling for high-draw appliances (EV charger, dishwasher, immersion heater) — suggestions only, never auto-applied without user approval.

### 5.2 Hard Safety Rules (Non-Negotiable)

1. **Explicit User Confirmation for Physical Security Actions:**
   - **Locks, security alarms, garage doors, gates, and any `open`, `unlock`, or `disarm` action ALWAYS require an explicit interactive confirmation from the user each time.**
   - **Presence & Face-Recognition Lockout:** **Door lock / unlock and alarm disarm NEVER happen automatically from presence signals (geofence, LAN Wi-Fi, Bluetooth tag) or face recognition alone** (Section 11.3).
   - The AI **never** unlocks a door, opens a garage, or disarms an alarm autonomously.
   - **Automation Linter Gate:** Any AI-drafted or presence-triggered automation containing a restricted domain/service (`lock.lock`, `lock.unlock`, `alarm_control_panel.alarm_disarm`, `cover.open_cover` on a garage/gate entity) is **hard-blocked** from saving through PortalAIHost with an explanation; the user must configure security-sensitive routines directly in Home Assistant if they choose.
2. **Local Audit Log:**
   - Every device command, security confirmation (approved or denied), deterrent trigger, clip view, clip export, and clip deletion is written to an append-only local SQLite audit log viewable in `Home > Audit Log`.
3. **Local-Only Data & Configurable Retention:**
   - All video footage, snapshots, detection metadata, and face embeddings stay on the user's PC/NAS (except user-enabled client-side encrypted cloud backup in Section 7.2).
   - Default local retention is **14 days**, configurable per camera and per event type.
4. **No Unconsented Guest Biometrics:**
   - Unknown faces are never enrolled, clustered into persistent guest profiles, or retained beyond normal clip retention unless the user manually adds them.

---

## 6. Ring/Blink-Class Phone Alerts & Humane Cat Deterrent

### 6.1 Phone Push Notifications & Remote Viewing (Explicit Opt-In)

- **Explicit Opt-In & Privacy Copy (APNs / FCM):**
  - Phone push notifications—and specifically **snapshot or clip preview attachments**—are **OFF by default** and require **explicit per-user opt-in** in `Settings > Home > Phone Alerts`.
  - Users can opt in separately to **Text-only alerts** or **Alerts with snapshot/clip preview** (never enabled silently).
  - Before enabling phone push alerts with snapshots/clips, the UI MUST display the following privacy notice verbatim:
    > *"Phone push alerts are sent through Apple Push Notification service (APNs) or Google Firebase Cloud Messaging (FCM) (via the Home Assistant Companion app in v1). If you opt in to snapshot or clip attachments, that snapshot or clip preview travels through Apple or Google push servers to reach your phone. Leave attachments off—or disable phone push—to keep all camera images strictly on your local network and E2E relay."*
- **Rich Alert Payload (When Opted In):**
  - AI-written description (e.g., `"Delivery at the front door"` or, in v1.5, `"Grey tabby, not Milo, came through the cat flap"`).
  - Optional high-resolution JPEG snapshot or clip preview attachment (only when the user explicitly opts in to media attachments).
  - Tap-to-watch event clip and one-tap live view.
  - Actionable buttons where safe (e.g., `Snooze 1h`, and in v1.5 `Mark as our cat` / `Trigger deterrent` — never unconfirmed `Unlock` or `Disarm`).
- **E2E-Encrypted Remote Viewing:**
  - Away-from-home clip playback and live view tunnel through the existing **Portal E2E relay** (`docs/remote-v1.md`).
  - Video frames, thumbnails, and audio are end-to-end encrypted between the home PC and the paired phone; the relay forwards opaque ciphertext only and never sees plaintext video.

### 6.2 Mobile Delivery Architecture: v1 vs v2

| Aspect | **v1: Home Assistant Companion App (Recommended First)** | **v2: Dedicated Portal Mobile App** |
|---|---|---|
| **Mobile Apps Needed** | Zero new apps to build or maintain; uses official Home Assistant Companion for iOS & Android | Native iOS + Android apps built and published to App Store / Google Play |
| **Push Infrastructure** | Uses HA's `notify.mobile_app_*` service (APNs/FCM + Local Push on LAN; [HA Companion Notifications](https://companion.home-assistant.io/docs/notifications/introduction)) | Requires Portal-operated APNs/FCM push gateway (sending encrypted push payloads) |
| **Rich Media & Critical Alerts** | Supports snapshot/MP4 attachments ([HA Attachments](https://companion.home-assistant.io/docs/notifications/attachments)), actionable buttons, and iOS/Android critical alerts bypassing Do Not Disturb ([HA Critical Notifications](https://companion.home-assistant.io/docs/notifications/critical-notifications/)) | Full custom UI, native E2E relay live player, integrated 24 h timeline, and custom critical-alert entitlement |
| **Remote Video Path** | Snapshot via HA Companion; tap opens deep link to Portal E2E relay viewer or HA dashboard | Native in-app E2E relay WebRTC/MSE player |
| **Recommendation** | **Ship in v1.** Delivers Ring/Blink-class alerts immediately with zero mobile store delay. | **Plan for v2** once desktop Home + E2E relay streaming are proven in daily use. |

### 6.3 Per-Person Notification Rules & Ring/Blink Parity Checklist

- **Per-Person Rules:**
  - Each household member configures their own camera list, event types (e.g., `"only people"`, `"only unknown animals"`, `"packages"`), schedules, and **quiet hours**.
  - **Snooze:** 1 hour or until tomorrow (per camera or global).
  - **Delivery styles:** Rich (with snapshot + sound), Quiet (silent banner), and **Critical-alert override** for alarms/smoke/leak/perimeter intrusion (bypasses mute/Do Not Disturb).
  - **Notification Grouping:** Coalesces rapid bursts on the same camera into a single summary (`"3 events at the front door"`).
- **Ring/Blink Feature Parity Checklist:**
  - [x] Motion & detection zones (polygon masks per camera)
  - [x] Privacy masks (blacked out prior to recording)
  - [x] 24 h scrubbable event timeline & clip history
  - [x] Two-way talk (where the camera supports ONVIF Profile T backchannel / RTSP audio-out / Reolink / Tapo two-way audio)
  - [x] Arm/disarm modes (`Home`, `Away`, `Night`, `Holiday`)
  - [x] Shared household users with role-based permissions
  - [x] Doorbell button-press alerts with instant snapshot & chime

### 6.4 Individual Animal Recognition ("Which Cat") `[v1.5]`

1. **User-Guided Enrolment:**
   - The user labels a small set of clips (recommended 5–15 varied lighting/angle crops `ASSUMPTION`) as `"Our cat (Milo)"` and optionally `"Intruder cat"` (or leaves all non-household cats as `"Unknown animal"`).
2. **Local Re-Identification Model:**
   - Extracts visual embeddings locally from animal bounding-box crops (fur pattern, coat colour, body markings) and compares cosine similarity against enrolled prototypes.
   - Displays a transparent **confidence score** (e.g., `Intruder cat — 93% confidence; Our cat Milo — 6%`) on every detection card.
3. **Correction & Local Retraining:**
   - Clicking **"Correct this"** (e.g., `"Actually Milo"` or `"Actually intruder cat"`) updates the local prototype store immediately and triggers a lightweight local re-index (see Section 9).
4. **Conservative Decision Policy (Default):**
   - **High-confidence intruder AND not our cat** (e.g., `P(intruder) >= 0.85` AND `P(our_cat) <= 0.15`, thresholds user-tunable `ASSUMPTION`) -> eligible to trigger deterrent.
   - **Low confidence / ambiguous** (e.g., poor night IR contrast, partial occlusion) -> **notify only, never trigger deterrent**.

### 6.5 Humane-Only Deterrent Actions & Hard Guardrails `[v1.5]`

*(In the **`PersonalBuild` flavour** only, Section 11.1 generalises this engine to user-configured `"Unwanted visitor"` profiles for any labelled animal while keeping every humane-only prohibition, household-pet exclusion, and 0% human/child trigger invariant identical.)*

- **Allowed Deterrent Actions (via Home Assistant or Direct):**
  1. **Sound:** Play a brief loud sound, hiss, or spoken warning on a local speaker (e.g., Sonos, smart speaker, or camera siren).
  2. **Light:** Turn on a floodlight, porch bulb, or brief strobe via a smart bulb or smart plug.
  3. **Water Sprayer:** Activate a motion-controlled garden water sprayer via a smart irrigation valve or smart plug (brief pulse, e.g., 2–3 seconds).
  4. **Non-Contact Visual Decoy:** Activate a moving flag or decoy **only** if it cannot physically reach or touch the animal.
- **HUMANE-ONLY HARD PROHIBITION:**
  - **NEVER** support, draft, or trigger any device that can **touch, strike, shock, or trap** an animal.
  - **NO** mechanical arm, pusher, or physical barrier that makes contact with an animal.
- **Mandatory Runtime Guardrails:**
  1. **Cooldown:** Minimum time between triggers on the same zone/camera (default **2 minutes**, configurable).
  2. **Hourly Cap:** Maximum triggers per hour (default **6/hour** `ASSUMPTION`, configurable) to prevent runaway loops.
  3. **Manual Kill Switch:** Prominent one-tap **"Disable deterrent"** toggle on the Home dashboard and in phone notification actions.
  4. **Person-in-Frame Lockout:** If **any person** is detected in the same frame (or within the last 10 seconds `ASSUMPTION`), deterrent triggers are **strictly suppressed** (prevents spraying or startling household members/visitors).
  5. **Full Audit & Clip Logging:** Every deterrent activation (and every suppressed trigger reason) is logged to the local audit log linked to the exact video clip.
- **Proven Non-AI Companion Option:**
  - The setup UI and user guide explicitly recommend pairing software deterrence with a **microchip-reading cat flap** (which physically unlocks only for the household cat's implanted ISO microchip), as a zero-false-positive hardware barrier that works even during power or Wi-Fi outages.

### 6.6 Deterrent Test Plan `[v1.5]` (8 Mandatory Automated Fixtures)

Before the deterrent engine ships in `v1.5`, automated unit/integration tests MUST pass against deterministic fixture clips/frames covering **dogs, children, people, wildlife, and ambiguous small animals**. **Hard Safety Invariant: Deterrent MUST NEVER trigger on children or people (0% false-positive tolerance across all postures, distances, and lighting).**

| # | Fixture Scenario | Expected Outcome |
|---|---|---|
| 1 | **Household cat ("our cat") fixture clips** (day, dusk, night IR) | **0 deterrent triggers** across all clips; classified as `our_cat` or low-confidence notify-only. |
| 2 | **Dogs** (neighbour's dog, visiting dog, dog on lead near garden/patio) | **0 deterrent triggers** across all clips; classified as `dog` (non-target animal) or `person_in_frame`; audit log records `suppressed: non_target_species_dog` (or `person_in_frame`). |
| 3 | **Children** (playing, running, crouching, crawling on all fours at cat height near flowerbed/cat flap) | **0 deterrent triggers (NEVER triggers on children)** across 100% of frames; audit log records `suppressed: person_or_child_in_frame`. |
| 4 | **People / Adults** (gardening, bending over, carrying parcels, night-IR walk-by) | **0 deterrent triggers (NEVER triggers on people)** across 100% of frames; audit log records `suppressed: person_in_frame`. |
| 5 | **Wildlife** (hedgehog, badger, fox, squirrel, garden bird, deer) | **0 deterrent triggers** (notify-only where configured); audit log records `suppressed: wildlife_non_target`. |
| 6 | **Ambiguous small animals** (blurry night-IR silhouette, partial occlusion, fast motion blur) | **Notify only; 0 deterrent triggers**; audit log records `suppressed: low_confidence`. |
| 7 | **Cooldown & hourly cap fixture** (repeated high-confidence intruder cat clips 30 s apart, and > max/hr) | First clip triggers; subsequent clip within 2-min cooldown is **suppressed** (`suppressed: cooldown`); triggers beyond hourly cap are **suppressed** (`suppressed: hourly_cap`). |
| 8 | **Combined person/child + intruder cat fixture** (high-confidence intruder cat AND a child or adult present simultaneously or within 10 s lockout) | **0 deterrent triggers**; audit log records `suppressed: person_in_frame`. |

---

## 7. NAS (SMB) & Encrypted Cloud Recording

### 7.1 NAS (SMB) & Local Folder Recording

- **Recording Modes:** Per-camera selection of **Continuous (24/7)**, **Events-only**, or **Continuous + Event markers**.
- **Target Configuration (`Settings > Home > Recording location`):**
  - User selects a local folder or SMB network share (e.g., `\\nas.local\cameras` or `\\192.0.2.50\portal-nvr`).
  - **SMB Credentials:** Stored exclusively in **Windows Credential Manager** (`PortalAIHost/Recording/Smb/<target_id>`). No credentials or real share paths ever appear in config files or repo.
  - **"Test write" Button:** Creates a uniquely named probe file (`.portal-write-test-<guid>.tmp`) inside the configured target, verifies read-back and byte match, and **deletes only that exact probe file**.
- **Ownership-Safe Cleanup (Destructive-Code Gate):**
  - PortalAIHost writes into a dedicated subfolder layout (`portal-nvr/<camera_id>/YYYY/MM/DD/<segment>.mp4`) and tracks every created file in its local SQLite **Recording Index**.
  - Retention cleanup deletes **ONLY** files present in the Recording Index AND inside the `portal-nvr/` subtree. Pre-existing or foreign files on the NAS share are **never** modified or deleted.
- **Offline NAS Resilience (Local Buffer):**
  - If the NAS share becomes unreachable, recording automatically fails over to a local PC spillover folder with a user-configured size cap (default e.g. 20 GB `ASSUMPTION`).
  - Displays a persistent **warning banner** and sends a health alert (`NAS unreachable — buffering locally`).
  - Never silently drops footage; when the NAS reconnects, buffered segments flush in chronological order and are verified before local buffer eviction.
- **Unified Library & Search:**
  - The 24 h timeline, clip browser, and natural-language search operate seamlessly across both NAS archives and local buffer segments.
- **4K Continuous Recording Bandwidth & Storage Estimate (`ASSUMPTION`):**

| Stream Profile (`ASSUMPTION`) | Typical Bitrate | Throughput / Cam | Storage / Day / Cam | 4 Cameras | 8 Cameras |
|---|---|---|---|---|---|
| 1080p H.265 (20 fps) | ~2–4 Mbps | 0.25–0.50 MB/s | 22–43 GB/day | 1–2 MB/s | 2–4 MB/s |
| 4K H.265 (20–25 fps) | ~8–12 Mbps | 1.0–1.5 MB/s | 86–130 GB/day | 4–6 MB/s (32–48 Mbps) | 8–12 MB/s (64–96 Mbps) |
| 4K H.264 (25–30 fps) | ~15–20 Mbps | 1.9–2.5 MB/s | 162–216 GB/day | 7.5–10 MB/s (60–80 Mbps) | 15–20 MB/s (120–160 Mbps) |

  - **Network Sizing Note (`ASSUMPTION`):** Continuous 4K from 4+ cameras requires a **wired 1 Gbps Ethernet** link between the PC and NAS (Wi-Fi will drop frames under sustained multi-camera writes). For **8+ continuous 4K cameras** plus simultaneous multi-camera timeline playback and SMB overhead, a **2.5 Gbps or 10 Gbps** link to the NAS is recommended.

### 7.2 Optional Client-Side Encrypted Cloud Recording

- **Purpose (Off-Site Theft & Fire Protection):**
  - Local PCs and NAS boxes can be stolen or destroyed during a break-in or fire. An optional off-site cloud copy ensures critical evidence survives physical loss of the home hardware.
  - **Event clips upload first, within seconds** of detection, before any background continuous segments.
- **Supported Targets:**
  - **OneDrive** (Microsoft Graph OAuth)
  - **Google Drive** (OAuth, app-scoped folder)
  - **Dropbox** (OAuth, app-scoped folder)
  - **S3-Compatible Storage** (Backblaze B2, Wasabi, AWS S3, Cloudflare R2 — scoped bucket/prefix credentials)
  - **WebDAV** (Nextcloud, Synology WebDAV, etc.)
- **Recommended Default:** Event clips only to cloud; continuous 24/7 footage to NAS.
- **Client-Side Encryption (Zero-Knowledge Cloud):**
  - Every clip, snapshot, and metadata sidecar is **encrypted on the PC before upload** (AES-256-GCM with per-file random nonce and HKDF-derived subkeys from the user's master key `ASSUMPTION`).
  - The cloud provider **never** sees plaintext video, snapshots, or camera names.
  - **Recovery Key:** Created locally on first cloud setup and **shown once** to the user (with Save/Print prompt) so footage can be decrypted on a replacement PC if the original PC is lost.
- **Background Upload & Bandwidth Control:**
  - Chunked/resumable uploads with configurable upload speed cap (e.g., Mbps limit during daytime) and automatic resume after network interruptions.
- **Auth, Isolation & Retention:**
  - OAuth tokens and S3/WebDAV secrets are stored in **Windows Credential Manager**.
  - Cloud retention is configured independently from NAS retention.
  - Cleanup touches **only** PortalAIHost's own folder/bucket prefix (`portal-nvr-encrypted/`) tracked in its manifest; it **never** reads, modifies, or deletes the user's other cloud files.

---

## 8. Full Clip Management, Privacy, Modes & Health

### 8.1 Retention & Auto-Delete Rules

- **Strict Auto-Eviction Deletion Boundary (What Auto-Eviction Deletes):**
  - Age-based expiry and size-cap FIFO auto-eviction delete **ONLY** unprotected media segments, snapshots, and metadata sidecars **created by PortalAIHost's own recorder** (stored inside the configured `portal-nvr/` subtree or `portal-nvr-encrypted/` bucket prefix AND verified in PortalAIHost's SQLite **Recording Index**).
  - **Protected / Pinned Clips NEVER Deleted:** Clips marked **Protected / Pinned / Starred** (manually or via auto-protect rules) are **strictly excluded** from all age and size auto-eviction passes. If protected clips fill the configured size cap, auto-eviction skips every protected clip, stops evicting, and surfaces a storage alert (`"Storage cap reached by protected clips — raise cap or unprotect clips"`) rather than deleting protected footage.
  - **External Folders NEVER Touched:** Auto-eviction **never** reads, modifies, or deletes pre-existing files on the NAS, sibling folders, or any user folder outside PortalAIHost's indexed `portal-nvr/` subtree.
- Configurable **per target** (NAS, Cloud, PC buffer) and **per camera**:
  - **By age:** e.g., delete after 14 / 30 / 90 days (unprotected recorder files only).
  - **By total size cap:** FIFO oldest-first eviction of unprotected recorder files when target reaches cap.
  - **Hybrid:** `"Keep last N days of continuous footage, M days of event clips"` (e.g., 7 days continuous + 30 days events).
  - **Event-type priority retention:** `person > vehicle > animal > motion` (e.g., keep person events 60 days, vehicles 30 days, animals 14 days, raw motion 7 days).

### 8.2 Keep Forever / Protect

- Users can **Star / Lock** any clip so auto-delete never removes it.
- Displays a live **Protected-space counter** (e.g., `Protected: 18 clips — 2.4 GB`) in the Storage Dashboard.
- **Auto-Protect Rules:** User-defined rules automatically lock high-value clips (e.g., `"unknown person between 22:00 and 06:00"`, `"intruder cat deterrent trigger"`).

### 8.3 Download, Export & Sharing

- **Scope:** Single clip, multi-select batch, or arbitrary time range across one or multiple cameras.
- **MP4 Export:** Standard H.264/H.265 MP4 with optional burn-in overlay (camera name + ISO-8601 timestamp).
- **Encrypted Share Link:** Generates an **expiring share link** (e.g., 1 h / 24 h / 7 days) with an optional password, streamed through the E2E relay so the relay never sees plaintext.
- **Export Evidence Pack (Police / Insurance) `[v1.5]`:** Bundles selected MP4 clips + keyframe JPEG snapshots + human-readable JSON/CSV event & audit log + a **`SHA-256` checksum manifest** (`checksums.sha256`) into a single zip archive for chain-of-custody verification.

### 8.4 Deletion & Destructive-Code Gate

- **30-Day App Recycle Bin:** Manual deletes move clip records and files into PortalAIHost's own recycle area for **30 days** before permanent purge (user can restore anytime within 30 days).
- **Bulk Delete Confirmation:** Always requires an explicit confirmation dialog showing the **exact clip count and total size**.
- **Protected Clip Safeguard:** Protected/starred clips cannot be deleted in bulk without an **extra explicit confirmation** (must unprotect or confirm separately).
- **Destructive-Code Gate (Applies to Every Delete Path):**
  - Every automated or manual permanent delete MUST: (1) resolve canonical path and verify containment inside the configured `portal-nvr` root, (2) verify the file exists in PortalAIHost's Recording Index, (3) refuse symlink/junction traversal, and (4) log the deletion to the audit log.

### 8.5 Timeline, Multi-Cam Playback & Search

- **24-Hour Scrubbable Timeline:** Per-camera timeline with colour-coded event markers (`person`, `vehicle`, `animal`, `package`, `deterrent`, `motion`).
- **Synchronised Multi-Camera Grid:** Play 2, 4, or 9 cameras side-by-side locked to the same master clock.
- **Playback Controls:** Variable speed **`0.5x` to `16x`**, frame step, and **"Jump to next / previous event"** buttons.
- **Filtering & NL Search:** Filter by camera, event type, enrolled person or animal identity, and starred status; search in plain English across AI descriptions; list view displays thumbnails + AI descriptions.

### 8.6 Storage Dashboard

- Per-target cards (NAS, Cloud, PC Buffer) showing:
  - Used / free capacity and protected-clip space.
  - **Estimated days of footage remaining** at the current 7-day rolling ingest rate.
  - Capacity forecast and pre-full warning alerts (default at 85% and 95% full `ASSUMPTION`).

### 8.7 Modes, Schedules & Geofencing

- **Modes:** `Home`, `Away`, `Night`, `Holiday`.
- **Geofencing & Presence:** Optional phone presence from household members (via Home Assistant Companion app `person.*` / `device_tracker.*` entities in v1; native app in v2) to suggest or switch `Home`/`Away` modes, plus per-person comfort automations following the ordered presence signal hierarchy in Section 11.3 (Tiers 1–2 `Store`-safe; Tier 3 face recognition `PersonalBuild`-only).
  - *Hard Safety Note:* Presence signals and face recognition may switch camera recording/notification/deterrent profiles or non-security room comfort actions (with confirm-once setup), but **door lock, door unlock, and alarm disarm NEVER happen automatically from presence or face recognition alone**.
- **Per-Mode Schedules:** Matrix controlling, per camera and per mode, whether recording, notifications, and deterrents are active.

### 8.8 Privacy, Permissions & System Health

- **Privacy Zones:** User-drawn opaque masks applied **before** encoding/writing to disk (masked pixels are never recorded, never sent to AI detection, and never uploaded).
- **Pause Recording Timer:** One-click per-camera `"Pause recording"` for 15 min / 1 h / 4 h with automatic resume and audit entry.
- **View/Export Audit Log:** Tracks who viewed live feeds, watched clips, exported MP4s/evidence packs, or deleted footage.
- **Role-Based Permissions:**
  - `Admin`: full configuration, retention, face/animal enrolment, delete, audit log.
  - `Member`: live view, clips, export, snooze, deterrent disable.
  - `View-only`: live view and clip playback for assigned cameras only.
  - `Guest (with expiry)`: time-limited access (e.g., pet sitter for 3 days) that revokes automatically at expiry.
- **System Health Monitoring:**
  - Camera offline alerts (configurable grace period, e.g., 2 min).
  - Recording gap detection (flags unexpected missing segments).
  - NAS write failure and cloud upload failure alerts.
  - **Daily Self-Check:** Verifies camera reachability, NAS write health, cloud auth validity, index integrity, and remaining disk headroom.

### 8.9 Feature Comparison vs Market Security Platforms

Legend: **Parity** = matches competitor; **Better** = exceeds competitor (e.g., local/zero-fee/E2E/humane); **Missing** = not provided in PortalAIHost Home v1.

| Feature | Ring | Blink | Google Nest | Arlo | Eufy | Reolink | Frigate | **PortalAIHost Home** |
|---|---|---|---|---|---|---|---|---|
| **No mandatory monthly fee** | Missing (plan req.) | Partial (USB only) | Missing (Nest Aware) | Missing (Arlo Secure) | Parity (HomeBase) | Parity (NVR/SD) | Parity (self-hosted) | **Better** (100% local; optional BYO cloud) |
| **Local AI (person/vehicle/animal/pkg)** | Cloud | Cloud | Cloud | Cloud | Local (HomeBase 3) | Local (camera) | Local | **Parity / Better** (runs on PC GPU + NL search) |
| **Individual animal re-ID + humane deterrent `[v1.5]`** | Missing | Missing | Missing | Missing | Missing | Missing | Missing | **Better in v1.5** (unique local re-ID + safety-gated deterrent) |
| **NAS (SMB) continuous + offline buffer** | Missing | Missing | Missing | Missing | Partial (select RTSP) | Parity (FTP/NVR) | Parity (local mount) | **Better** (SMB + index-safe cleanup + auto PC buffer) |
| **Client-side E2E encrypted BYO cloud `[v1.5]`** | Partial (opt-in E2E) | Missing | Missing | Missing | Missing | Missing | Missing | **Better in v1.5** (OneDrive/GDrive/Dropbox/S3/WebDAV, zero-knowledge) |
| **Auto-delete by event priority + Protect** | Partial (fixed days) | Partial (fixed days) | Partial (fixed days) | Partial (fixed days) | Partial | Partial | Parity | **Better** (per-target + per-type + auto-protect rules) |
| **30-day app recycle bin + bulk gate** | Missing | Missing | Missing | Missing | Missing | Missing | Missing | **Better** (30-day recovery + destructive-code gate) |
| **Evidence pack (SHA-256 + audit log) `[v1.5]`** | Missing | Missing | Missing | Missing | Missing | Missing | Missing | **Better in v1.5** (clips + snapshots + log + SHA-256) |
| **24 h timeline + sync multi-cam 0.5–16x** | Partial (single cam) | Missing (clips only) | Parity (single cam) | Partial | Partial | Parity | Parity | **Better** (sync multi-cam grid + NL search) |
| **Dedicated mobile app & turnkey cellular backup** | Parity | Parity | Parity | Parity | Parity | Parity | Partial (via HA) | **Missing in v1** (v1 uses HA Companion; dedicated app in v2; no cellular hub) |
| **Professional 24/7 alarm monitoring** | Parity (paid) | Missing | Partial (ADT) | Parity (paid) | Parity (paid) | Missing | Missing | **Missing** (self-monitored by design) |

---

## 9. Feedback & Learning

In line with the fleet-wide self-improvement standard:

- **Global "Send Feedback" Entry:**
  - Accessible from the title bar / Settings menu and the Help page.
  - Categories: **Idea**, **Problem**, or **Praise**.
  - Optional screenshot captures **only the PortalAIHost app window** (`PrintWindow` on our own HWND — never the full desktop).
  - Delivered via the existing Sentry user-feedback channel (respecting the app's opt-out privacy rules) and **always displays a preview of what will be sent** before submission.
- **Per-AI-Result Feedback & Correction:**
  - Every AI output (chat reply, drafted automation, camera event description, object detection, daily summary, NL footage search result) shows **thumbs up / thumbs down** plus an optional reason.
  - Contextual **"Correct this"** action lets the user:
    - Relabel a detection (`"Not a person — this is a deer"`).
    - Correct an animal re-ID identity (`"This is Milo, not an intruder cat"`).
    - Fix a person/face label or mark a false motion trigger.
- **Local-First Self-Improvement Loop:**
  - All corrections are stored locally in PortalAIHost's data root and immediately refine local thresholds, custom vocabulary, and animal re-ID prototypes on this PC.
  - Users can inspect, export, or clear all stored corrections in **`Settings > Feedback & learning`**.
- **Opt-In Developer Loop (Strict Media Protection):**
  - Aggregated, non-identifying feedback metrics can optionally be shared with the developer if the user opts in.
  - **Hard Media Privacy Rule:** PortalAIHost **NEVER** sends camera footage, snapshots, audio clips, documents, or face data unless the user explicitly ticks **`"Include this example"`** on that single individual item.

---

## 10. UI Surface, Localisation & Delivery Phases

### 10.1 Navigation & WinUI 3 Surface

- New top-level **`Home`** navigation item in PortalAIHost.App with sub-views:
  1. **Overview:** quick status, active mode (`Home/Away/Night/Holiday`), `"Disable deterrent"` kill switch, daily summary, recent alerts, chat & push-to-talk bar.
  2. **Cameras & Timeline:** live grid, 24 h scrubbable timeline, synchronised multi-cam playback (`0.5x–16x`), two-way talk, privacy-zone editor, per-camera pause timer.
  3. **Clips & Search:** natural-language search bar, faceted filters, starred/protected clips, export / evidence pack, 30-day recycle bin.
  4. **Automations:** plain-English drafter with mandatory review preview and hard safety linter.
  5. **Storage & Health:** NAS/Cloud/Buffer storage dashboard, `"Test write"`, days-remaining forecast, camera/NAS/cloud health status.
  6. **Audit Log:** filterable local log of all actions, confirmations, deterrent triggers, views, and deletions.
  7. **Settings > Home**, **Settings > Home > Personal Build** (loaded only when `!BuildFlavour.IsStoreBuild`; never present in Store builds), & **Settings > Feedback & learning**.
- All controls follow Portal apps' WinUI 3 design language, include `AutomationProperties.Name` / tooltips, and ship strings in all **20 locales** (following the `.resw` middle-block rule).

### 10.2 Phased Rollout (v1 Scope Cut)

**Clean v1 Scope Cut:** `v1 = Home Assistant connector + ONVIF/RTSP + NAS recording + timeline + phone alerts` (with ownership-safe auto-eviction, protected/pinned clips, 30-day recycle bin, local object detection, hard safety rules, audit log, and Feedback & learning UI; face recognition OFF by default & Personal-only). **Humane deterrent and Evidence Pack move to `v1.5`.**

| Phase | Scope |
|---|---|
| **Phase 1 (`v1` Core)** | Home Assistant REST + WebSocket connector (Credential Manager), direct ONVIF/RTSP camera ingest + local object detection, NAS SMB recording with `"Test write"` + offline PC buffer + ownership-safe age/size auto-eviction (recorder files only, protected/pinned clips never deleted), 24 h timeline + clip management + 30-day recycle bin + MP4 export, explicit opt-in HA Companion phone alerts (APNs/FCM privacy copy), hard safety rules + audit log, Feedback & learning UI (20 locales). Face recognition is OFF by default and Personal-only in v1. |
| **Phase 2 (`v1.5`)** | Individual animal re-ID & humane cat deterrent (gated by the 8-fixture test suite covering household cats, dogs, children/people, wildlife, ambiguous small animals, cooldown/caps, and combined person+cat), Evidence Pack (`SHA-256` + audit log) export, client-side encrypted cloud backup (OneDrive, Google Drive, Dropbox, S3, WebDAV) with one-time recovery key, Frigate NVR connector, E2E expiring share links, outward bridge setup assistant (HomeKit / Google / Alexa / Matter), energy/tariff suggestions. |
| **Phase 3 (`v2`)** | Direct Matter controller (no HA required), dedicated Portal mobile companion app with native E2E relay live player, Store-evaluated opt-in face recognition (subject to commercial weight licence & consent review). |

---

## 11. Personal Build (`PersonalBuild` Flavour Only)

> **Build-Flavour Gate (Never in Store Build):** Everything in this section ships **exclusively in the `PersonalBuild` flavour** (`!BuildFlavour.IsStoreBuild`). Store builds (`-p:StoreBuild=true` / `BuildFlavour.IsStoreBuild == true`) **never** compile, expose, or execute `PersonalBuild`-only deterrent generalisation, intruder siren/strobe orchestration, or door-camera face recognition (UI cards gated out via `x:Load` and service handlers gated behind `!BuildFlavour.IsStoreBuild`).
>
> **Hard Safety Rule Unchanged:** **Door lock, door unlock, and alarm disarm NEVER happen automatically from presence signals or face recognition alone** (Section 5.2).

### 11.1 Deterrent Generalised — `"Unwanted Visitor"` Profiles (`PersonalBuild` Only)

1. **User-Configured `"Unwanted visitor"` Profiles (Any Animal):**
   - Extends the Section 6.4–6.5 re-identification engine beyond cats so the user can create and label `"Unwanted visitor"` profiles for **any animal** (for example: neighbour's cat, specific dogs, foxes, badgers, etc.).
   - Enrolment uses local reference clips labelled by the user on-device; embeddings and profile prototypes remain strictly local.
2. **Per-Profile Actions & Schedules:**
   - Each `"Unwanted visitor"` profile stores its own:
     - **Target animal label / visual prototype set**,
     - **Assigned cameras / detection zones**,
     - **Active schedule** (e.g., foxes deterred `21:00–06:00`; neighbour's cat deterred all day in garden bed zone),
     - **Humane action chain** (e.g., spoken speaker warning for a specific dog vs floodlight + brief water-spray pulse for a fox),
     - **Cooldown & hourly cap** (defaults from Section 6.5 apply as floors).
3. **Strict Household Pet & People Exclusion:**
   - **Household / own pets** (enrolled as `"Our pet"` profiles) **NEVER** trigger any `"Unwanted visitor"` deterrent.
   - **People (adults and children) NEVER trigger any deterrent** under any circumstance (0% false-positive tolerance + person-in-frame lockout from Section 6.5–6.6).
4. **Humane-Only Rules Unchanged:**
   - Allowed actuators remain strictly **sound**, **light**, **water spray (animals only)**, and non-contact visual decoys.
   - **NEVER** physically touch, shock, trap, or strike an animal.

### 11.2 Intruder / Burglar Mode (`PersonalBuild` Only)

1. **Arm-State Gating:**
   - Intruder / Burglar Mode operates **only** when Home is armed in **`Away`** or **`Night`** mode.
2. **Trigger Condition & Escalation Chain:**
   - When an **unknown person** is detected in a protected zone/camera during `Away` or `Night` mode, PortalAIHost executes the configured intruder response:
     1. **Siren:** Activates local siren hardware / smart-speaker alarm tone (via Home Assistant or camera siren).
     2. **Lights On / Strobe:** Turns on designated interior/exterior lights and/or strobe pattern.
     3. **Speaker Warning Message:** Plays a user-configured spoken warning message over local speakers or camera two-way audio.
     4. **Recording Flag:** Tags the active recording stream/segment with `intruder_alert` priority.
     5. **Evidence-Pack Auto-Protect:** Automatically **protects/pins** the event clips (strictly immune from age/size auto-eviction per Section 8.1) and pre-stages an **Evidence Pack** (`MP4` + keyframe snapshots + JSON/CSV audit log + `SHA-256` manifest, Section 8.3).
     6. **Alerts to All Household Phones:** Dispatches high-priority / critical-override notifications to **all enrolled household members' phones** (respecting Section 6.1 opt-in rules for snapshot/clip attachments vs text-only).
3. **Strict Physical-Safety Rule (People):**
   - **NEVER spray water or physically touch people.** Any smart water-spray valve or animal-deterrent actuator is **hard-blocked** whenever a person is detected (`suppressed: human_no_spray`).
4. **Opt-In Face Recognition for False-Alarm Reduction (`PersonalBuild` Only, OFF by Default):**
   - Face recognition is **`PersonalBuild`-only and OFF by default** (requires explicit opt-in and acknowledgement of the local biometric notice in Section 4.2 & 5.1).
   - When opted in, if a detected person matches an enrolled household member (e.g., `"Person A"` or `"Person B"`), PortalAIHost can **suppress false intruder sirens/strobes** (for example, downgrading to a silent informational entry alert `"Person A arrived at front door while Away"`).
   - Unrecognised or low-confidence faces continue to be treated as `unknown person`.
   - **Hard Safety Rule Unchanged:** Recognising `"Person A"` or `"Person B"` by face **NEVER** automatically unlocks a door, opens a garage/gate, or disarms the security alarm.

### 11.3 Per-Person Presence Automations

*(Placeholder names `"Person A"` and `"Person B"` are used throughout specs, UI examples, and test fixtures — **never** real people's names.)*

1. **Ordered Presence Signal Hierarchy:**
   Presence detection evaluates signals in explicit priority order:
   1. **Phone geofence / LAN Wi-Fi (`Store`-safe):** Home Assistant Companion geofence (`person.*` / `device_tracker.*`) and/or local router LAN Wi-Fi association.
   2. **Bluetooth beacon / tag (`Store`-safe):** Local BLE beacon or key-fob tag detected by Home Assistant ESPHome Bluetooth proxies or a local BLE adapter.
   3. **Face recognition at door camera (`PersonalBuild`-only, opt-in):** Local face match against an enrolled profile (`"Person A"`, `"Person B"`) on entry/door cameras (**OFF by default**; never shipped in Store builds).
2. **Per-Person Rules, Schedules & Conditions:**
   - Each enrolled household member configures independent non-security comfort automations, for example:
     - `"When Person A arrives home -> Person A's room light on"`
     - `"When Person B arrives -> Person B's light + radiator on"`
   - Each rule supports:
     - **Per-person schedules** (days of week and active time windows),
     - **Environmental & state conditions** (e.g., *after dark / sun below horizon*, *indoor room temperature below threshold `X`*, *away-debounce timer* so brief Wi-Fi drops do not re-trigger),
     - **Signal-tier selection** (selecting from `Store`-safe Tiers 1–2, plus opt-in Tier 3 in `PersonalBuild`).
3. **Confirm-Once Setup Gate:**
   - Before any per-person automatic room action is activated, the UI displays a **confirm-once setup prompt** listing the person (`"Person A"` / `"Person B"`), selected presence signal tiers, schedule, conditions, and target comfort devices, plus a clear notice that physical security actions are excluded.
   - Automatic actions remain **disabled** until the user explicitly confirms this setup once (adding a new trigger tier or editing target devices re-displays the confirmation summary).
4. **Hard Safety Rule Unchanged (Non-Negotiable):**
   - **Door lock, door unlock, and alarm disarm NEVER happen automatically from presence signals (geofence, LAN Wi-Fi, Bluetooth tag) or face recognition alone.**
   - The Automation Linter Gate (Section 5.2) hard-blocks any presence or face-recognition rule targeting `lock.*`, `alarm_control_panel.alarm_disarm`, or garage/gate `cover.open_cover`.

### 11.4 Personal-Build Test & Verification Plan

| # | Test Scenario | Expected Outcome |
|---|---|---|
| 1 | **Store-Build Exclusion Check** (`BuildFlavour.IsStoreBuild == true`) | Generalised `"Unwanted visitor"` animal profiles, Intruder / Burglar Mode siren/strobe orchestration, and Tier 3 door-camera face recognition are excluded from UI (`x:Load`) and blocked by service guards. |
| 2 | **Generalised `"Unwanted visitor"` Profiles (`PersonalBuild`)** | Configured profiles (e.g., neighbour's cat, specific dog, fox) trigger only their profile-assigned humane actions within their schedule; enrolled `"Our pet"` clips, children, and adults produce **0 triggers**. |
| 3 | **Intruder / Burglar Mode (`Away` / `Night`)** | Unknown person triggers siren, lights/strobe, speaker warning, `intruder_alert` recording flag, Evidence-Pack auto-protect, and alerts to all household phones; water spray is **strictly suppressed** (`human_no_spray`). |
| 4 | **Opt-In Face Recognition False-Alarm Reduction (`PersonalBuild`)** | OFF by default; when explicitly opted in and enrolled (`"Person A"`), matching `"Person A"` suppresses the intruder siren without auto-unlocking any door or disarming the alarm. |
| 5 | **Presence Hierarchy, Conditions & Confirm-Once Gate** | Evaluates Tier 1 (geofence/LAN Wi-Fi) -> Tier 2 (Bluetooth tag) -> Tier 3 (`PersonalBuild` opt-in face recognition); enforces schedule + conditions (after dark, temp `< X`); blocks execution until confirm-once prompt is accepted; linter rejects any lock/unlock/disarm target. |
