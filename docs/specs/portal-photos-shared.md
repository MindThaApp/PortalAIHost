# Portal Fleet Shared Spec: Shared Photo & Faces Library (`Portal.Photos`)

- **Status:** Draft v1.0 (Spec-first — coordinator review required prior to Phase 2 extraction)
- **Target Repo:** `PortalAIHost` (`docs/specs/portal-photos-shared.md`)
- **Shared Packages:** `Portal.Photos` (`net10.0`), `Portal.Photos.Windows` (`net10.0-windows10.0.26100.0`)
- **Primary Consumers:** `AIPortal`, `PortalAIHost` (Home), `PhotoRestorePortal`, `FilesPortal`
- **Conventions:**
  - Every unverified accuracy figure, latency estimate, threshold, or platform detail is explicitly tagged `ASSUMPTION`.
  - All example person names in docs, UI mockups, and test fixtures use placeholder labels (`"Person A"`, `"Person B"`) — never real people's names.
  - Signed `catalogue/catalogue-gen.json` and `catalogue/catalogue-gen.json.sig` are **never** modified by this spec or its extraction branches.

---

## 1. Goal & Grounded Fleet Inventory

Today, photo indexing, EXIF/GPS extraction, offline place naming, exact/perceptual deduplication, quality assessment, and whole-image embedding search live inside `AIPortal` (`src/AIPortal.Media/`), while face clustering and matching prototypes live inside `PortalAIHost` (`tools/PhotoFilter/`) and loopback vision inference lives inside `PortalAIHost` (`src/Portal.AiHost.Core/Vision/`). Without a single shared library and one local People store:

- **Portal AI Host Home** (`docs/specs/home.md`) would rebuild face enrolment, matching, and persistence for door-camera presence and Intruder Mode false-alarm suppression.
- **PhotoRestorePortal** (`PhotoRestorePortal/docs/SPEC.md`) would duplicate face-region detection and portrait reference lookup.
- **FilesPortal** (`FilesPortal/docs/FEATURES.md`) would duplicate EXIF/place/event/person indexing for its Gallery and photo filtering views.

### 1.1 Verified Existing Fleet Components (Grounded in Repo)

| Existing Type / File | Repo & Branch Verified | Role Today | Target Home in `Portal.Photos` |
|---|---|---|---|
| `MediaIndex`, `FileRecord` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/MediaIndex.cs`) | SQLite WAL `files`, `dup_groups`, `events` tables | `Portal.Photos.Storage.MediaIndex` |
| `EmbeddingStore`, `IEmbeddingStore`, `EmbeddingRecord`, `EmbeddingFreshness`, `EmbeddingChunk` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/Embeddings/EmbeddingStore.cs`) | SQLCipher (`SQLitePCLRaw.bundle_e_sqlcipher`) vector store with `.v<n>.bak` migration | `Portal.Photos.Storage.EmbeddingStore` |
| `LibraryScanner`, `ScanOptions`, `IImageSampler`, `PhotoFolderList`, `PhotoScanRules`, `DiskPhotoFileSource`, `IPhotoFileSource` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/LibraryScanner.cs`, `Library/PhotoFolders.cs`) | Read-only folder walker skipping hidden/system/symlinks while entering OneDrive placeholder folders safely | `Portal.Photos.Scanning` |
| `MediaScanService`, `MediaFileGuard`, `SafeFiles`, `MediaContract`, `MediaMetadata`, `QualityReport`, `MetadataService` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/Hub/*.cs`, `ExifReader.cs`) | Content ID (`m1-<sha256[..32]>`), EXIF/GPS reader, OneDrive `cloud_only` guard, non-hydrating stream open | `Portal.Photos.Metadata` & `Portal.Photos.Scanning` |
| `DuplicateFinder`, `DuplicateDetector`, `ImageAnalysis`, `Hashing`, `EventGrouper`, `IPlaceNamer`, `CityPlaceNamer` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/DuplicateFinder.cs`, `Events.cs`, `ImageAnalysis.cs`, `Hashing.cs`) | Partial/full SHA-256 exact dedupe, dHash perceptual near-dedupe, burst best-shot, 6h/50km event grouping, offline city TSV lookup | `Portal.Photos.Dedupe` & `Portal.Photos.Metadata` |
| `MediaIndexService`, `SimilaritySearch`, `HostVisionEmbedClient`, `PhotoActions` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/Embeddings/*.cs`, `Library/PhotoSeams.cs`) | Loopback host check (`HostServesFrom.ThisPc`), batch embedding loop, read-only shell actions | `Portal.Photos.Search` & `Portal.Photos.Windows` |
| `VisionService`, `VisionDtos` (`VisionTasks`, `VisionLicenceClasses`, `VisionModelInfo`, `FaceAnalyseRequest`, `FaceAnalyseResponse`, `FaceInfo`) | `PortalAIHost` (`host/media-library:src/Portal.AiHost.Contracts/VisionDtos.cs`, `VisionService.cs`) | Loopback-only `GET /host/vision/models`, `POST /host/faces/analyse`, `POST /host/vision/embed` | Remains in `PortalAIHost`; consumed via `Portal.AiHost.Client` |
| `Clusterer`, `Matcher`, `MatchSettings`, `Person`, `PhotoMatch`, `HostFaceAnalyser` | `PortalAIHost` (`host/photo-filter:tools/PhotoFilter/*.cs`) | Quality-sorted greedy cosine clustering, `Threshold = 0.363f`, `MinQuality = 0.3f`, `TieMargin = 0.05f`, upload-and-delete face analysis client | `Portal.Photos.Faces` (`FaceClusterer`, `PersonMatcher`, `HostFaceClient`) |
| `WindowsImageSampler`, `WinImageUploadTranscoder` | `AIPortal` (`feat/media-library-p2:src/AIPortal.Media/WindowsImageSampler.cs`, `src/AIPortal/Services/WinImageUploadTranscoder.cs`) | WIC / WinRT `BitmapDecoder` read-only decode & orientation-baked upload transcode | `Portal.Photos.Windows` |

---

## 2. Library Architecture (`Portal.Photos`) & Extraction Path

