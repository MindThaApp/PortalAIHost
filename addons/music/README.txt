Music and stems add-on (personal build only).

Runs ACE-Step (music) and Demucs 4 / 6 stems through PyTorch in one Python worker. The weights are non-commercial,
so this add-on is never part of the Store package, the signed catalogue or git. A packaged Host ignores
PORTAL_MUSIC_ADDON and PORTAL_CUSTOM_MODELS for music.

Install:   .\install-music-addon.ps1 -Target D:\PortalPrivate\music-addon -Lock .\requirements.lock.txt
Models:    <Target>\models\<id>\  (or PORTAL_CUSTOM_MODELS\<id>\ for Demucs)
           ace-step-v1       the ACE-Step checkpoint folder
           htdemucs          demucs repository layout (htdemucs.yaml and the .th files); htdemucs_6s for six stems
           then:  <Target>\venv\Scripts\python.exe -m portal_music describe <folder> <id> <music|stems> non_commercial
           which hashes the files and writes model.json (it never replaces an existing one).
Run:       set PORTAL_MUSIC_ADDON=<Target> and start the Host. Capabilities show music and stems as ready.

Protocol: one JSON object per line. Commands: probe, generate, extend, loop, separate, cancel, unload, quit.
Events: ready, probe, progress, output, done, cancelled, unloaded, error.
The worker reads sources only from the work folder the Host names, and writes only new 32-bit float WAV files there.

Tests: python -I -m unittest discover -s tests   (uses the built-in self-test backend, no torch needed)

KNOWN-UNVERIFIED (not run on real hardware yet)
- The real ACE-Step and Demucs weights have never been loaded by this worker. Everything above was tested with the
  built-in self-test backend only (no torch). Real generation, stem separation, timings and memory use are unmeasured.
- The arguments the ACE-Step backend passes for extend (and loop) were written from the model's documentation and
  memory, not checked against a running model. Expect to adjust them on first real use.
- The model.json hashes, the installer's pinned requirements and the idle-unload behaviour with a real GPU model
  are untested outside the self-test backend.
