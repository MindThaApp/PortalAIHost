# Portal AI Host Roadmap Wave A Spec: Local Folder RAG (`host-local-rag`, "Chat with your folders")

Status: Draft specification, 2026-12-07. Target implementation branch: `fleet/host-local-rag` (after coordinator review of this spec).
Applies to: `PortalAIHost` (`Portal.AiHost.Core`, `Portal.AiHost.Server`, `Portal.AiHost.Contracts`, `Portal.AiHost.Client`, `PortalAIHost.Service`, `PortalAIHost.App`).

Every unverified product, platform, or implementation assumption is explicitly marked `ASSUMPTION`.

---

## 1. Goal & Scope

**Local Folder RAG** ("Chat with your folders") turns Portal AI Host into a shared, strictly local, offline retrieval-augmented indexing and question-answering engine for Windows. Users pick local folders in Portal AI Host (or approve a trusted Portal app to manage them); Host indexes those folders **strictly read-only** inside Host's own data root and serves hybrid search and cited answers over `127.0.0.1` loopback.

### 1.1 Design Goals
- **One shared local index, zero duplicated work:** Instead of every Portal app maintaining its own separate copy of embedding vectors and FTS5 tables, Host provides a single local RAG service backed by Host's own `/v1/embeddings` and `/v1/chat/completions` pipelines.
- **Exact provenance citations:** Every search hit and every grounded answer cites the **source file + page number** (for PDFs) and **clause/section heading or line range** where applicable (e.g. `ISO-19650-2.pdf, p. 14, Clause 5.2.3` or `notes.md, L12–L28`).
- **Strict read-only on user files:** Host never modifies, moves, renames, locks exclusively, or deletes any user file or user folder. All index data lives inside Host's own data root.
- **Zero OneDrive / cloud hydration:** Cloud placeholder files (`RecallOnDataAccess`, `RecallOnOpen`, `Offline`, cloud reparse placeholders) are detected from directory metadata and skipped without ever opening their file handles.
- **100% offline & private:** No folder paths, file contents, chunks, vectors, or queries ever leave the PC.
- **Designed for Portal apps:** Exposes a clean, scoped loopback HTTP API tailored for **LifePortal** (`com.mindthaapp.lifeportal`) and **AI Portal's Spec / Standards Reader** (`com.mindthaapp.aiportal`), plus an in-Host UI in `PortalAIHost.App`.

### 1.2 Non-Goals (Wave A)
- Cloud drive connectors (OneDrive Graph API, SharePoint, Google Drive) — out of scope; local hydrated files only.
- Modifying, annotating, or auto-filing user files — strictly read-only.
- Serving local folder RAG over LAN or Internet relay by default — loopback only in Wave A (`ASSUMPTION`: LAN opt-in with explicit per-device folder ACLs may be evaluated in a later wave).
- Bundling a separate cloud/remote vector database — SQLite + FTS5 + int8 vectors in-process only.

### 1.3 Store vs Personal Builds
- **Ships in both Store and Personal builds:** Local Folder RAG (`Portal.AiHost.Core` RAG engine, `/host/rag/*` loopback endpoints, `FoldersPage`, and `TryItPage` folder grounding) is included identically in both the **Microsoft Store build** (`STORE_BUILD` / `-p:StoreBuild=true`) and **Personal builds**.
- **Store-safe extractors only:** Every document parser and storage dependency used by the RAG pipeline carries a permissive, Store-compatible licence (Apache-2.0 or MIT — see §4.1), with zero GPL/AGPL or non-commercial dependencies.
- **Model compatibility:** Both builds use the embedding and chat models available to that build (`commercial_ok == true` in Store; Personal builds may additionally index/query using user-installed custom models from `PORTAL_CUSTOM_MODELS`).

---

## 2. Strict Read-Only & Data Root Architecture

### 2.1 Host Data Root (`HostPaths.DataRoot`)
Grounded in `src/PortalAIHost.Service/HostPaths.cs`:

| Runtime mode | Resolved `DataRoot` | RAG storage directory |
|---|---|---|
| Unpackaged / developer build | `%LOCALAPPDATA%\PortalAIHost\LocalState` | `%LOCALAPPDATA%\PortalAIHost\rag\` (`ASSUMPTION`: sibling `rag\` under `%LOCALAPPDATA%\PortalAIHost\` or `<DataRoot>\rag\` — see note below) |
| MSIX packaged (Store build) | `%LOCALAPPDATA%\Packages\<HostPFN>\LocalState` | `<DataRoot>\rag\` |
| Portable mode (`PortableMode.IsPortable`) | `<PortableDataRoot>\LocalState` | `<DataRoot>\rag\` |
| Test mode (`PORTALAIHOST_TEST_DATA_ROOT` + `.portal-ai-host-test-root`) | `<TestRoot>` | `<TestRoot>\rag\` |

> `ASSUMPTION`: In unpackaged builds, `HostPaths.RealLocalState()` resolves to `%LOCALAPPDATA%\PortalAIHost\LocalState`, while the Wave A requirement specifies `%LOCALAPPDATA%\PortalAIHost\rag\`. Implementation should resolve `RagPaths.Root` as `Path.Combine(HostPaths.DataRoot, "rag")` for packaged/portable/test modes and `%LOCALAPPDATA%\PortalAIHost\rag\` (or `LocalState\rag\`, normalised via one `HostPaths.RagRoot` property so unpackaged, packaged, portable, and test modes are deterministic and never leak into real user data during tests).

### 2.2 Storage Layout Inside `<RagRoot>`
```
<RagRoot>/
  rag.db                  SQLite (SQLCipher) database: WAL mode, foreign_keys=ON, secure_delete=ON
  rag.db-wal / -shm       SQLite WAL sidecars (truncated on folder/file removal)
  rag.key                 32-byte random database key protected with Windows DPAPI (DataProtectionScope.CurrentUser)
  rag.lock                Single-writer advisory lock for index maintenance