Following `PortalAIHost/docs/shared-packages.md` and `docs/specs/ai-permissions.md` §3.6, the extracted codebase splits cleanly into two MIT-licensed shared NuGet packages (`builds\packages\`) with zero circular dependencies and NativeAOT-safe `System.Text.Json` source generation.

### 2.1 Package Split & Module Structure

1. **`Portal.Photos` (`net10.0`, zero WinUI / Windows UI dependencies):**
   - **`Portal.Photos.Scanning`**
     - `PhotoFolderList`, `PhotoScanRules` (`DriveRoot` / `SystemFolder` risk check, `ShouldEnterDirectory` blocking hidden/system/symlinks while entering OneDrive folders), `DiskPhotoFileSource`, `MediaFileGuard` (checks `FileAttributes.Offline` / `RecallOnDataAccess` / `RecallOnOpen` before opening; `FileMode.Open`, `FileAccess.Read`, `FileShare.ReadWrite | FileShare.Delete`), `ResourceGovernor`.
   - **`Portal.Photos.Metadata`**
     - `ExifReader`, `MetadataService` (`MediaMetadata` with `UprightWidth`, `UprightHeight`, `HasGps`), `TakenInfo` (`Exif` / `Container` / `Filename` / `FileTime` / `Unknown`), `EventGrouper` (default `6 h` gap or `50 km` GPS jump), `IPlaceNamer` & `CityPlaceNamer` (bundled offline TSV city coordinate table; zero web requests ever).
   - **`Portal.Photos.Dedupe`**
     - `Hashing` (`Partial` 64 KB head+tail + size, lazy `Full` SHA-256), `MediaContract.ItemId` (`m1-<sha256[..32]>`), `ImageAnalysis` (`DifferenceHash`, `Sharpness`, `MeanLuma`, Hamming `Distance`), `DuplicateFinder` (`Exact`, `Near`, `Bursts`, `BestShot`), `QualityAnalyzer` (`QualityFlags`).
   - **`Portal.Photos.Storage`**
     - `MediaIndex` (SQLite WAL `media-index.db`: `files`, `dup_groups`, `events`, `meta`).
     - `EmbeddingStore` (`SQLitePCLRaw.bundle_e_sqlcipher` `media-embeddings.db` with `PRAGMA secure_delete=ON` and `.v<n>.bak` schema migration).
     - `PeopleStore` (`IPeopleStore`, SQLCipher `people.db` with `PRAGMA secure_delete=ON`, storing enrolled `people`, `faces`, `face_clusters`, `face_exclusions`, and `face_feedback` — strictly isolated from `media-index.db`).
   - **`Portal.Photos.Faces`**
     - `IFaceHostClient` (negotiates `vision.face.detect` / `vision.face.embed` through `Portal.AiHost.Client` and calls `POST /host/faces/analyse` over `127.0.0.1` loopback using upload handles).
     - `FaceClusterer` (greedy quality-descending cosine clustering adapted from `PhotoFilter.Clusterer` with parallel scan above 4,096 clusters).
     - `PersonMatcher` (reference + centroid matching adapted from `PhotoFilter.Matcher`, enforcing strict `ModelKey` equality before any dot product).
     - `PeopleManager` (opt-in guard, cluster naming, merge, split, `"Not this person"` exclusion, `ForgetPersonAsync`, `WipeAllPeopleDataAsync`).
   - **`Portal.Photos.Permissions`**
     - `PeopleAccessGate` integrating `Portal.Permissions.IPermissionEvaluator` (`docs/specs/ai-permissions.md`) so cross-app reads of the People store always pass explicit consent checks and audit logging.

2. **`Portal.Photos.Windows` (`net10.0-windows10.0.26100.0`):**
   - `WicImageSampler` / `WinImageUploadTranscoder` (read-only WIC stream decode without hydrating cloud-only files).
   - `DpapiSecretKeyProvider` (`ProtectedData.Protect` / `Unprotect` with `DataProtectionScope.CurrentUser` for SQLCipher keys `media-embeddings.key` and `people.key`).
   - `WindowsShellPhotoActions` (`IPhotoShell` implementation: Explorer reveal, clipboard path copy, guard-checked default viewer launch; zero delete/move/rename).
   - WinUI 3 reusable ViewModels (`PeopleConsentViewModel`, `PeopleManagerViewModel`, `PhotoFilterViewModel`).

### 2.2 Extraction Path Keeping `AIPortal` 100% Green

`AIPortal` already owns `src/AIPortal.Media/` and `tests/AIPortal.Media.Tests/`. Extraction happens without breaking any existing `AIPortal` build or test:

1. **Create `Portal.Photos` & `Portal.Photos.Windows`** inside `PortalAIHost` (or shared `Portal.Photos` feed built via `scripts/pack-shared.ps1` into `builds\packages\Portal.Photos.<ver>.nupkg` alongside `Portal.AiHost.Contracts` and `Portal.Permissions`).
2. **Additive Namespace Bridge in `AIPortal.Media`:** During Phase 2, `AIPortal.Media` references `Portal.Photos` + `Portal.Photos.Windows`, preserves thin public compatibility facades / `[TypeForwardedTo]` shims for `AIPortal.Media.*` types where `AIPortal.Core` or `PhotoLibraryPage` references them, and runs the full `AIPortal.Media.Tests` suite before removing duplicate source files.
3. **Zero-Loss Additive Database Migration:**
   - When `AIPortal` opens an existing user `media-index.db` (`SchemaVersion = 1`) or `media-embeddings.db` (`SchemaVersion = 2`), `Portal.Photos` detects the existing schema, creates a non-overwriting backup via `SqliteConnection.BackupDatabase` (`<db>.v<n>.bak` / `(2)`), and applies **additive** columns/indexes only (`ALTER TABLE ... ADD COLUMN` / `CREATE TABLE IF NOT EXISTS`).
   - Existing indexed photos, perceptual hashes, duplicate groups, events, and SigLIP 2 vectors remain 100% intact.

---

## 3. Host Model Inference (`vision.face.detect` & `vision.face.embed`) & Licences

All model inference runs exclusively on the user's PC via **Portal AI Host** (`http://127.0.0.1:<port>`) using the capability negotiation contract in `docs/specs/model-negotiation.md`. `Portal.Photos` never bundles weights inside consumer apps and never connects to remote servers for face detection or recognition.

### 3.1 Capability Negotiation Flow (`POST /host/models/negotiate`)

| Capability / Task | Request Contract (`ModelNegotiateRequest`) | Host Endpoint Used | Purpose |
|---|---|---|---|
| **`vision.face.detect`** | `task: "face-detection"`, `kind: "vision"`, `needs: ["face_detect"]`, `quality: "fast" \| "balanced"`, `priority: "interactive" \| "batch"` | `POST /host/faces/detect` (`ASSUMPTION`: additive detect-only route or `POST /host/faces/analyse?mode=detect` returning `Box`, `Score`, `Landmarks`, `Quality` with empty `Embedding` when only Store-safe detection is needed) | Bounding boxes, 5 landmarks, face count, and crop hints (Store-safe!). |
| **`vision.face.embed`** | `task: "face-embedding"`, `kind: "vision"`, `needs: ["face_detect", "face_embed"]`, `quality: "balanced" \| "best"`, `priority: "interactive" \| "batch"` | `POST /host/faces/analyse` (`VisionService.AnalyseAsync`) | Aligned 112×112 face embedding (`float32` base64 L2-normalised) + `Quality` (`0..1`) + `Model` (`id`, `version`, `dim`). |
| **`vision.embed`** (existing) | `task: "embedding"`, `kind: "vision"`, `needs: ["embed"]` | `POST /host/vision/embed` | Whole-image + text search (`siglip2-base-p16-224`, 768-dim, Apache-2.0). |

**Runtime & Policy Rules:**
1. **Lease & Fairness:** Background library indexing passes `priority: "batch"`, yielding immediately to foreground chat/video (`model-negotiation.md` §3.1), `GamingPause`, and `EaseOffLeases`. Interactive user enrolment and Home door-camera checks pass `priority: "interactive"` and hold a short `ModelLease` (`await using var lease = await aiHost.AcquireNegotiatedLeaseAsync(...)`).
2. **Amendment 2 Download Policy:** Installed models auto-load; missing models return `needs-download` and require explicit in-app user consent (`AutoDownloadModels == false` by default, 50 GB free disk reserve).
3. **Loopback-Only Enforcement:** `VisionService.LocalOnly` rejects paired LAN/relay devices (`404 feature_disabled`) and tool tokens (`403 tool_scope_denied`). Photos are streamed via `POST /host/uploads`, analysed, and deleted in `finally` (`DELETE /host/uploads/{id}`), matching `HostFaceAnalyser`.
4. **Concurrency Bound:** Host `VisionService` runs 1 active vision request + max 2 queued (`429 queue_full` + `retry_after_ms` above that); `Portal.Photos` submits 1 upload/analyse call at a time and checks `HostServesFrom.ThisPc` before sending any file.

### 3.2 Candidate Model Licences (Store Build vs `PersonalBuild`)

Per `engine/vision.lock.json` and `scripts/check-vision-licences.ps1`, the Microsoft Store gate (`build-msix.ps1 -Store`) rejects any model whose `licence_class != "commercial_ok"` or whose `licence_review` is `"pending"`. In biometric vision models, **both** the inference/weight licence **and** the training-dataset provenance must be commercially clean.

| Model / Package | Task | Upstream Source (Verified URL) | Code / Weight Licence | Training Data / Provenance | Build Availability |
|---|---|---|---|---|---|
| **YuNet (`yunet-2023mar`)** | `vision.face.detect` (`face_detect`) | [opencv/opencv_zoo — face_detection_yunet](https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet) | **MIT** (`licence_class: "commercial_ok"`) | WIDER FACE / OpenCV Zoo permissive distribution (`vision.lock.json`, 232 KB) | **Store + Personal** |
| **MediaPipe BlazeFace** (`ASSUMPTION`: optional ONNX export) | `vision.face.detect` (`face_detect`) | [Google AI Edge — MediaPipe Face Detector](https://ai.google.dev/edge/mediapipe/solutions/vision/face_detector) | **Apache-2.0** (`commercial_ok`) | Google AI Edge permissive Apache-2.0 release | **Store-safe candidate** |
| **Windows `FaceDetector`** | `vision.face.detect` (OS fallback) | [Windows.Media.FaceAnalysis.FaceDetector](https://learn.microsoft.com/en-us/uwp/api/windows.media.faceanalysis.facedetector) | Windows OS inbox WinRT API | Built into Windows 10/11 (no model download; boxes only) | **Store + Personal** |
| **SigLIP 2 base (`siglip2-base-p16-224`)** | `vision.embed` (`embed`, scene/text search) | [google/siglip2-base-patch16-224](https://huggingface.co/google/siglip2-base-patch16-224), [ONNX](https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX) | **Apache-2.0** (`licence_class: "commercial_ok"`) | Clean Apache-2.0 weights + tokenizer (`vision.lock.json`, ~690 MB) | **Store + Personal** |
| **SFace (`sface-2021dec`)** | `vision.face.embed` (`face`, 128-dim) | [opencv/opencv_zoo — face_recognition_sface](https://github.com/opencv/opencv_zoo/tree/main/models/face_recognition_sface) | **Apache-2.0** (weights & code) | Trained on **MS-Celeb-1M** -> `vision.lock.json` holds `licence_class: "non_commercial"`, `licence_review: "pending"` | **PersonalBuild now; Store ONLY if owner legal review clears MS-Celeb-1M chain** |
| **InsightFace / ArcFace (`buffalo_l`, `antelopev2`)** | `vision.face.embed` (`face_detect` + 512-dim `face`) | [deepinsight/insightface#license](https://github.com/deepinsight/insightface#license) | Code: **MIT**; Pretrained weights: **Non-Commercial Research Only** | WebFace600K / MS1MV2/V3 non-commercial research terms | **`PersonalBuild` ONLY** (strictly excluded from Store & signed Store catalogue) |
| **GhostFaceNets / EdgeFace / FaceNet-PyTorch** | `vision.face.embed` (evaluated & rejected for Store) | [GhostFaceNets](https://github.com/HamadYA/GhostFaceNets), [EdgeFace](https://github.com/otroshi/edgeface), [facenet-pytorch](https://github.com/timesler/facenet-pytorch) | Code: MIT/BSD-3; Papers/Weights: CC BY-NC-ND / CC-BY-NC-SA / VGGFace2 NC | Academic datasets (MS1M, VGGFace2, WebFace) forbid commercial deployment without separate licence | **`PersonalBuild` ONLY** unless retrained on commercially cleared data |
| **Clean-room Apache-2.0/MIT Face Embedder** (`ASSUMPTION`) | `vision.face.embed` (future Store target) | `ASSUMPTION` (requires commercially licensed / consented clean-dataset training or paid commercial weights, e.g., InsightFace commercial licence) | **Apache-2.0 / MIT / BSD** (`commercial_ok: true`, `licence_review: "cleared"`) | Must carry documented commercial training-data clearance (`ASSUMPTION`: target >= 95% LFW accuracy benchmarked before shipping) | **Store + Personal** once pinned & signed |

**Resulting Store Negotiation Behaviour:**
- In `STORE_BUILD`, until a `commercial_ok` + `licence_review: "cleared"` face-embedding model is pinned in `engine/vision.lock.json`, `POST /host/models/negotiate` for `vision.face.embed` returns `state: "refused"`, `reason: "licence_disallowed_in_store"`. Store apps still use **`vision.face.detect`** (`YuNet` MIT) for face bounding boxes, portrait framing, and `PhotoRestore` crop hints without storing biometric face vectors.
- In **`PersonalBuild`**, `vision.face.embed` succeeds using `sface-2021dec`, `InsightFace / ArcFace` (`buffalo_l` / `antelopev2`), or owner-supplied `PORTAL_CUSTOM_MODELS` weights (`source: "custom"`).

---

## 4. Face Pipeline (`detect -> embed -> cluster -> named people -> merge/split -> forget-person`)

### 4.1 Pipeline Stages & Data Model

```text
Opt-In Gate (OFF by default)
   │  User explicitly accepts "Recognise people in my photos?"
   ▼
[1. Detect]  vision.face.detect (EXIF orientation applied; cloud_only skipped)
   │  -> Box [x,y,w,h], DetectionScore, 5 Landmarks, FaceQuality (0..1)
   ▼
[2. Embed]   vision.face.embed (112x112 aligned crop; PersonalBuild or cleared Store model)
   │  -> L2-normalised float32 vector + ModelKey ("{id}|{version}")
   ▼
[3. Cluster] FaceClusterer (Quality desc greedy cosine pass; ModelKey-isolated)
   │  -> Provisional unnamed clusters + quality-ranked representative crops
   ▼
[4. Named People]  User names cluster ("Person A", "Person B") -> Person centroid
   │  -> PersonMatcher scores new photos against enrolled centroids & references
   ▼
[5. Merge / Split / Exclude]  User refines clusters -> updates centroid & face_exclusions
   ▼
[6. Forget Person / Wipe All]  One-function secure delete (PRAGMA secure_delete=ON)
```

1. **Opt-In Before Execution:** `FacesEnabled` defaults to `false`. Folder indexing (`LibraryScanner`), EXIF/place extraction, and exact/perceptual dedupe run without touching faces. Face detection/embedding runs **only** after the user confirms the consent sheet (`docs/FACE-DATA-WORDING.md`): *"Faces are off until you turn them on. Everything happens on this PC. Face data never leaves it and is never uploaded or shared. Your original photos and videos are never changed."*
2. **Detect & Quality Filter:** Pictures are decoded read-only via `MediaFileGuard` with EXIF orientation baked in (`UprightWidth` × `UprightHeight`, capped at `<= 2048 px` long edge `ASSUMPTION` for speed/memory safety). Faces below `MinQuality` (`0.30f` default `ASSUMPTION`, matching `PhotoFilter.MatchSettings`) are stored as unclustered/low-quality detections so blurry background crowds do not pollute person centroids.
3. **Embed with `ModelKey` Pinning:** Every stored vector carries `model_key = "{id}|{version}"` and `dim` (`128` or `512`). Cosine dot products are **strictly refused** if `model_key` differs; switching models triggers incremental background re-embedding without deleting user-given person names (re-linking via face bounding-box IoU on the same `item_id` `ASSUMPTION`).
4. **Cluster (`FaceClusterer`):** Mirrors `PhotoFilter.Clusterer`:
   - Orders unexcluded, quality-qualified faces by `Quality DESC`, then `Path ASC`.
   - Compares each embedding against running normalised cluster centroids using cosine similarity (`Dot >= cluster_threshold`, e.g., `0.42f` `ASSUMPTION` conservative clustering threshold to avoid false merges vs `0.363f` matching threshold in `MatchSettings`).
   - Parallelises centroid scanning automatically when cluster count exceeds `4,096`.
5. **Named People (`PersonMatcher`):**
   - Naming an unnamed cluster creates a `Person` record (`person_id`, `display_name`, `centroid`, `is_household_member`, `created_utc`).
   - Matching new photos compares against both confirmed `References` and `Centroid` (`Math.Max(bestRef, centroid) >= threshold`, `TieMargin = 0.05f`), surfacing ambiguous ties to the review queue rather than silently assigning the wrong person.
6. **Merge, Split & Reassign:**
   - **Merge (`MergePeopleAsync`):** Combines source `person_id`(s) into target `person_id`, appends an undoable snapshot to `merge_history`, and recalculates `centroid` from all non-excluded faces.
   - **Split / `"Not this person"` (`UnassignFacesAsync`):** Removes selected `face_id`s from `person_id`, writes `(face_id, person_id)` into `face_exclusions` (hard negative so re-clustering never snaps the face back), and either moves them to a new cluster or leaves them unnamed.
7. **Forget Person & Wipe All (`ForgetPersonAsync` / `WipeAllPeopleDataAsync`):**
   - **Single tested deletion function** (`FACE-DATA-WORDING.md` §Notes):
     - `ForgetPersonAsync(personId, deleteVectors: true)`: inside one SQLite transaction with `PRAGMA secure_delete=ON`, deletes `people` row, deletes `face_exclusions`, `face_feedback`, and either deletes all linked `faces` rows (or resets `person_id = NULL` if user chose *"Unname only"*), broadcasts `PeopleStoreChanged` invalidation, and writes an audit entry.
     - `WipeAllPeopleDataAsync()`: executes when the user clicks **`Delete all face data`** OR toggles **`Recognise people (faces)`** to **Off** (after confirmation when `faces` or `people` count > 0). Securely deletes all rows in `faces`, `face_clusters`, `people`, `face_exclusions`, and `face_feedback`, runs `VACUUM`, revokes active `PeopleRead` grants, and leaves every user photo untouched.

---

## 5. One Shared `"People"` Store Per PC & Cross-App Permission Gating

### 5.1 Single Local Store Per PC (`people.db`)

There is **exactly one** `"People"` store per Windows user profile on the PC, hosted by `PortalAIHost` under `<DataRoot>\Photos\` (`%LOCALAPPDATA%\Packages\<HostPFN>\LocalState\Photos\` for packaged Host, `%LOCALAPPDATA%\PortalAIHost\LocalState\Photos\` unpackaged, or `PORTALAIHOST_TEST_DATA_ROOT\Photos\` in tests):

```text
<DataRoot>/Photos/
  people.db          SQLCipher WAL database (PRAGMA secure_delete=ON, foreign_keys=ON)
  people.key         32-byte AES-256 SQLCipher key encrypted via Windows DPAPI (CurrentUser)
  people.lock        Single-writer process lock
```

```sql
CREATE TABLE people (
    person_id           TEXT PRIMARY KEY,          -- "p-" + 16 hex or UUIDv7
    display_name        TEXT NOT NULL,             -- e.g. "Person A"
    is_household_member INTEGER NOT NULL DEFAULT 0,
    model_key           TEXT NOT NULL,
    dim                 INTEGER NOT NULL,
    centroid            BLOB,                      -- float32 little-endian L2-normalised
    threshold_override  REAL,                      -- local feedback calibration [-0.08, +0.08]
    created_utc         TEXT NOT NULL,
    updated_utc         TEXT NOT NULL
);

CREATE TABLE faces (
    face_id             TEXT PRIMARY KEY,
    item_id             TEXT NOT NULL,             -- MediaContract.ItemId ("m1-...")
    source_path         TEXT NOT NULL,
    box_x REAL NOT NULL, box_y REAL NOT NULL, box_w REAL NOT NULL, box_h REAL NOT NULL,
    score               REAL NOT NULL,
    quality             REAL NOT NULL,
    model_key           TEXT NOT NULL,
    dim                 INTEGER NOT NULL,
    embedding           BLOB NOT NULL,             -- float32 little-endian L2-normalised
    cluster_id          TEXT,
    person_id           TEXT REFERENCES people(person_id) ON DELETE SET NULL,
    is_reference        INTEGER NOT NULL DEFAULT 0,
    assigned_by_user    INTEGER NOT NULL DEFAULT 0,
    created_utc         TEXT NOT NULL
);

CREATE TABLE face_exclusions (
    face_id             TEXT NOT NULL REFERENCES faces(face_id) ON DELETE CASCADE,
    person_id           TEXT NOT NULL REFERENCES people(person_id) ON DELETE CASCADE,
    created_utc         TEXT NOT NULL,
    PRIMARY KEY (face_id, person_id)
);

CREATE TABLE face_feedback (
    id                  INTEGER PRIMARY KEY AUTOINCREMENT,
    person_id           TEXT REFERENCES people(person_id) ON DELETE CASCADE,
    action              TEXT NOT NULL,             -- rename | merge | split | confirm | reject
    delta_threshold     REAL NOT NULL DEFAULT 0,
    created_utc         TEXT NOT NULL
);
```

- **Strictly Local-Only:** `people.db` and `people.key` never leave the PC, are excluded from `Export all data` biometric dumps unless explicitly requested (`ASSUMPTION`: text summary only, raw embeddings never exported), are never logged, and are never reachable over LAN or the E2E relay (`404 feature_disabled`).

### 5.2 Cross-App Permission Gating (`Portal.Permissions` / `ai-permissions.md`)

**Rule: NEVER silently share People data between apps.** Even though `AIPortal`, `Home`, `PhotoRestorePortal`, and `FilesPortal` live in the Portal fleet, no app can read `people.db` directly or query Host's People broker without an explicit grant evaluated by `Portal.Permissions.IPermissionEvaluator` (`docs/specs/ai-permissions.md`):

1. **Capability & Scopes (`ToolCapability.PeopleRead` / `people.read`):**
   - Additive extension to `ToolCapability` (`ai-permissions.md` §3.1):
     - **Default policy (Adult):** `AskEveryTime`.
     - **Default policy (`Child`):** `Never` (hard-locked per `ChildSafetyPolicy` — children cannot query household biometric records or suppress Home intruder alarms).
     - **Sub-scopes (`PeopleAccessScope`):**
       - `FaceBoxesOnly` — Store-safe `vision.face.detect` boxes/counts only (no identity names).
       - `ReadNamedPeople` — `person_id`, `display_name`, and photo `item_id`/path matches (no raw `float[]` embeddings).
       - `MatchOnly` — binary/confidence match against enrolled `is_household_member == 1` profiles for Home presence/burglar suppression (no photo library browsing).
2. **Interactive Prompt (`Ask every time / Allow for app / Revoke`):**
   - On first query by a consumer app (e.g., `FilesPortal` wants to filter Gallery by Person), `Portal.Permissions` presents `ActionPreview`:
     - App name & verified process identity (`ProcessIdentityVerifier`)
     - Exact scope requested (e.g., `"Read named People labels (read-only) to filter your photos"`)
     - Choices: **Allow once** (`AskEveryTime`), **Allow for this app** (`AlwaysAllow` scoped to `AppId` + `ExpiresAtUtc`: `15 minutes`, `1 hour`, `Today`, `7 days`, or `Until revoked`), or **Deny** (`Never`).
3. **One-Click Revocation & Audit:**
   - Every query, grant, and revocation logs to `permission_audit_log` (`who_app`, `capability: people.read`, `scope_summary`, `decision`, `timestamp_utc`).
   - Users can revoke any app's access in one click under **`Settings > Permissions > People access`** or **`Settings > People`**, immediately invalidating that app's access token scope.

---

## 6. All 4 Consumers & Hard Safety Boundaries

| Consumer App | Role & Integration | Permission Scope Required | Hard Safety & Data Boundaries |
|---|---|---|---|
| **1. `AIPortal`** | Existing owner of `AIPortal.Media`. Migrates `media-index.db` & `media-embeddings.db` into `Portal.Photos`; drives `PhotoLibraryPage` search, dedupe, events, and (`PersonalBuild` / cleared Store) People view. | `ReadNamedPeople` (prompted on first People opt-in; owns local photo folder index). | Additive migration preserves all existing user index rows and vectors; `Keep on this PC` (`KeepLocalPolicy`) and Temporary Chat never send photo/People metadata to cloud models; originals never modified. |
| **2. `PortalAIHost` Home** | Door/entry camera tier-3 presence (`"Person A"`, `"Person B"`) and `"known person"` false-alarm suppression in `Away`/`Night` Intruder Mode (`docs/specs/home.md` §11.2–11.3). | `MatchOnly` (`PersonalBuild` only, OFF by default, confirm-once setup gate). | **`PersonalBuild` ONLY** (never in Store); unknown faces are never stored as guest profiles; **recognising a face NEVER unlocks doors, opens garages/gates, or disarms alarms automatically** (blocked by Automation Linter + Tier-3 `AlwaysAsk`). |
| **3. `PhotoRestorePortal`** | Uses `vision.face.detect` boxes (`Store`-safe) for the **Faces strip** & portrait framing, plus optional `ReadNamedPeople` reference hints when user enhances a blurry named portrait (`PhotoRestorePortal/docs/SPEC.md`). | `FaceBoxesOnly` (`Store`-safe) or `ReadNamedPeople` (opt-in when People enabled). | **COPIES ONLY** — originals never modified, moved, or overwritten; every exported copy embeds mandatory **`"Restored with AI"`** XMP/EXIF/recipe metadata and prohibits `"authentic"` claims; `GFPGAN`/`CodeFormer` remain licence-gated. |
| **4. `FilesPortal`** | Filters and sorts Gallery & folder photo views by **Person**, **Event**, and **Place** (`FilesPortal/docs/FEATURES.md`). | `ReadNamedPeople` (`Ask every time / Allow for app / Revoke`); Event & Place work without People opt-in. | **Strictly read-only by default** — never moves/deletes files or hydrates OneDrive `cloud_only` placeholders. Optional explicit **Organize** command requires Tier-3 preview confirmation and executes strictly **`copy -> verify (bytes + SHA-256) -> delete`** (`Destructive-Code Gate`). |

### 6.1 FilesPortal Explicit Organize Safety Protocol (`Destructive-Code Gate`)

By default, `FilesPortal` exposes read-only virtual views (`By Person`, `By Event`, `By Place`) backed by `Portal.Photos`. If the user explicitly runs **Organize photos into folders…**:
1. **Preview Required:** Displays exact count of files to copy, destination layout (e.g., `YYYY / Event / file`), `cloud_only` files skipped (`0` auto-hydrated), and collision resolution via `UniqueFileName` (`name (2).ext` — never overwrites).
2. **Copy -> Verify -> Delete:**
   - Resolves canonical real paths (`PathGuard`), refusing symlink/junction traversal and system/app folders (`PhotoScanRules.DefaultExcluded`).
   - Copies bytes to `<dest>.part` -> flushes to disk (`WriteThrough`) -> verifies exact byte count **and** full `SHA-256` hash equality against the source -> atomically renames `<dest>.part` to `<dest>`.
   - Only **after** verification succeeds does it delete (or move to Recycle Bin `ASSUMPTION`: default Recycle Bin via Shell `FO_DELETE` + `FOF_ALLOWUNDO` when user chose Move rather than Copy) that exact verified source file. If copy or verify fails, the partial destination is discarded and the source file remains untouched.

---

## 7. Phased Extraction Order (Gate-Prepped Waves)

| Phase | Branches (`ASSUMPTION` naming) | Deliverables & Exit Gate |
|---|---|---|
| **Phase 1: Spec** | `PortalAIHost`: `fleet/host-spec-portal-photos` (this document) | Coordinator review & sign-off (`SPEC-READY portal-photos-shared`). |
| **Phase 2: Extract `Portal.Photos` keeping `AIPortal` 100% green** | `PortalAIHost`: `fleet/host-portal-photos`<br>`AIPortal`: `fleet/aiportal-portal-photos` | Create `Portal.Photos` + `Portal.Photos.Windows`, wire `PeopleStore` + `Portal.Permissions` (`PeopleRead`), add `vision.face.detect` / `vision.face.embed` negotiation in Host, migrate `AIPortal.Media` with additive DB backups and 100% passing `AIPortal.Media.Tests`, 20-locale `.resw` parity, destructive-code gate. |
| **Phase 3: Wire Host Home** | `PortalAIHost`: `fleet/host-home-photos` | Wire `MatchOnly` People lookups into `PersonalBuild` Home presence (Tier 3, confirm-once) and Intruder Mode false-alarm suppression; verify Store-build exclusion (`BuildFlavour.IsStoreBuild`) and zero auto-unlock/disarm linter tests. |
| **Phase 4: Wire `PhotoRestorePortal` & `FilesPortal`** | `PhotoRestorePortal`: `fleet/photorestore-portal-photos`<br>`FilesPortal`: `fleet/files-portal-photos` | Wire `PhotoRestore` face-region hints (`COPIES ONLY`, `"Restored with AI"`) and `FilesPortal` read-only Person/Event/Place sorting/filtering + gated Organize (`copy -> verify -> delete`), each gate-prepped separately. |

---

## 8. Feedback & Learning

Aligned with the fleet-wide feedback standard (`docs/specs/home.md` §9, `docs/specs/ai-permissions.md` §9.4, `docs/specs/model-negotiation.md` §6):

1. **Local-First Confidence & Prototype Adaptation:**
   - Every user **Merge**, **Split**, **Rename**, **Confirm**, or **"Not this person"** action writes a row to `face_feedback` and immediately updates:
     - The person's normalised `centroid` and confirmed `References` list (with excluded faces locked in `face_exclusions`).
     - A bounded per-person threshold adjustment `threshold_override` in `[-0.08, +0.08]` (`ASSUMPTION`): repeated false-positive rejections tighten that person's match threshold slightly; repeated missed-match confirmations relax it within safe bounds so false intruder suppressions never occur.
   - All learning stays strictly inside `people.db` on the user's PC and never touches original photos.
2. **Inspection & Reset (`Settings > Feedback & learning` & `Settings > People`):**
   - Users can view recent People matching corrections, click **`Reset learned matching`** (clears `face_feedback` and resets `threshold_override = 0` while keeping named people), or click **`Delete all face data`** (full `WipeAllPeopleDataAsync`).
3. **Global `"Send feedback"` Entry:**
   - Accessible from the title bar / Settings footer (`Idea` / `Problem` / `Praise`), capturing at most the app's own window (`PrintWindow` on own `HWND`) with a scrubbed Sentry payload preview.
   - **Hard Biometric Privacy Rule:** Photos, EXIF GPS coordinates, person display names, and face embeddings are **NEVER** uploaded to Sentry or developer diagnostics unless the user explicitly checks `"Include this example"` on a single non-biometric diagnostic report (`Child` profiles disable that checkbox completely).

---

## 9. Store vs Personal

| Capability | Microsoft Store Build (`STORE_BUILD`) | Personal Build (`PersonalBuild` Flavour) |
|---|---|---|
| **Folder indexing, EXIF/GPS, offline `CityPlaceNamer`, exact/near/burst dedupe, quality, `SigLIP 2` semantic search** | **Included** (100% Store-safe; `SigLIP 2` Apache-2.0) | **Included** |
| **Face Detection (`vision.face.detect`: boxes, landmarks, quality, face counts)** | **Included** (`YuNet` MIT / Windows `FaceDetector` — Store-safe `commercial_ok`) | **Included** |
| **Face Recognition & People Clustering (`vision.face.embed`)** | **Excluded unless/until a commercially cleared Apache-2.0/MIT/BSD face-embedding model is pinned in `vision.lock.json`** (`sface-2021dec` MS-Celeb-1M data review pending; `check-vision-licences.ps1` enforces gate) | **Included (OFF by default, opt-in)** — enables `sface-2021dec`, `InsightFace / ArcFace` (`buffalo_l`, `antelopev2`), and `PORTAL_CUSTOM_MODELS` |
| **Host Home Door-Camera Face Presence & Intruder False-Alarm Suppression** | **Excluded** (Home uses Store-safe Tier 1 geofence/Wi-Fi + Tier 2 Bluetooth tags only) | **Included (opt-in)** — Tier 3 door-camera face match with confirm-once gate; still NEVER auto-unlocks or disarms |
| **`PhotoRestorePortal` Face Context & `FilesPortal` Person Filter** | `FaceBoxesOnly` crop hints & Event/Place filters work immediately; `ReadNamedPeople` dormant until Store-cleared embed model ships | Full People filter & reference-portrait hints when opted in |

---

## 10. Personal Build (`PersonalBuild` Flavour)

Features below ship **exclusively** in the **`PersonalBuild`** flavour (`-p:PersonalBuild=true` / `!BuildFlavour.IsStoreBuild`) and are **never** compiled into, staged in, or enabled in Microsoft Store builds (`x:Load` UI gating + `BuildFlavour` runtime guard + `scripts/check-vision-licences.ps1` staging gate):

1. **InsightFace / ArcFace & Pending-Clearance Face Embedding Models:**
   - Enables `buffalo_l` / `antelopev2` ([InsightFace](https://github.com/deepinsight/insightface#license), non-commercial research weights), `sface-2021dec` (pending MS-Celeb-1M legal review), and user-supplied local ONNX models via `PORTAL_CUSTOM_MODELS` (`source: "custom"`).
   - Displays a clear one-time licence & biometric notice before opt-in (*"Non-commercial personal use on this PC only; weights are not included in the Store edition"*).
2. **Home Door-Camera Presence & Burglar Suppression (`docs/specs/home.md` §11):**
   - Connects Home's Tier-3 entry camera pipeline to the local `people.db` via `PeopleAccessGate` (`MatchOnly` scope) for `"Person A"` / `"Person B"` comfort rules (after confirm-once prompt) and `"known person"` false-alarm suppression during `Away` / `Night` Intruder Mode.
3. **Unchanged Safety & Privacy Invariants in `PersonalBuild`:**
   - People recognition remains **OFF by default** until explicit user opt-in.
   - Data stays 100% local in SQLCipher + DPAPI (`people.db` / `people.key`); zero cloud uploads; one-click `ForgetPerson` / `WipeAll` securely deletes vectors.
   - Door unlock, garage open, and alarm disarm **NEVER** run automatically from face recognition.

---

## 11. UI, Accessibility & 20-Locale Localization (`.resw` Middle-Block Rule)

### 11.1 Controls & Discoverability
- Follows `docs/FEATURE-DISCOVERABILITY-RULES.md`: short 1–4 word labels + icons only; all explanatory sentences live in `ToolTipService.ToolTip` and `AutomationProperties.HelpText` (never multi-line descriptions under toggles or buttons).
- Every People/Photo control is reachable within 2 clicks (e.g., `PhotoLibrary` -> `People` tab / `Manage` -> `Delete all face data`; `FilesPortal` Gallery -> `Filter > Person`; `Settings > Permissions > People access`).
- Keyboard navigation: arrow keys + `Delete` (`Forget person` with confirmation, default focus on `Keep` / `Cancel`), `Enter` to open person photos, `Space` to select faces for Merge/Split, `AutomationProperties.LiveSetting="Polite"` for scan/cluster progress and deletion announcements.

### 11.2 20-Locale `.resw` Middle-Block Key Plan

All shared UI strings in `Portal.Photos.Windows` and consumer apps must be localised across all **20 shipped locales** (`ar-SA` RTL, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`). New `<data>` entries MUST be inserted inside the existing middle block before `</root>`, preserving UTF-8 BOM, valid XML, and `ar-SA` RTL layout mirroring:

| Key | `en-US` Value | Surface / Purpose |
|---|---|---|
| `PhotosPeopleConsentTitle` | `Recognise people in my photos?` | One-time opt-in consent dialog title (`FACE-DATA-WORDING.md`) |
| `PhotosPeopleConsentBody` | `Faces are off until you turn them on. Everything runs on this PC and never leaves it.` | Consent summary body (`ToolTip` / dialog body) |
| `PhotosPeopleConsentAccept.Content` | `Turn on faces` | Non-default primary action button |
| `PhotosPeopleConsentDecline.Content` | `Not now` | Default focus cancel button |
| `SettingsPeopleToggle.Header` | `Recognise people (faces)` | Settings switch label |
| `SettingsPeopleToggle.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip` | `Finds and names the people you choose, on this PC only.` | Switch tooltip + `AutomationProperties.HelpText` |
| `PhotosPeopleDeleteAllBtn.Content` | `Delete all face data` | One-click wipe button |
| `PhotosPeopleForgetBtn.Content` | `Forget person` | Per-person forget action |
| `PhotosPeopleMergeBtn.Content` | `Merge people` | Merge selected clusters/people |
| `PhotosPeopleSplitBtn.Content` | `Not this person` | Split / exclude face from person |
| `PhotosPermAskTitle` | `Share People labels with {0}?` | `Portal.Permissions` prompt title |
| `PhotosPermAllowOnce.Content` | `Allow once` | `AskEveryTime` single-run approval |
| `PhotosPermAllowApp.Content` | `Allow for app` | Scoped `AlwaysAllow` grant |
| `PhotosPermRevoke.Content` | `Revoke access` | `Settings > Permissions` one-click revoke |
| `FilesFilterPerson.Label` | `Person` | `FilesPortal` Gallery filter chip |
| `FilesFilterEvent.Label` | `Event` | `FilesPortal` Gallery filter chip |
| `FilesFilterPlace.Label` | `Place` | `FilesPortal` Gallery filter chip |
| `FilesOrganizeConfirmBtn.Content` | `Copy and organize` | Explicit Tier-3 Organize action (`copy -> verify -> delete`) |

---

## 12. Offline xUnit Test Plan

All `Portal.Photos.Tests` and consumer integration tests run 100% offline with zero network calls, using temp directories, synthetic bitmaps, `FakeTimeProvider`, and `FakeFaceHostClient`:

1. **Additive Migration & Existing `AIPortal` Parity (`MigrationTests`):**
   - Opens real fixture copies of v1 `media-index.db` and v2 `media-embeddings.db`; asserts `.v<n>.bak` backup creation, zero lost `files`/`dup_groups`/`events`/vectors, and `AIPortal.Media.Tests` 100% green.
2. **OneDrive & Read-Only Guard (`ScanningAndGuardTests`):**
   - Mocked `FileAttributes.Offline` / `RecallOnDataAccess` placeholders are counted as `cloud_only` and **never** opened for hashing, EXIF, thumbnails, or face inference; verifies zero write handles on user folders.
3. **Host Model Negotiation & Licence Gate (`FaceNegotiationAndLicenceTests`):**
   - Store build (`isStoreBuild: true`): `vision.face.detect` selects `yunet-2023mar` (`commercial_ok`), while `vision.face.embed` refuses non-commercial/pending models (`licence_disallowed_in_store`) with zero silent fallback.
   - `PersonalBuild` (`isStoreBuild: false`): negotiates `sface-2021dec` / `InsightFace` / `custom`, acquires and disposes `ModelLease`, and respects `GamingPause` / `Priority = Batch`.
4. **Face Pipeline & Clustering (`FacePipelineTests`):**
   - Faces disabled by default (`FacesEnabled == false`) -> `0` calls to `IFaceHostClient`.
   - Quality-sorted greedy clustering groups `"Person A"` and `"Person B"` deterministically; rejects dot products across mismatched `ModelKey`s; excludes `< MinQuality` faces from centroids.
   - `MergePeopleAsync` + `UnassignFacesAsync` (`face_exclusions`) prevent re-clustering an excluded face back into the wrong person.
5. **Forget Person & Secure Wipe (`PeopleForgetTests`):**
   - `ForgetPersonAsync("Person A")` removes person, assignments, exclusions, and feedback while leaving `"Person B"` intact and original photos untouched.
   - `WipeAllPeopleDataAsync()` and toggling `FacesEnabled = false` wipe all rows (`PRAGMA secure_delete=ON`), revoke active `PeopleRead` grants, and leave 0 orphaned biometric bytes.
6. **Cross-App `Portal.Permissions` Gate (`PeoplePermissionsTests`):**
   - Without grant, `Home`, `PhotoRestorePortal`, and `FilesPortal` receive `RequiresConfirmation` / `Denied` (never silent data).
   - `Child` profile hard-locks `PeopleRead` to `Never`; `Revoke` immediately blocks subsequent calls; every check writes an audit row.
7. **Consumer Safety Boundaries (`ConsumerSafetyTests`):**
   - `Home`: confirms `"Person A"` match suppresses burglar siren in `Away` mode while Automation Linter still blocks `lock.unlock` and `alarm_disarm`; Store build excludes Tier-3 door-camera face recognition.
   - `PhotoRestorePortal`: vault-copy only + mandatory `"Restored with AI"` XMP/EXIF/sidecar check.
   - `FilesPortal`: read-only sort/filter by Person/Event/Place touches zero user files; explicit Organize uses `copy -> verify (bytes + SHA-256) -> delete`, leaving original intact on injected hash-mismatch or disk-full error.
8. **Localization & XML Parity (`LocalizationTests`):**
   - All 20 `Resources.resw` files carry UTF-8 BOM, parse cleanly with exactly one `</root>`, and have 100% key and format-placeholder parity for all new `Photos*` / `Files*` keys.
