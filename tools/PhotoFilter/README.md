# Photo Filter (`photofilter`)

A command-line tool that finds your family's photos among tens of thousands of recovered pictures. It uses the face
analysis of Portal AI Host on this PC. Nothing leaves the PC: the tool only talks to the Host on `127.0.0.1`, has no
telemetry, and writes only to the folders you name.

**Your photos are never changed.** The tool only reads them. It never moves, renames or deletes anything in the photos
folders. In `copy` mode it makes new copies in a separate output folder, under a name that is free (`IMG_1.jpg`, then
`IMG_1 (2).jpg`), and checks each copy by size. It refuses an output folder inside a photos folder.

## What you need

- Portal AI Host installed, with its face models ready. The Host window shows when face analysis is available. If it is
  not, the tool says so (`faces.analyse` is not listed) and stops without doing anything.
- A folder for the cache, for example `D:\PhotoFilter\cache`, and one for the results, for example
  `D:\PhotoFilter\out`. Neither may be inside your photos folder, and neither may be `C:\Dev` or directly inside it.
  The check compares real locations, so a junction, symbolic link, `subst` drive, short (8.3) name or `\\localhost\C$`
  share that leads into a photos or people folder is refused too. A network path to this PC (its name, full name or any
  of its own IP addresses) is traced back to the local folder behind the share; if that cannot be done, or Windows cannot
  say where an existing folder really is, the folder is refused rather than trusted. A path on another server is fine.
- **Keep the cache private.** It holds the face embeddings of your family (a numeric fingerprint of every face) and the
  paths of every photo. Do not put it in OneDrive or any other synced or shared folder; the tool warns if you do.
- Only the Host on this PC is used. If `PORTAL_AI_HOST_URL` is set to anything that is not `127.0.0.1`, `localhost` or
  `[::1]`, the tool refuses to start, before it sends anything.
- **Strict Host address.** When you give a Host address (`--host-url http://127.0.0.1:<port>` or the environment variable
  `PORTAL_AI_HOST_URL`), ONLY that address is tried. The tool never falls back to the installed Host's discovery file or
  the default port, and never opens the installed Host for you. If nothing answers there it stops at once with exit code
  6: "The Host at <url> did not answer. Start the portable Host and try again." Before any access request it asks that
  address for `/host/ping`, checks that the answer comes from a Portal AI Host, and prints the first line
  `Using the Host at <url> (version X). Approve "Photo Filter" in THAT Host's window.` With the variable
  `PORTALPHOTOFILTER_STRICT_URL=1` set (for tests and end-to-end runs) the tool refuses to start without an address, and
  throws before any request if any other Host would be chosen.

Run the tool from a terminal. Below, `photofilter` stands for `photofilter.exe` (see "Building it" at the end).

## Steps

1. **Start Portal AI Host and approve the tool.** The first time, the tool asks the Host for access and the Host window
   asks "Photo Filter wants to use Portal AI Host. Allow?". Choose Allow. The access
   token is stored encrypted for your Windows user in `%LOCALAPPDATA%\PortalPhotoFilter`. Add `--no-token-file` to keep
   it in memory only (then you approve each run). The tool waits 5 minutes for your answer (`--approval-wait <seconds>`
   changes it, 1 to 3600) and then stops with a message. If the Host says a question from this tool is already waiting,
   allow or deny it in the Host window first. Host-side errors end the run with a short message and exit code 3, never
   with a stack trace.