```
- **Encryption at rest:** Matches `AIPortal.Documents/Storage/IndexStore.cs` (`SQLCipher` with a DPAPI `CurrentUser` key, verified via `PRAGMA cipher_version;`, fail-closed on missing/unreadable key). `ASSUMPTION`: PortalAIHost adds the same SQLCipher bundle used by `AIPortal` (`SQLitePCLRaw.bundle_e_sqlcipher`); if plain SQLite is used for a lightweight test harness, production builds must still fail closed when encryption is unavailable.
- **No plaintext copies of user files:** Only extracted text chunks, FTS5 tokens, int8-quantised vectors, and file metadata (path, size, mtime, SHA-256, page count) are stored in `rag.db`. Original files are never copied or staged.

### 2.3 Strict Read-Only Guarantees on User Files
1. **File open flags:** Every read of a user file MUST go through a single guarded helper (mirroring `AIPortal.Documents/Common.cs` `UserFile.OpenRead`):
   - `FileMode.Open`
   - `FileAccess.Read`
   - `FileShare.ReadWrite | FileShare.Delete` (so Word, Excel, PDF readers, and sync clients are never blocked or conflicted)
   - `FileOptions.SequentialScan`
2. **Zero write/delete/rename APIs in indexing code:** The indexing assembly (`Portal.AiHost.Rag` or `Portal.AiHost.Core.Rag`) must never call `File.Write*`, `File.Move`, `File.Delete`, `File.SetAttributes`, `Directory.CreateDirectory`, or `Directory.Delete` on any path outside `<RagRoot>`.
3. **Protected / forbidden roots:** Adding a folder rejects (`400 rag_folder_invalid`):
   - `<RagRoot>`, `<DataRoot>`, or any parent/child overlapping Host's own data root or models store folder.
   - Drive roots (`C:\`), Windows system directories (`%WINDIR%`, `%ProgramFiles%`, `%ProgramFiles(x86)%`, `%ProgramData%`), and recycle bins (`$RECYCLE.BIN`).
   - Symbolic links, directory junctions, or cloud-placeholder directories.
4. **Remove folder from index:** `DELETE /host/rag/folders/{id}` (and the UI button **"Remove folder from index"**) deletes **only** rows in `rag.db` (`chunk_fts`, `chunk`, `file`, `folder`) followed by `PRAGMA wal_checkpoint(TRUNCATE);`. The user's folder and files on disk are never touched.

---

## 3. OneDrive & Cloud Placeholder Protection (Zero Hydration)

Opening a OneDrive Files On-Demand placeholder file (even read-only) triggers Windows Cloud Filter (`cldflt.sys`) to download the file from the cloud ("hydration"), consuming bandwidth, disk space, and surprising the user. Host MUST prevent hydration by inspecting attributes **strictly from directory enumeration metadata** (`FileSystemEnumerable` / `WIN32_FIND_DATA`) before any `FileStream` is ever opened.

### 3.1 Attribute & Reparse-Point Guard (Grounded in `AIPortal.Documents/Scanning/ScanRules.cs`)
Define and check these Win32 file attributes:
- `FileAttributes.Offline` (`0x00001000`)
- `RecallOnOpen` = `(FileAttributes)0x00040000` (`FILE_ATTRIBUTE_RECALL_ON_OPEN`)
- `RecallOnDataAccess` = `(FileAttributes)0x00400000` (`FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS`)
- `FileAttributes.ReparsePoint` (`0x00000400`)

**Decision rules (pure, unit-testable, zero filesystem side effects):**
1. **Cloud placeholder check (`IsCloudPlaceholder`):**
   - If `(attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0` → **SKIP** with reason `cloud_placeholder`. Never open the file.
2. **Reparse point check:**
   - If `(attributes & FileAttributes.ReparsePoint) != 0`:
     - If the entry is a symlink, junction, or mount point (`LinkTarget != null` or reparse tag is `IO_REPARSE_TAG_SYMLINK` / `IO_REPARSE_TAG_MOUNT_POINT`) → **SKIP** with reason `symlink` (prevents directory loops and escaping the user's chosen root).
     - If the entry carries a cloud reparse tag (`IO_REPARSE_TAG_CLOUD*`, `0x9000001A`–`0x9000F01A`) AND any of `Offline | RecallOnOpen | RecallOnDataAccess` is set (or `Pinned` is absent and `Unpinned` is set when offline) → **SKIP** with reason `cloud_placeholder`.
     - Hydrated local files inside a synced OneDrive folder (where `ReparsePoint` is set by `cldflt.sys` for sync state, `LinkTarget == null`, and `Offline | RecallOnOpen | RecallOnDataAccess` are all `0`) **are** readable locally without hydration and may be indexed.
     - `ASSUMPTION`: For maximum safety on unknown third-party cloud providers (Dropbox Smart Sync, iCloud Drive, Box Drive) that set `ReparsePoint` without `RecallOnDataAccess`, Host may additionally check `GetFileAttributesEx` / reparse tag allow-list; any unrecognised reparse tag on a file is skipped with reason `reparse_point` rather than opened.
3. **Directory traversal:**
   - Never enter directories that are links (`LinkTarget != null`), `Hidden`, `System`, or `IsCloudPlaceholder(attrs)`.
4. **TOCTOU re-check:**
   - Immediately before `UserFile.OpenRead(path)`, re-read `File.GetAttributes(path)` (which queries metadata without hydrating). If `IsCloudPlaceholder` is now true (e.g. user clicked "Free up space" in Explorer between scan and extract), abort immediately and mark the file `cloud_placeholder`.

---

## 4. Indexing, Extraction, Chunking & Hybrid Search Pipeline

Grounded in `AIPortal.Documents` (`PdfExtractor`, `Chunker`, `Int8Quantizer`, `IndexStore`, `SearchService`) and `AIPortal/docs/SPEC-GAPS.md` (Spec/Standards Reader).

### 4.1 Supported File Types & Limits
| Extension(s) | Extractor | Citation Coordinates | Notes |
|---|---|---|---|
| `.pdf` | `UglyToad.PdfPig` (word bounding-box grouping, drops hidden/off-page words) | `page` (1-based) + `clause` / `heading` (PDF outline + numbered clause pattern) | Password-protected PDFs skipped (`password_protected`). Large PDFs (>2,000 pages) indexed in resumable 200-page slices (`file.indexed_pages`). Scanned/empty pages counted (`empty_pages`). `ASSUMPTION`: Optional local OCR via `Windows.Data.Pdf` + `Windows.Media.Ocr` is gated behind a per-folder or global setting (off by default in Wave A MVP, or opt-in) so indexing stays fast. |
| `.docx` | OpenXML paragraph/heading/table reader (read-only ZIP stream) | `heading` / section path (+ page break estimate when present) | Never modifies archive. |
| `.txt`, `.md`, `.csv`, `.json`, `.xml`, `.yaml`, `.log`, source code (`.cs`, `.py`, `.ts`, `.js`, etc.) | UTF-8 streaming line reader | `heading` (Markdown `#` headings) + `line_start` / `line_end` (1-based) | Binary-sniff guard skips files with NUL bytes in first 8 KiB. |
| `.rtf`, `.html`, `.htm`, `.eml` | Plain-text strip / `MimeKit` read-only parser | `heading` / email `Subject` + `line_start` / `line_end` | `ASSUMPTION`: `.xlsx` and `.pptx` sheet/slide extractors follow in a minor follow-up if not in Wave A cut. |

**Store-safe extractor licences:** All extractors used in Wave A carry Store-compatible permissive licences (`UglyToad.PdfPig`: **Apache-2.0**; `DocumentFormat.OpenXml`: **MIT**; `MimeKit`: **MIT**; UTF-8/plain-text/HTML readers: first-party code; optional OCR: Windows OS `Windows.Data.Pdf` + `Windows.Media.Ocr`; encrypted index: existing Store-shipped `SQLitePCLRaw.bundle_e_sqlcipher`). No GPL, AGPL, or non-commercial extractor dependencies are used.

**Default safety limits (matching `AIPortal.Documents`):**
- `MaxFileBytes`: 200 MiB per file (skip reason `too_large`).
- `MaxTotalCharsPerSlice`: 8,000,000 characters per 200-page PDF slice (prevents OOM on malformed files).
- `Hidden` and `System` files skipped by default.
- Per-folder user exclude patterns (glob syntax, e.g. `*.tmp, ~$*, node_modules`).

### 4.2 Chunking & Clause Detection
Grounded in `AIPortal.Documents/Indexing/Chunker.cs`:
- **Sizing:** `ChunkOptions.ForModel(embeddings.max_input_tokens)` using Host's conservative 3 characters per token estimate (matching `api-v1.md` §4): default `TargetChars = 1050` (~350 tokens), `OverlapChars = 180` (~60 tokens), `MaxChars = 1400`.
- **Boundary preservation:** Cut at paragraph or sentence edges; **never** merge across a PDF `page` change or a `heading` / `clause` change.
- **Line tracking:** For line-oriented files (`.txt`, `.md`, code, `.csv`, `.json`), record exact 1-based `line_start` and `line_end` per chunk.
- **Clause / section extraction (for AI Portal Spec/Standards Reader):**
  - Extract PDF document outline (bookmarks) and match normative heading patterns (`Clause 5.2.3`, `Section 4.1`, `Annex A`, `Table 12`, `5.2.3 Title`) at paragraph start.
  - Carry the active clause heading across page/slice boundaries until a new heading at the same or higher level appears.
  - Store `heading` (e.g. `Clause 5.2.3 — Minimum reinforcement`) on every chunk row so both `Page` and `Heading` are always preserved together.

### 4.3 Embeddings & Int8 Vector Storage
- **Internal embeddings pipeline:** Indexing calls Host's own active embedding model (the same model exposed on `POST /v1/embeddings` and `GET /host/capabilities` → `embeddings`) using `X-Portal-Priority: batch` semantics and respecting `embeddings.max_batch_inputs` (default 64) and `embeddings.max_input_tokens` (default 512).
- **Quantisation:** Vectors from `/v1/embeddings` are L2-normalised floats. Quantise to `sbyte[]` + `float scale` using `Int8Quantizer` (`768 dims = 768 bytes + 4 bytes`), keeping memory and disk footprint ~4× smaller with negligible recall loss.
- **Model provenance:** Store `embedding_model_id` and `embedding_dims` in `meta`. Per `api-v1.md` §6 (`/v1/embeddings`), vectors from different models must **never** be compared. If the user switches the active embedding model in Host:
  - Search returns `409 rag_reindex_required` (or degrades to keyword-only when caller passes `allow_keyword_fallback: true`).
  - UI displays a clear `"Needs re-index (embedding model changed)"` status chip and a one-click **Re-index** action.
- **Chunk hash reuse:** When a file is edited, compare `SHA-256(chunk.text)` against `GetVectorsByHash(fileId)` and reuse existing vectors for unchanged chunks so edits re-embed only modified paragraphs.

### 4.4 SQLite Schema (`rag.db`)
Grounded in `AIPortal.Documents/Storage/IndexStore.cs` (`SchemaVersion = 4` patterns) plus line/clause/feedback extensions:

| Table | Columns & Key Invariants |
|---|---|
| `folder` | `id INTEGER PRIMARY KEY` (monotonic high-water mark in `meta.folder_id_high`, never reused), `path TEXT NOT NULL UNIQUE`, `label TEXT`, `include_sub INTEGER NOT NULL DEFAULT 1`, `exclude_patterns TEXT`, `watch_enabled INTEGER NOT NULL DEFAULT 1`, `status TEXT NOT NULL` (`new`/`indexing`/`ready`/`paused`/`error`/`unavailable`), `last_error TEXT`, `added_utc INTEGER NOT NULL`, `last_indexed_utc INTEGER`, `owner_app_id TEXT` (null if added in Host UI) |
| `file` | `id INTEGER PRIMARY KEY`, `folder_id INTEGER NOT NULL REFERENCES folder(id) ON DELETE CASCADE`, `rel_path TEXT NOT NULL`, `size INTEGER NOT NULL`, `mtime_ticks INTEGER NOT NULL`, `sha256 TEXT`, `state TEXT NOT NULL` (`pending`/`done`/`error`/`skipped`), `skip_reason TEXT`, `error TEXT`, `pages INTEGER NOT NULL DEFAULT 0`, `empty_pages INTEGER NOT NULL DEFAULT 0`, `indexed_pages INTEGER NOT NULL DEFAULT 0`, `missing_since_utc INTEGER`, `retries INTEGER NOT NULL DEFAULT 0`, `UNIQUE(folder_id, rel_path)` |
| `chunk` | `id INTEGER PRIMARY KEY AUTOINCREMENT` (never reused so citations never point to wrong text), `file_id INTEGER NOT NULL REFERENCES file(id) ON DELETE CASCADE`, `ordinal INTEGER NOT NULL`, `page INTEGER`, `heading TEXT`, `line_start INTEGER`, `line_end INTEGER`, `text TEXT NOT NULL`, `text_hash TEXT NOT NULL`, `vec BLOB NOT NULL`, `scale REAL NOT NULL` |
| `chunk_fts` | `VIRTUAL TABLE USING fts5(heading, text, tokenize='unicode61 remove_diacritics 2')` with `secure-delete=1` (SQLite ≥ 3.42) so removed folders leave zero searchable words behind |
| `rag_feedback` | `id TEXT PRIMARY KEY`, `created_utc INTEGER NOT NULL`, `app_id TEXT NOT NULL`, `query_hash TEXT NOT NULL`, `rating TEXT NOT NULL` (`up`/`down`/`wrong_source`), `reason TEXT`, `folder_id INTEGER`, `file_id INTEGER`, `chunk_id INTEGER`, `rel_path TEXT`, `cited_page INTEGER`, `cited_heading TEXT`, `corrected_chunk_id INTEGER`, `note TEXT` |
| `meta` | `key TEXT PRIMARY KEY`, `value TEXT NOT NULL` (`schema_version`, `folder_id_high`, `embedding_model_id`, `embedding_dims`) |

Indexes: `chunk_file(file_id)`, `chunk_file_heading(file_id, heading)`, `file_folder_sha(folder_id, sha256)`, `feedback_chunk(chunk_id)`.

### 4.5 Hybrid Search & Ranking Algorithm
Grounded in `AIPortal.Documents/Search/SearchService.cs`:
1. **Vector leg:** Embed query via active embedding model (`interactive` priority), compute SIMD dot-product (`Int8Quantizer.Dot`) over in-memory vector cache (reloaded automatically when `ChunkVersion` increments), filter `score >= 0.20` (`MinSimilarity`), take top 40 (`VectorCandidates`).
2. **Keyword leg (FTS5 BM25):** Build safe quoted FTS5 query (`BuildFtsQuery`) plus **dotted clause-identifier boost** (`5.2.3`, `Annex A`, `Table 12`) matched against `chunk.heading` and `chunk_fts.heading`, take top 40 (`KeywordCandidates`).
3. **Reciprocal Rank Fusion (RRF):**
   $$\text{score}(c) = \frac{1}{k + r_{\text{vec}}(c)} + \frac{1}{k + r_{\text{kw}}(c)} + b_{\text{clause}}(c) + b_{\text{fb}}(c)$$
   where $k = 60$ (`RrfK`), $b_{\text{clause}}$ boosts exact clause-number matches in `heading`, and $b_{\text{fb}}$ applies bounded local feedback adjustment (Section 7).
4. **Relative relevance floor:** Keep only hits whose vector similarity or BM25 score reaches at least `0.55` (`RelativeFloor`) of the top hit on that leg, preventing noisy filler chunks from entering the prompt.
5. **Deduplication & packing:** Return up to `top_k` (default 8, max 20; Spec Reader typically requests 12–16), ordered by descending fused score then ascending `chunk_id`.

### 4.6 Incremental Re-Index & `FileSystemWatcher` Rules
- **Startup reconciliation:** On Host start, perform a lightweight metadata walk (zero file opens for unchanged `(size, mtime_ticks)` pairs) for each enabled folder.
- **Live watcher (`FileSystemWatcher`):** One watcher per active folder (`IncludeSubdirectories` matching `folder.include_sub`, `NotifyFilters.FileName | DirectoryName | LastWrite | Size`), with a **2-second per-path debounce** so rapid saves (e.g. Word/PDF export) coalesce into one incremental index update.
- **Rename / move preservation:** When a new path appears with a matching `sha256` of a recently missing file in the same folder, call `MoveFile` (updates `rel_path`, preserves `chunk` rows and vectors without re-embedding).
- **Missing-file grace period:** Files that disappear temporarily (e.g. removable drive or atomic editor swap) are marked `missing_since_utc` and pruned from `rag.db` only after a grace window (default 15 minutes, or immediately on explicit re-index).
- **Background courtesy (Host ease-off integration):**
  - Indexing runs at low priority (`BackgroundPriorityScope`) and yields immediately when `GET /host/performance` reports `eased_off_now != null` (`app_busy`, `fullscreen`, `gpu_busy`, `battery`) or when an `interactive` chat request is active in the Host queue.
  - Respects Host's memory budget (`GET /host/status` → `memory`) and stops cleanly on `CancellationToken` / Host shutdown.
  - Disk floor: pauses indexing if `<RagRoot>` drive has `< 512 MiB` free (`ASSUMPTION`: matches Host's `disk` health check warning/fail thresholds in `api-v1.md` §6).

---

## 5. Local HTTP API Contract (`127.0.0.1` Loopback)

Follows every convention in `PortalAIHost/docs/api-v1.md`:
- **Transport:** HTTP/1.1 on `127.0.0.1:<port>` (and `[::1]:<port>`). UTF-8 JSON bodies (`Content-Type: application/json`).
- **Guards:** Requests with an `Origin` header are refused (`403 forbidden_origin`). Valid `Host` header required. Body size capped by `limits.max_request_bytes` (default 4 MiB).
- **Standard headers:** Honours `Authorization: Bearer pah_...`, `X-Portal-Priority`, `X-Portal-Deadline-Ms`, `X-Portal-Context-Tokens`, `X-Portal-Client-Request-Id`; returns `X-Portal-Request-Id`, `X-Portal-Queue-Ms`, `X-Portal-Model`, `X-Portal-Capabilities-Revision`.
- **Additive versioning:** Clients ignore unknown fields and unknown enum values.

### 5.1 Authentication & Scoped Permissions
Grounded in `src/Portal.AiHost.Core/Auth/AuthModels.cs` (`StoredClient`, `StoredAppControl`, `StoredToolToken.Scopes`), `ApiPipeline.cs`, and `docs/api-v1.md` §3:

- **Per-paired-app bearer token (NOT `app_id` header auth):** Every `/host/rag/*` HTTP call on loopback MUST carry a **per-paired-app bearer token** (`Authorization: Bearer pah_...`) issued when the user explicitly approves that app via `POST /host/auth/requests` (`TokenCrypto` + `ClientRegistry`, bound to the calling process's `CallerIdentity` via `ICallerIdentityResolver`). Supplying an `app_id` header (or `X-Portal-App-Id`) without a valid paired bearer token is **never** accepted and always fails closed with `401 auth_required`. Each token is scoped to one paired app (`OwnerKey`), so one app cannot spoof another app's `app_id` or inherit its RAG permissions.

- **New scopes:**
  - `rag.read` — allows `GET /host/rag/folders`, `GET /host/rag/folders/{id}`, `POST /host/rag/search`, `POST /host/rag/query`, and `POST /host/rag/feedback`.
  - `rag.manage` — allows `POST /host/rag/folders`, `POST /host/rag/folders/{id}/reindex`, and `DELETE /host/rag/folders/{id}` (implies `rag.read`).
- **Requesting scopes (additive on `POST /host/auth/requests`):**
  ```json
  {
    "app_id": "com.mindthaapp.lifeportal",
    "app_name": "LifePortal",
    "app_version": "1.0.0",
    "reason": "Search and cite your local bills, receipts, and warranties",
    "scopes": ["rag.read"]
  }
  ```
  - If `scopes` is omitted (existing apps), the token receives base inference scopes only — **never** `rag.read` or `rag.manage` automatically.
  - The Host approval dialog explicitly lists requested folder-index scopes in plain language (e.g. `"Search your indexed folders"` / `"Add and remove indexed folders"`).
  - Existing approved apps can be granted or revoked `rag.read` / `rag.manage` at any time on Host's **Apps** page (`StoredAppControl.RagAccess`: `none` | `read` | `manage`, defaulting to `none` on upgrade so downgrades/upgrades fail closed).
  - Tool tokens (`StoredToolToken.Scopes`) support `rag.read` and `rag.manage` through the same scope check.
  - **Loopback-only in Wave A:** Paired LAN/relay device tokens receive `403 rag_scope_required` (`details.reason: "local_only"`).

### 5.2 Discovery in `GET /host/capabilities` and `GET /host/status`
- `GET /host/capabilities`:
  - Adds `"rag"` to `endpoints` when Local Folder RAG is available.
  - Adds a `"rag"` section:
    ```json
    "rag": {
      "available": true,
      "indexed_folders": 3,
      "total_chunks": 14820,
      "embedding_model_id": "embed-small-q8",
      "reindex_required": false,
      "max_top_k": 20,
      "supports_clause_citations": true,
      "supports_line_citations": true,
      "scopes_granted": ["rag.read"]
    }
    ```
- `GET /host/status`:
  - Adds optional `"rag": { "state": "idle", "indexing_folders": 0, "queued_files": 0 }` (`state` is `idle`, `indexing`, `paused`, `reindex_required`, or `disabled`).

### 5.3 Endpoints

#### `POST /host/rag/folders` (`rag.manage`)
Registers a local folder for read-only indexing.
- **Request:**
  ```json
  {
    "path": "C:\\Users\\Alex\\Documents\\Standards",
    "label": "Building Standards",
    "include_subfolders": true,
    "exclude_patterns": ["*.tmp", "~$*"],
    "watch_enabled": true
  }
  ```
- **Response (`201 Created`, `Location: /host/rag/folders/{id}`):**
  ```json
  {
    "id": "rf_12",
    "path": "C:\\Users\\Alex\\Documents\\Standards",
    "label": "Building Standards",
    "include_subfolders": true,
    "exclude_patterns": ["*.tmp", "~$*"],
    "watch_enabled": true,
    "status": "indexing",
    "stats": {
      "files_total": 0,
      "files_indexed": 0,
      "files_skipped_cloud": 0,
      "files_skipped_other": 0,
      "files_failed": 0,
      "chunks": 0,
      "index_bytes": 0
    },
    "added_at": "2026-12-07T15:30:00Z",
    "last_indexed_at": null
  }
  ```
- **Validation:** Rejects non-existent paths (`400 rag_folder_invalid`), duplicate/already-indexed path (`409 rag_folder_exists`), system/Host roots, symlinks, or cloud-placeholder directories (`400 rag_folder_invalid`).

#### `GET /host/rag/folders` (`rag.read`)
Lists all indexed folders, their live status, counts, and total RAG storage size.
- **Response (`200 OK`):**
  ```json
  {
    "object": "list",
    "storage_bytes": 48234496,
    "embedding_model_id": "embed-small-q8",
    "reindex_required": false,
    "data": [ { "id": "rf_12", "...": "..." } ]
  }
  ```

#### `GET /host/rag/folders/{id}` (`rag.read`)
Returns one folder's status, progress (`progress`: 0.0–1.0 while indexing), skipped cloud-placeholder count, and recent per-file errors (file name + error code only, never content). Returns `404 rag_folder_not_found` for unknown IDs.

#### `POST /host/rag/folders/{id}/reindex` (`rag.manage`)
Triggers an incremental re-scan (default) or full re-embed (`{ "full": true }`). Returns `202 Accepted` with the updated folder object.

#### `DELETE /host/rag/folders/{id}` (`rag.manage`)
Removes the folder and all of its file/chunk/FTS5 rows from `rag.db` only. **Never touches the user's folder or files on disk.**
- **Response:** `204 No Content` (or `404 rag_folder_not_found`).

#### `POST /host/rag/search` (`rag.read`)
Runs offline hybrid search (int8 vector + SQLite FTS5 BM25 + RRF + clause boost) without invoking the chat model. Ideal for LifePortal provenance lookup and AI Portal's "Why these sources?" / citation preview.
- **Request:**
  ```json
  {
    "query": "minimum fire door resistance clause 5.2.3",
    "folder_ids": ["rf_12"],
    "top_k": 10,
    "min_similarity": 0.2,
    "relative_floor": 0.55,
    "allow_keyword_fallback": false,
    "file_extensions": [".pdf", ".md"]
  }
  ```
  - `folder_ids`: optional array; omitted or empty searches all indexed folders.
  - `top_k`: 1–20 (default 8).
- **Response (`200 OK`):**
  ```json
  {
    "object": "rag.search_result",
    "embedding_model_id": "embed-small-q8",
    "mode": "hybrid",
    "vector_matches": 28,
    "keyword_matches": 14,
    "hits": [
      {
        "chunk_id": 4821,
        "folder_id": "rf_12",
        "file_path": "C:\\Users\\Alex\\Documents\\Standards\\BS-9999.pdf",
        "rel_path": "BS-9999.pdf",
        "file_name": "BS-9999.pdf",
        "page": 42,
        "clause": "Clause 5.2.3",
        "line_start": null,
        "line_end": null,
        "citation_label": "BS-9999.pdf, p. 42, Clause 5.2.3",
        "text": "5.2.3 Fire-resisting doorsets shall achieve a minimum rating of FD30S...",
        "score": 0.0321,
        "vector_score": 0.81,
        "keyword_score": 11.4
      }
    ]
  }
  ```

#### `POST /host/rag/query` (`rag.read`)
Runs hybrid retrieval + token budgeting (`/host/tokenize` internals) + grounded completion via Host's active chat model (`/v1/chat/completions` internals), returning an answer with numbered `[n]` inline citations mapped to structured `citations[]`.
- **Request:**
  ```json
  {
    "query": "What is the minimum fire door resistance in clause 5.2.3?",
    "folder_ids": ["rf_12"],
    "top_k": 12,
    "mode": "spec_reader",
    "stream": true,
    "max_tokens": 1024,
    "temperature": 0.1,
    "history": [
      { "role": "user", "content": "..." },
      { "role": "assistant", "content": "..." }
    ]
  }
  ```
  - `mode`: `"standard"` (default), `"spec_reader"` (strict normative verb preservation `shall`/`should`/`may`/`must not`, units/tolerances, lists unretrieved cross-references), or `"life_admin"` (dates, amounts, vendors, renewal cutoffs).
  - `stream`: `true` streams SSE (`Content-Type: text/event-stream`) using Host's `: portal` progress comments (`queued`, `loading`, `started`), an initial `rag.citations` event with the retrieved `citations[]`, incremental token deltas, and a final `rag.done` event (with `uncited`, `not_found`, `usage`, `query_id`) followed by `data: [DONE]`.
- **Non-streaming Response (`200 OK`):**
  ```json
  {
    "id": "ragq_7b2e1a9c4d",
    "object": "rag.query_result",
    "model": "qwen3-30b-a3b-q4km",
    "answer": "Under Clause 5.2.3, fire-resisting doorsets shall achieve a minimum rating of FD30S [1].",
    "not_found": false,
    "uncited": false,
    "citations": [
      {
        "index": 1,
        "chunk_id": 4821,
        "folder_id": "rf_12",
        "file_path": "C:\\Users\\Alex\\Documents\\Standards\\BS-9999.pdf",
        "rel_path": "BS-9999.pdf",
        "file_name": "BS-9999.pdf",
        "page": 42,
        "clause": "Clause 5.2.3",
        "line_start": null,
        "line_end": null,
        "citation_label": "BS-9999.pdf, p. 42, Clause 5.2.3",
        "excerpt": "5.2.3 Fire-resisting doorsets shall achieve a minimum rating of FD30S..."
      }
    ],
    "usage": { "prompt_tokens": 1820, "completion_tokens": 34, "total_tokens": 1854 }
  }
  ```
  - **Refusal / honesty rules:** When retrieval yields zero hits above `relative_floor`, Host does **not** fabricate an answer; it returns `not_found: true` with an empty `citations` list and a clear message (`"No matching passages were found in the selected folders."`). If the chat model responds without referencing any `[n]` citation, Host sets `uncited: true` so the client UI can show `"Not based on your folders"`.

#### `POST /host/rag/feedback` (`rag.read`)
Records local user feedback on a cited answer (Section 7).
- **Request:**
  ```json
  {
    "query_id": "ragq_7b2e1a9c4d",
    "rating": "wrong_source",
    "reason": "wrong_page",
    "chunk_id": 4821,
    "corrected_chunk_id": 4829,
    "note": "Clause 5.2.3 continues on page 43"
  }
  ```
- **Response:** `201 Created` `{ "id": "fb_9a1c..." }`.

### 5.4 Error Codes (Additive to `api-v1.md` §5)
All errors use the standard `api-v1.md` §5 JSON envelope `{ "error": { "message", "type", "code", "param", "retry_after_ms", "details" } }`:

| HTTP | `code` | `type` | Retry? | Meaning |
|---|---|---|---|---|
| 400 | `rag_folder_invalid` | `invalid_request_error` | no | Path missing, system/Host root, symlink, or cloud-only placeholder directory (`param: "path"`). |
| 403 | `rag_scope_required` | `permission_error` | no | Caller token lacks `rag.read` or `rag.manage` (or caller is a remote device; `details.required_scope`). |
| 404 | `rag_folder_not_found` | `not_found_error` | no | No indexed folder with that `id`. |
| 409 | `rag_folder_exists` | `conflict_error` | no | That folder path is already indexed (`details.folder_id`). |
| 409 | `rag_reindex_required` | `conflict_error` | no | Active embedding model differs from stored vectors (`details.stored_model`, `details.active_model`). |
| 503 | `no_model` | `unavailable` | no | Existing code: `details.kind` is `"embedding"` (for search/indexing) or `"chat"` (for `/host/rag/query`). |
| 403 | `app_paused` | `permission_error` | no | Existing code: user paused this app in Host. |
| 429 | `queue_full` | `rate_limit_error` | yes | Existing code: app queue full. |
| 504 | `deadline_exceeded` | `timeout` | no | Existing code: `X-Portal-Deadline-Ms` elapsed. |

### 5.5 Consumer Integration Notes: LifePortal & AI Portal Spec Reader
1. **LifePortal (`com.mindthaapp.lifeportal`, grounded in `LifePortal/docs/SPEC.md`):**
   - Requests `scopes: ["rag.read"]` (and optionally `rag.manage` if the user enables "Index my LifePortal Vault in Portal AI Host").
   - Uses `POST /host/rag/search` to let users ask questions across their filed bills, warranties, and letters (`<VaultRoot>/<Year>/<Category>/...`) with exact `file_path` + `page` provenance jump into LifePortal's document preview drawer.
   - Uses `POST /host/rag/query` (`mode: "life_admin"`) for natural-language queries ("When does my boiler warranty expire?") while keeping LifePortal's deterministic regex/SQLite FTS5 fallback when Host is unavailable.
2. **AI Portal Spec / Standards Reader (`com.mindthaapp.aiportal`, grounded in `AIPortal/docs/SPEC-GAPS.md`):**
   - Requests `scopes: ["rag.read", "rag.manage"]` so users can either share Host's indexed folders or register standards folders once.
   - Uses `POST /host/rag/search` with `top_k: 16` and dotted-clause lookup (`5.2.3`, `Annex A`, `Table 12`) to populate `SourcePreview`, `"Why these sources?"`, and clickable `[1, 2]` citations formatted as `"{FileName}, p. {Page}, {Heading}"` (never hiding `Heading` when `Page` is present).
   - Uses `POST /host/rag/query` with `mode: "spec_reader"` for normative-verb-preserving answers and cross-reference tracking.

### 5.6 Admin Control Pipe Extensions (`\\.\pipe\PortalAIHost.Control.<UserSID>`)
For `PortalAIHost.App` (internal, never exposed over HTTP):
- `rag.folders.list`, `rag.folders.add`, `rag.folders.remove`, `rag.folders.reindex`, `rag.folders.pause`, `rag.folders.resume`
- `rag.query.stream` / `rag.query.cancel` (for the in-Host "Chat with your folders" experience in `TryItPage`)
- `rag.feedback.record`, `rag.feedback.list`, `rag.feedback.clear`
- Push event: `event.rag_progress` `{ folder_id, status, files_done, files_total, files_skipped_cloud, index_bytes, message? }`

---

## 6. UI in `PortalAIHost.App`

Grounded in `src/PortalAIHost.App/Pages/` (`HomePage`, `ModelsPage`, `AppsPage`, `DevicesPage`, `TryItPage`, `SettingsPage`, `WhatsNewPage`, `AboutPage`) and Portal UI rules.

### 6.1 Navigation & Surfaces
1. **Folders page (`FoldersPage.xaml`, new nav item in `MainWindow`):**
   - **Header bar:** Short title (`"Folders"`), total index storage pill (`"46 MB used"`), and primary **`Add folder`** button (opens WinUI `FolderPicker`).
   - **Status banner (conditional):**
     - If no embedding model is installed: inline `InfoBar` with action **`Get embedding model`** (deep-links to `ModelsPage` filtered to embeddings).
     - If embedding model changed: `InfoBar` `"Embedding model changed"` with **`Re-index all`**.
   - **Folder list cards:** Each card shows:
     - Folder display name + shortened path (full path in `ToolTipService.ToolTip`).
     - Status badge (`Indexed`, `Indexing 42%`, `Paused`, `Needs re-index`, `Unavailable`) + thin `ProgressBar` while indexing.
     - Compact metrics strip: `"128 files · 14 cloud-only skipped · 18 MB"` (tooltip explains: `"Cloud-only OneDrive files are skipped and never downloaded"`).
     - Actions: **`Re-index`**, **`Pause` / `Resume`**, and **`Remove folder from index`** (trash/remove icon + verb label).
   - **Remove confirmation dialog:**
     - Title: `"Remove folder from index?"`
     - Content: `"This removes only the search index for '<Folder>'. Your files and folder on disk are never touched."`
     - Primary button: **`Remove from index`**; Secondary: **`Cancel`**.
   - **Warm empty state:** `"No folders indexed yet"` + **`Add folder`** button.
2. **Try it page (`TryItPage.xaml`):**
   - Adds a compact **`Use my folders`** toggle + folder-scope dropdown (`All folders` or one indexed folder) beside the prompt bar.
   - Answers render clickable `[n]` citation pills (`BS-9999.pdf, p. 42, Clause 5.2.3`) that open a side excerpt flyout showing the chunk text and an **`Open file`** button (opens read-only in default viewer).
   - Uncited / not-found answers show a subtle `"Not based on your folders"` chip.
3. **Apps page (`AppsPage.xaml`):**
   - Per-app detail row displays the app's Folder RAG permission (`Off` / `Read only` / `Manage folders`) so the user can change or revoke it at any time.

### 6.2 Copy, Localisation (20 Locales), and Accessibility
- **Labels & tooltips only:** Every button, toggle, and badge uses short imperative labels (1–4 words); explanatory text lives in `ToolTipService.ToolTip` and `AutomationProperties.HelpText` — never multi-sentence inline paragraphs on cards.
- **20 locales (`src/PortalAIHost.App/Strings/<locale>/Resources.resw`):**
  - All new UI strings MUST be added to all 20 shipped locales: `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
  - **`.resw` middle-block rule:** Insert new `<data>` entries in the middle of the existing `<data>` block (never appending past the closing `</root>` or disturbing the header/schema), preserving UTF-8 BOM and valid XML.
- **Accessibility:**
  - Every interactive control has a localised `AutomationProperties.Name` and (where helpful) `AutomationProperties.HelpText`.
  - Decorative `FontIcon` elements set `AutomationProperties.AccessibilityView="Raw"`.
  - `ScrollViewer` sets `IsTabStop="False"` **only** when the page contains unconditional keyboard-focusable controls inside it.
  - Indexing state transitions and folder removals announce via `AutomationPeer` (`LiveSetting="Polite"`).
  - Full keyboard access (`Tab`, `Enter`, `Escape`, `Delete` on focused folder card opening the confirmation dialog), `ar-SA` RTL mirroring, and ≥ 4.5:1 text contrast in Light, Dark, and High Contrast themes.

---

## 7. Feedback & Learning

Satisfies the fleet-wide feedback and self-improvement standard:

### 7.1 Per-Answer Feedback Controls
Every cited RAG answer (in `TryItPage` and via `POST /host/rag/feedback` for LifePortal / AI Portal) provides:
- **Thumbs up** (`rating: "up"`) — confirms helpful retrieval and citation accuracy.
- **Thumbs down** (`rating: "down"`) — optional reason picker (`not_relevant`, `incomplete`, `too_slow`, `other`).
- **"Wrong source / citation"** (`rating: "wrong_source"`) — dedicated one-click action with structured reason (`wrong_page`, `wrong_file`, `outdated_file`, `missed_clause`, `unsupported_claim`) and optional **"Pick correct excerpt"** selector from the top candidate chunks.

### 7.2 Local-First Self-Improvement Loop
- All feedback records are stored locally in `<RagRoot>\rag.db` (`rag_feedback` table) — never uploaded automatically.
- **Local re-ranking effect (bounded & deterministic):**
  - Chunks repeatedly marked `wrong_source` for similar query hashes receive a small negative ranking adjustment $b_{\text{fb}} \in [-0.008, 0]$ so noisy boilerplate pages (headers, tables of contents, disclaimers) rank lower on future queries.
  - Chunks confirmed via `up` or `corrected_chunk_id` receive a small positive boost $b_{\text{fb}} \in [0, +0.006]$ for matching query/clause patterns.
  - Adjustments are strictly bounded so they never override a strong exact clause or keyword match, and vanish immediately when the user clears learning data.

### 7.3 Settings > Feedback & Learning & Global Feedback
- **Settings > Feedback & learning** (new section in `SettingsPage.xaml`):
  - Toggle: **`Use local feedback to improve search ranking`** (on by default).
  - Summary counter: `"12 helpful · 3 wrong source corrections stored locally"`.
  - Viewable list of recent local feedback entries (timestamp, file name, page/clause, reason) with per-item delete and **`Clear all learning data`** (with confirmation; wipes `rag_feedback` rows only).
- **Global "Send feedback" entry** (in Settings / Help):
  - Types: `Idea`, `Problem`, `Praise`.
  - Optional app-window-only screenshot (`PrintWindow` on Host's own HWND — never full screen).
  - Preview screen showing the exact payload before sending via the existing opt-out Sentry user-feedback channel.
  - **Strict document privacy:** File paths, document excerpts, and query text are **never** included in any outbound feedback report unless the user explicitly ticks **`Include this example`** on that single item.

---

## 8. Test Plan

Every implementation PR on `fleet/host-local-rag` must ship automated xUnit tests covering all 7 areas below:

1. **Read-Only Verification (`RagReadOnlyProofTests`):**
   - Index a temp folder containing `.pdf`, `.docx`, `.txt`, `.md` files with read-only attributes set.
   - Run full add → index → search → query → incremental re-index → remove-from-index cycle.
   - Assert every user file's `LastWriteTimeUtc`, `CreationTimeUtc`, byte length, `FileAttributes`, and `SHA-256` hash are bit-for-bit identical before and after, and that zero extra files were created inside the user folder.
2. **OneDrive / Cloud Placeholder Skip (`RagCloudPlaceholderTests`):**
   - Unit-test `ScanRules.IsCloudPlaceholder` and `EvaluateFile` for every combination of `RecallOnDataAccess` (`0x00400000`), `RecallOnOpen` (`0x00040000`), `Offline`, `ReparsePoint` + symlink/junction, and hydrated synced file.
   - Integration test using a fake/intercepted file opener (`IFileOpener`) verifying that files flagged `RecallOnDataAccess`, `RecallOnOpen`, or `Offline` are recorded as `files_skipped_cloud` and that `OpenRead` is **called 0 times** (zero hydration).
3. **Citation Page, Clause & Line Accuracy (`RagCitationTests`):**
   - Fixture multi-page PDF with clauses (`Clause 5.2.3`, `Annex A`) and a Markdown/text file with numbered lines.
   - Verify `Chunker` never merges across page or heading boundaries, `SearchService` boosts exact dotted clause `5.2.3` above general matches, `citation_label` preserves both `p. {Page}` and `{Heading}`, and line-oriented files report exact `line_start` / `line_end`.
   - Verify `not_found: true` when no hits pass `RelativeFloor`, and `uncited: true` when the chat model omits `[n]` markers.
4. **Incremental Update, Move Preservation & Delete-from-Index Isolation (`RagIncrementalTests`):**
   - Edit one paragraph of a file → verify unchanged chunks reuse vectors via `GetVectorsByHash`.
   - Rename/move a file within an indexed folder → verify `MoveFile` preserves chunk IDs and vectors without re-embedding.
   - Call `DELETE /host/rag/folders/{id}` → verify all `folder`, `file`, `chunk`, and `chunk_fts` rows are gone, FTS5 search returns 0 hits (`secure-delete`), folder ID is not reused on next add, and the user's folder and files on disk remain completely untouched.
   - Switch active `embedding_model_id` → verify `409 rag_reindex_required` and clean recovery after `POST /host/rag/folders/{id}/reindex`.
5. **Auth Scope & Loopback Security Enforcement (`RagAuthScopeTests`):**
   - Request with an `app_id` header (e.g. `X-Portal-App-Id`) and no valid per-paired-app `Authorization: Bearer pah_...` token → `401 auth_required`.
   - Token without RAG scopes → `403 rag_scope_required` on all `/host/rag/*` routes.
   - Token with `rag.read` only → `200` on `GET /host/rag/folders`, `POST /host/rag/search`, `POST /host/rag/query`, `POST /host/rag/feedback`; `403 rag_scope_required` on `POST /host/rag/folders`, `DELETE /host/rag/folders/{id}`, `POST /host/rag/folders/{id}/reindex`.
   - Revoked token → `401 token_revoked`; paused app → `403 app_paused`; request with `Origin` header → `403 forbidden_origin`; paired LAN device token → `403 rag_scope_required` (`local_only`).
6. **Feedback & Learning Loop (`RagFeedbackTests`):**
   - Record `up`, `down`, and `wrong_source` feedback; verify persistence in `rag_feedback`, bounded ranking adjustment on subsequent `POST /host/rag/search`, and complete wipe on `Clear all learning data`.
   - Verify outbound feedback serializer strips file paths, queries, and excerpts unless `include_example` is explicitly true.
7. **Localisation & UI Build (`LocalizationTests` + `PortalAIHost.App` x64 build):**
   - All 20 `Resources.resw` files parse as valid XML with UTF-8 BOM, identical key sets, and matching format placeholders.
   - `PortalAIHost.App` compiles cleanly for x64 with zero warnings/errors.
