# Prompt Caching & Inference Performance Review (vs LM Studio / llama.cpp server)

## What Portal AI Host already does
1. **In-memory prompt reuse**: forwards `cache_prompt` to `llama-server` so multi-turn chats reuse the KV prefix in the active slot.
2. **Automatic Q8_0 KV quantisation**: `PlacementPlanner` switches `KvType` from `f16` to `q8_0` above `32_768` context tokens (`--cache-type-k` / `--cache-type-v`).
3. **Capability-gated llama-server flags**: probes supported flags before passing them so older/newer builds never fail to start.

## What we still miss vs LM Studio / llama.cpp server
1. **Disk-backed slot persistence (`--slot-save-path`)**: cold-starting a long system prompt or returning to a previous chat still re-prefills from scratch. Wiring `PromptCachePolicy.SlotSaveDirectory` + `PlanEvictions` into `LlamaServerProcess` and `HostSettings.PromptCacheMaxBytes` enables millisecond restore for prefixes >= 256 tokens.
2. **Prefix-aware slot routing**: tracking per-slot prefix block hashes avoids evicting a warm system-prompt slot when a one-off background request arrives.
3. **Flash Attention & KV RAM cap tuning**: explicit `-fa` safety gate (verified per GPU vendor/driver) and `-cram` cap prevent system-RAM spikes on 16 GB machines.
4. **Speculative decoding (draft model)**: optional small draft model for 1.5x–2.2x token/s speedup on memory-bandwidth-bound 30B+ models.
5. **Continuous batching & priority preemption**: ensuring interactive foreground chat preempts background batch/indexing jobs without dropping their KV state.