2. **Index the photos** (the long step):

   ```
   photofilter index --photos D:\Recovered --cache D:\PhotoFilter\cache
   ```

   Add `--photos` more than once for more folders. It looks at `.jpg .jpeg .png .webp` (any letter case), skips files
   under 20 KB or over 64 MB, and tells you how many files of other types it ignored. Every 200 pictures it prints the
   speed and the time left. Press **Ctrl+C** to stop: nothing new is started, pictures being analysed get up to 10 seconds to finish (then their uploads are deleted again), a second
   Ctrl+C stops at once. Everything done so far is saved, and running the same command again
   carries on where it stopped. Pictures that have not changed (same path, size and time) are never analysed twice.
   Damaged pictures are normal on a recovered disk; they are listed in `failures.csv` in the cache folder and the run
   goes on. A picture the Host could not decode is remembered as damaged; anything else that failed (a dropped face, a
   busy Host, a read error) is tried again next run.

   Other options:

   - `--retry-failed`: also analyse again the pictures that failed for good (damaged or not a picture), for example
     after a file was repaired or the Host was updated.
   - `--face-model <id>`: use this face model of the Host. Without it the tool keeps the model already in the cache, if
     the Host still has it, and otherwise uses the Host's first face model. Results of a different model cannot be
     compared, so after a model change `index` analyses those pictures again and says how many. `cluster` and `match`
     warn when the cache holds several models and use only the main one. `match` also makes the reference photos again
     with the model of the photos if they were made with another one.
   - If the Host answers with another face model than it listed, the run stops with an error (exit code 6) and stores
     nothing for that picture. If analysing a picture again with a new model fails, its earlier result is kept.
   - Host options (`index` and `match` only; `cluster` and `status` never contact the Host): `--host-url`, `--no-token-file`,
     `--no-start`, `--approval-wait <seconds>`.
   - `--min-bytes`, `--max-bytes`, `--concurrency` (1 to 8, default 3).

   Online-only cloud files (OneDrive and similar placeholders) are not read, so nothing is downloaded; they are counted
   in the summary line. File names that are not valid text (unpaired surrogates, found on damaged disks) are skipped and
   listed in `failures.csv`.

