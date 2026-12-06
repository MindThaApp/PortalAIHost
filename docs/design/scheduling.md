# Scheduling: GPU slots and processor lanes (current behaviour)

Status: investigated 2026-12-06. Result: the code already keeps GPU-bound and processor-bound work apart, so this is
documentation only and no scheduler code changed.

## Mechanisms

1. `FairScheduler` (`Core/Scheduling`): one queue per scheduler kind, `DefaultSlots` = 1 slot each. A job waits only
   for its own kind. Interactive before batch, round-robin across apps, per-app priority and pause, 8 queued per app
   and 64 per host (`queue_full`), deadlines and cancel remove a queued job, a lease releases its slot on dispose
   (also on exception, because every caller uses `await using`). Chat gets `ParallelSlots` from the placement.
2. Semaphore gates inside services, for jobs that bypass the scheduler: `_upscaleGpuGate`, `_upscaleCpuGate`
   (image and video upscale), `_joinGate` (ffmpeg joins), `_frameGate` (2, last-frame extraction), and the vision
   service `_running` line.
3. Memory budget (`AiHostRuntime.Memory.cs`): loads reserve RAM and VRAM across every engine; a load that does not fit
   is refused. This is the only thing that couples different kinds.
4. `BatchSchedulePolicy` (battery, GPU load, overnight window) and the gaming pause gate batch work and pause video
   upscale at segment boundaries.

## Per work kind

| Work | Lane or slot | Runs at once | Waits for |
|---|---|---|---|
| Chat (and second chat slot) | scheduler kind `chat` (`chat.2`) | `ParallelSlots` of the placement (1 default) | other chat of the same slot |
| Embeddings | scheduler kind `embedding` | 1 | other embeddings |
| Transcription | scheduler kind `transcription` | 1 | other transcription |
| Speech / voice | scheduler kind `voice` | 1 | other voice jobs |
| Image generation, video generation | scheduler kind `generation` | 1 | other image/video/music jobs |
| Music and stems | scheduler kind `generation` (same slot) | 1 | image/video generation |
| External backends | scheduler kind `external:<backend>` | 1 per backend | same backend |
| Image and video upscale, GPU plan | `_upscaleGpuGate` | 1 | other GPU upscales |
| Image and video upscale, CPU plan | `_upscaleCpuGate` | 1 | other CPU upscales |
| Video joins (ffmpeg) | `_joinGate` | 1 | other joins |
| Last-frame extraction | `_frameGate` | 2 | other extractions |
| Vision: faces, picture/text embed, caption, OCR | `VisionService._running` | 1 | other vision requests (a few queue, rest `queue_full`) |

A CPU-only job never needs the GPU kind's slot: it is in its own queue or gate. When the GPU is busy a CPU job starts
at once if its own lane is free. The reverse is also true (a join does not delay a generation job).

## Findings

- No processor-bound job (ffmpeg join, CPU upscale, CPU transcription, CPU chat, CPU vision) can be blocked behind a
  GPU-bound job through the scheduler or the gates. No single global lock exists. So no code change was made.
- Different GPU kinds do not serialise against each other. Chat, embeddings, voice, transcription, generation and a
  GPU upscale can each run one job at the same time. The memory budget (and gaming pause and GPU-pressure rules) is
  what limits them, not a shared GPU slot. This is intentional for chat plus embeddings; it is the open point below.
- Ease-off and memory budget rules apply to every kind, since they sit in the load path and not in the lanes.

## Decided: GPU upscale keeps its own gate

Option A was chosen (Orchestrator, 2026-12-06): `hardware-backends-and-upscaling.md` section 5.4 now says what the code does. A
GPU-planned upscale takes `_upscaleGpuGate`, not the `generation` slot, so it can run beside an image or video job when the
memory plan allows. Options B (a `generation` lease for GPU upscale, about a day) and C (one host-wide GPU slot, not
recommended) stay on record below.

### Options considered

`hardware-backends-and-upscaling.md` section 5.4 says a GPU-planned upscale "takes the `generation` slot (shared with
image and video jobs)". The code does not do that: `_upscaleGpuGate` is separate, so a GPU upscale and an image or video
generation job can run together if the memory budget allows. Options:

| Option | Size | Notes |
|---|---|---|
| A. Keep as is, correct the section 5.4 text | 30 min | Relies on the memory plan; a very busy GPU may slow both |
| B. Make GPU upscale acquire a `generation` scheduler lease | 1 day | Touches job persistence of video upscale (resume, gaming pause while queued), queue caps and the queued-phase events; needs fake-job tests |
| C. A single host-wide GPU slot across all kinds | 2-3 days | Would stop chat and embeddings running together; touches the engine supervisor; not recommended |

Recommendation: A now, B only if owners see GPU contention in practice.
