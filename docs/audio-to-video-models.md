# Audio-to-video models: what exists, what runs here

Status: research note for apps that want a picture made from a soundtrack (for example a voice director).
Nothing below is installed, downloaded or run by the host today. `GET /host/video/fit` reports
`audio_to_video: false` for every catalogue model, and that stays true until a model on this list has been run
end to end on a host and added to the catalogue.

## In this repository today

- No catalogue model takes audio as an input. The five Wan video entries are text, first-frame, first/last-frame or
  reference-picture models.
- The local video engine (stable-diffusion.cpp, Vulkan) is not installed in the personal build, and its supported
  families are the Wan text/picture models. None of the models below is known to load in it.
- The cloud backend sends a ComfyUI workflow plus input pictures (`CloudRenderRequest`). An audio input would be a new
  field and a new provider workflow; today it cannot carry sound.

## Candidates (from public model cards; not verified on this host)

Take size and licence from the model card when pinning; the numbers here are rough.

| Model family | What it does | Size class | Fits 8 GB (RX 6600)? | Where it could run |
|---|---|---|---|---|
| Wan 2.2 S2V (speech-to-video) | Picture + speech to a talking clip, text steers the scene | 14B | No: far beyond 8 GB even quantised | Cloud GPU only |
| Wan-based talking-avatar adapters (MultiTalk, OmniAvatar) | Picture + speech to a talking person | 14B base plus adapter | No | Cloud GPU only |
| Classic talking-head models (SadTalker, Hallo family) | One face picture + speech to lip-synced head | small to mid | Possibly, but they run on CUDA/PyTorch, not in this host's engine | Cloud GPU (ComfyUI workflow); local would need a new engine |
| Joint audio+video generators (for example LTX-2, Ovi) | Make picture and sound together from text; they do not follow a given soundtrack | large | No for local | Cloud GPU only |

## Honest summary for an app

- Local audio-to-video on an 8 GB card: none that this host can run. Do not offer it.
- Cloud: only the speech-to-video and talking-avatar families follow a given soundtrack. They are 14B-class, so a
  render costs real GPU time; the host's per-job and per-day dollar caps and `spent_this_month_usd` apply.
- To support one, the host needs: an audio upload on the job request, a provider workflow for the chosen model, a
  catalogue entry with pinned licence and SHA-256, a timed run, and then `audio_to_video: true` on that row.
  Until all of that exists, an app should treat audio-to-video as unavailable and fall back to text or picture
  video with the soundtrack mixed in afterwards.