3. **Look at who is in the photos.**

   ```
   photofilter cluster --cache D:\PhotoFilter\cache --out D:\PhotoFilter\clusters --mode copy
   ```

   This groups all faces into people-like groups. `clusters.csv` lists each group (size, and its five best photos with
   the face's position as `x y width height`). Every run writes into its own folder `<out>\run-YYYYMMDD-HHmmss\`. With
   `--mode copy` the best photos of the largest groups are copied into `cluster-0001`, `cluster-0002`, ... inside it
   (largest first). Open those folders to see who is who. Groups with fewer than
   `--min-faces` (default 5) faces are listed as `rare` and not copied.

4. **Make the people folders.** Create one folder per person, with 3 to 5 clear photos of that person each: front-facing,
   sharp, good light, ideally from different years. Copy a few from the cluster folders:

   ```
   D:\PhotoFilter\people\Mum\1.jpg  2.jpg  3.jpg
   D:\PhotoFilter\people\Dad\...
   D:\PhotoFilter\people\Sara\...
   ```

   If a reference photo shows several faces, the tool uses the largest one and says so. Prefer photos with only that
   person. It warns about a reference with no face. References below `--min-quality` are left out; if a person has
   none above it, the best one is used anyway, with a warning. The people folder is also protected: the cache remembers
   it, and no later command will accept it as a cache or output folder.

5. **Match, first as a list, then copy.**

   ```
   photofilter match --cache D:\PhotoFilter\cache --people D:\PhotoFilter\people --out D:\PhotoFilter\out
   photofilter match --cache D:\PhotoFilter\cache --people D:\PhotoFilter\people --out D:\PhotoFilter\out --mode copy
   ```

   The default `--mode list` writes only files: `matches.csv` (path, person, best score, face count, size, date),
   `unknown-faces.csv` (photos with a match that also show faces nobody named) and `summary.txt`. Check the numbers, then
   run again with `--mode copy`. A photo with several family members is copied into each person's folder under
   `<out>\<Person>\`, and keeps its original last-write time. Running `copy` again does not duplicate photos that are
   already there (the same size, a last-write time within 2 seconds and the same SHA-256 content, under the name or any
   `name (2)` variant). A different photo with the same name, size and time gets the next free `name (N)`.
   Result files that already exist are never replaced; new ones get `(2)`, `(3)`, ... in the name.

   Before each copy the original is compared with what the cache recorded. If its size or date changed, it is skipped
   (index again), and so are online-only cloud files and anything that would be written through a junction or link
   below `<out>`. Skipped photos are listed with the reason in `copy-log.csv`, which is written even when you stop with
   Ctrl+C part way through. Folders that are only OneDrive-style cloud folders (reparse points that are not junctions or
   symbolic links) are fine; only real junctions and symbolic links are refused. Each copy is made under a temporary
   name (`.pf-tmp-*.tmp`) that is listed in a manifest (`.pf-tmp-manifest-*.txt`) in the output folder. If a run was
   killed, the next `copy` run removes the temporary files named in a manifest that are older than an hour, and nothing
   else.

`photofilter status --cache D:\PhotoFilter\cache` shows how many pictures are indexed, how many have faces, the failures
and a time estimate for the rest.

## How long it takes

About 5 to 10 pictures per second from start to finish, so 100,000 pictures take roughly 3 to 6 hours. The Host analyses
one picture at a time, so extra speed has to come from the Host's hardware (a GPU helps). It is safe to stop and run again
at any time, and the later steps (cluster, match) take seconds to a few minutes, so you can try thresholds freely.

Keep the PC awake while it runs. If the Host closes, the tool stops with a message; start the Host and run the same
command again.

## Choosing the thresholds

Scores are the cosine similarity of two faces (1.0 = identical).

- `--threshold` (match, default **0.363**): the value recommended for the SFace model. The same person usually scores
  0.363 or more, different people usually score below 0.2. A face counts as a person if it reaches the threshold against
  any one reference photo **or** against the average of all references.
  - Too many wrong photos: raise it to 0.40 or 0.45.
  - Missing photos: lower it to 0.30 (expect some wrong ones, check `matches.csv` scores).
- `--min-quality` (default **0.3**): faces below this (small, blurred, turned away) are ignored. Lower it to 0.15 to look
  for faces in poorer photos; more misses are recovered, and more wrong matches appear.
- `--tie-margin` (match, default 0.05): a face that fits two people (for example siblings) goes to the best one, and to
  the other as well if it is within this many points.
- `--threshold` (cluster, default **0.45**): stricter than matching on purpose, so that different people are not merged.
  The same person may appear in two or three groups (for example child and adult photos); just use photos from each.

## What a miss looks like

- **Faces under about 2% of the picture's long side** are not found by the Host at all (tiny faces in wide shots).
- **Children and babies change a lot**: use a reference photo from each period, or several per person.
- **Profiles, sunglasses, masks, heavy blur, very dark photos** give low quality or no match.
- **A reference that is not the person's best face** (turned head, another person in the frame) lowers the scores of
  every photo. If a person gets few matches, replace weak references with 3 to 5 sharp, front-facing ones.
- A photo with the right person who does not show up in `matches.csv`: look at its score with a lower
  `--min-quality`/`--threshold`, or find it through `clusters.csv`.
- Pictures with no detectable face (landscapes, documents, faces too small) are never matched.

## Files and where they go

| Where | What |
|---|---|
| cache folder | `segment-000001.jsonl` ... (results, append-only, never edited), `failures.csv`. Contains face embeddings and photo paths: keep it private and out of OneDrive or other synced folders. |
| output folder (match) | `matches.csv`, `unknown-faces.csv`, `summary.txt`, `copy-log.csv` (copy mode), `<Person>\` copies |
| output folder (cluster) | `run-YYYYMMDD-HHmmss\` with `clusters.csv` and `cluster-0001\...` |
| `%LOCALAPPDATA%\PortalPhotoFilter` | The access token, encrypted for your Windows user. Delete it to sign out. |

Exit codes: 0 done, 2 wrong command line or unsafe folder, 3 Host not running / not allowed, 4 Host has no face analysis,
5 stopped with Ctrl+C, 6 the run failed or some copies failed (see `copy-log.csv`).

## Building it

```
dotnet publish tools/PhotoFilter -c Release -r win-x64 --self-contained false -o <dir>
```

Use a folder outside the repository for `<dir>` (for example under `%TEMP%` or a `builds` folder that is not committed).
It needs the .NET 10 runtime on the PC. Then run `<dir>\photofilter.exe`.

Tests (no Host or models needed; they use a fake Host on a loopback port and generated pictures in `%TEMP%`):

```
dotnet test --project tests/PhotoFilter.Tests
```
