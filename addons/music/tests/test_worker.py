import json
import os
import struct
import subprocess
import sys
import tempfile
import types
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)

from portal_music import models, wavio  # noqa: E402
from portal_music.backends.acestep_backend import AceStepBackend  # noqa: E402
from portal_music.protocol import Job  # noqa: E402


def make_model(root, mid="selftest-music", kind="music", supports=None):
    folder = os.path.join(root, mid)
    os.makedirs(folder)
    with open(os.path.join(folder, "weights.bin"), "wb") as f:
        f.write(b"x" * 100)
    models.write_model_json(folder, mid, kind, "non_commercial", supports or {"generate": True})
    return folder


class Worker:
    def __init__(self):
        env = dict(os.environ, PORTAL_MUSIC_SELFTEST="1", PYTHONPATH=HERE)
        self.p = subprocess.Popen([sys.executable, "-m", "portal_music"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, text=True, env=env, cwd=HERE)
        self.ready = self.read()  # ready

    def send(self, obj):
        self.p.stdin.write(json.dumps(obj) + "\n")
        self.p.stdin.flush()

    def read(self):
        return json.loads(self.p.stdout.readline())

    def events_until_end(self):
        out = []
        while True:
            e = self.read()
            out.append(e)
            if e["event"] in ("done", "error", "cancelled"):
                return out

    def close(self):
        self.send({"op": "quit"})
        self.p.wait(10)


class WorkerTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        self.work = os.path.join(self.root, "work")
        os.makedirs(self.work)
        self.w = Worker()

    def tearDown(self):
        self.w.close()
        self.tmp.cleanup()

    def cmd(self, folder, mid="selftest-music", **kw):
        d = {"op": "generate", "job": "j1", "model": mid, "model_dir": folder, "work_dir": self.work, "prompt": "calm",
             "duration_s": 1, "roles": ["mix"], "seed": 3}
        d.update(kw)
        return d

    def test_generate_writes_float_wav(self):
        folder = make_model(self.root)
        self.w.send(self.cmd(folder))
        ev = self.w.events_until_end()
        self.assertEqual(ev[-1]["event"], "done")
        out = [e for e in ev if e["event"] == "output"]
        self.assertEqual([o["role"] for o in out], ["mix"])
        rate, ch, data = wavio.read_wav(os.path.join(self.work, out[0]["file"]))
        self.assertEqual((rate, ch), (8000, 2))
        self.assertAlmostEqual(len(data) / 2 / rate, 1.0, places=2)

    def test_progress_never_leaves_range(self):
        folder = make_model(self.root)
        self.w.send(self.cmd(folder, roles=["mix", "variation_2"], count=2))
        ev = self.w.events_until_end()
        for e in ev:
            if e["event"] == "progress":
                self.assertTrue(0 <= e["fraction"] <= 1)
        self.assertEqual(len([e for e in ev if e["event"] == "output"]), 2)

    def test_loop_length_follows_bars_and_bpm(self):
        folder = make_model(self.root)
        self.w.send(self.cmd(folder, op="loop", bars=2, bpm=120))
        ev = self.w.events_until_end()
        out = [e for e in ev if e["event"] == "output"][0]
        rate, ch, data = wavio.read_wav(os.path.join(self.work, out["file"]))
        self.assertAlmostEqual(len(data) / 2 / rate, 4.0 - 0.05, places=1)  # 2 bars of 4 beats at 120 bpm, less the seam fade

    def test_extend_keeps_source_then_adds(self):
        folder = make_model(self.root)
        src = os.path.join(self.work, "src.wav")
        wavio.write_wav(src, wavio.array("f", [0.1] * 16000), 8000, 2)  # 1 second stereo
        self.w.send(self.cmd(folder, op="extend", source=src, duration_s=2))
        ev = self.w.events_until_end()
        out = [e for e in ev if e["event"] == "output"][0]
        rate, ch, data = wavio.read_wav(os.path.join(self.work, out["file"]))
        self.assertAlmostEqual(len(data) / 2 / rate, 3.0, places=2)

    def test_separate_makes_one_file_per_stem(self):
        folder = make_model(self.root, "selftest-stems", "stems", {"vocals": True, "drums": True})
        src = os.path.join(self.work, "src.wav")
        wavio.write_wav(src, wavio.array("f", [0.2] * 16000), 8000, 2)
        self.w.send(self.cmd(folder, "selftest-stems", op="separate", source=src, stems=["vocals", "drums"], roles=["vocals", "drums"]))
        ev = self.w.events_until_end()
        self.assertEqual([e["role"] for e in ev if e["event"] == "output"], ["vocals", "drums"])

    def test_remake_matches_source_duration_and_leaves_source_untouched(self):
        folder = make_model(self.root, supports={"generate": True, "remake": True})
        src = os.path.join(self.work, "src.wav")
        wavio.write_wav(src, wavio.array("f", [0.15] * 24000), 8000, 2)  # 1.5 s stereo
        with open(src, "rb") as f:
            before = f.read()
        self.w.send(self.cmd(folder, op="remake", source=src, strength=0.6))
        ev = self.w.events_until_end()
        self.assertEqual(ev[-1]["event"], "done")
        out = [e for e in ev if e["event"] == "output"][0]
        rate, ch, data = wavio.read_wav(os.path.join(self.work, out["file"]))
        self.assertAlmostEqual(len(data) / 2 / rate, 1.5, places=2)
        with open(src, "rb") as f:
            self.assertEqual(f.read(), before)

    def test_remake_output_depends_on_source_and_strength(self):
        folder = make_model(self.root, supports={"generate": True, "remake": True})
        src_a = os.path.join(self.work, "src_a.wav")
        src_b = os.path.join(self.work, "src_b.wav")
        wavio.write_wav(src_a, wavio.array("f", [0.05] * 16000), 8000, 2)
        wavio.write_wav(src_b, wavio.array("f", [0.45] * 16000), 8000, 2)

        self.w.send(self.cmd(folder, job="r1", op="remake", source=src_a, strength=0.2, seed=4))
        out1 = [e for e in self.w.events_until_end() if e["event"] == "output"][0]
        self.w.send(self.cmd(folder, job="r2", op="remake", source=src_a, strength=0.8, seed=4))
        out2 = [e for e in self.w.events_until_end() if e["event"] == "output"][0]
        self.w.send(self.cmd(folder, job="r3", op="remake", source=src_b, strength=0.8, seed=4))
        out3 = [e for e in self.w.events_until_end() if e["event"] == "output"][0]

        _, _, d1 = wavio.read_wav(os.path.join(self.work, out1["file"]))
        _, _, d2 = wavio.read_wav(os.path.join(self.work, out2["file"]))
        _, _, d3 = wavio.read_wav(os.path.join(self.work, out3["file"]))
        self.assertNotEqual(list(d1), list(d2))
        self.assertNotEqual(list(d2), list(d3))

    def test_ready_advertises_version_2_and_remake(self):
        self.assertEqual(self.w.ready["version"], 2)
        self.assertIn("remake", self.w.ready["ops"])

    def test_remake_without_source_or_bad_strength_refused(self):
        folder = make_model(self.root, supports={"generate": True, "remake": True})
        self.w.send(self.cmd(folder, op="remake"))
        self.assertEqual(self.w.events_until_end()[-1]["event"], "error")
        src = os.path.join(self.work, "src.wav")
        wavio.write_wav(src, wavio.array("f", [0.1] * 16000), 8000, 2)
        self.w.send(self.cmd(folder, op="remake", source=src, strength=1.5))
        self.assertEqual(self.w.events_until_end()[-1]["event"], "error")

    def test_source_outside_work_folder_refused(self):
        folder = make_model(self.root)
        outside = os.path.join(self.root, "other.wav")
        wavio.write_wav(outside, wavio.array("f", [0.0] * 100), 8000, 2)
        self.w.send(self.cmd(folder, op="extend", source=outside))
        self.assertEqual(self.w.events_until_end()[-1]["event"], "error")

    def test_tampered_weights_refused(self):
        folder = make_model(self.root)
        with open(os.path.join(folder, "weights.bin"), "wb") as f:
            f.write(b"y" * 100)
        self.w.send(self.cmd(folder))
        last = self.w.events_until_end()[-1]
        self.assertEqual(last["event"], "error")

    def test_error_codes_and_no_prompt_echo(self):
        folder = make_model(self.root)
        self.w.send(self.cmd(folder, prompt="__oom__ secret words"))
        last = self.w.events_until_end()[-1]
        self.assertEqual(last["code"], "insufficient_memory")
        self.assertNotIn("secret", json.dumps(last))

    def test_cancel(self):
        folder = make_model(self.root)
        self.w.send(self.cmd(folder, prompt="__slow__"))
        self.w.read()  # first event
        self.w.send({"op": "cancel"})
        self.assertEqual(self.w.events_until_end()[-1]["event"], "cancelled")
        # nothing was written
        self.assertEqual(os.listdir(self.work), [])

    def test_existing_output_is_never_replaced(self):
        folder = make_model(self.root)
        clash = os.path.join(self.work, "w_j1_1.wav")
        with open(clash, "wb") as f:
            f.write(b"keep")
        self.w.send(self.cmd(folder))
        self.assertEqual(self.w.events_until_end()[-1]["event"], "error")
        with open(clash, "rb") as f:
            self.assertEqual(f.read(), b"keep")

    def test_non_json_lines_ignored(self):
        self.w.p.stdin.write("hello\n")
        self.w.send({"op": "probe"})
        self.assertEqual(self.w.read()["event"], "probe")


class ModelTests(unittest.TestCase):
    def test_make_loop_shortens_by_fade(self):
        data = wavio.array("f", [0.5] * (2 * 8000))
        self.assertLess(len(wavio.make_loop(data, 8000, 2)), len(data))

    def test_bad_files_rejected(self):
        with tempfile.TemporaryDirectory() as t:
            with open(os.path.join(t, "model.json"), "w") as f:
                json.dump({"id": "a", "kind": "music", "files": ["../x"]}, f)
            with self.assertRaises(ValueError):
                models.load_model_json(t)

    def test_read_wav_info_limits_data_size_to_remaining_file_bytes(self):
        with tempfile.TemporaryDirectory() as t:
            # 1. Open-ended pipe WAV (data size = 0xFFFFFFFF): 2.5 s at 8000 Hz stereo float32.
            open_ended = os.path.join(t, "pipe.wav")
            wavio.write_wav(open_ended, wavio.array("f", [0.1] * 40000), 8000, 2)
            with open(open_ended, "r+b") as f:
                f.seek(40)
                f.write(struct.pack("<I", 0xFFFFFFFF))
            self.assertEqual(wavio.read_wav_info(open_ended), (8000, 2, 20000))
            self.assertAlmostEqual(wavio.wav_duration_s(open_ended), 2.5, places=4)

            # 2. Zero data size returns 0 frames even if bytes follow.
            zero = os.path.join(t, "zero.wav")
            wavio.write_wav(zero, wavio.array("f", [0.1] * 1600), 8000, 2)
            with open(zero, "r+b") as f:
                f.seek(40)
                f.write(struct.pack("<I", 0))
            self.assertEqual(wavio.read_wav_info(zero), (8000, 2, 0))

            # 3. Too-large data size (truncated WAV) clamps to remaining file bytes.
            too_large = os.path.join(t, "truncated.wav")
            wavio.write_wav(too_large, wavio.array("f", [0.1] * 400), 8000, 2)  # 200 frames = 1600 bytes
            with open(too_large, "r+b") as f:
                f.seek(40)
                f.write(struct.pack("<I", 1_000_000))
            self.assertEqual(wavio.read_wav_info(too_large), (8000, 2, 200))

            # 4. Odd data chunk size and odd preceding chunk size.
            odd = os.path.join(t, "odd.wav")
            fmt = struct.pack("<HHIIHH", wavio.PCM_FORMAT, 1, 8000, 16000, 2, 16)
            junk = b"JUNK" + struct.pack("<I", 3) + b"abc\x00"  # 3-byte chunk + 1 pad byte
            data = b"data" + struct.pack("<I", 5) + b"\x00" * 5
            with open(odd, "wb") as f:
                f.write(b"RIFF" + struct.pack("<I", 4 + 8 + len(fmt) + len(junk) + len(data)) + b"WAVE")
                f.write(b"fmt " + struct.pack("<I", len(fmt)) + fmt + junk + data)
            self.assertEqual(wavio.read_wav_info(odd), (8000, 1, 2))


class _StubAceStepPipeline:
    calls = []
    init_kwargs = []

    def __init__(self, *, checkpoint_dir, dtype, torch_compile, cpu_offload, overlapped_decode):
        self.init_kwargs.append({
            "checkpoint_dir": checkpoint_dir,
            "dtype": dtype,
            "torch_compile": torch_compile,
            "cpu_offload": cpu_offload,
            "overlapped_decode": overlapped_decode,
        })

    def __call__(self, *, audio_duration, prompt, lyrics, infer_step, guidance_scale, scheduler_type,
                 cfg_type, omega_scale, manual_seeds, batch_size, save_path, format,
                 task=None, src_audio_path=None, repaint_start=None, repaint_end=None,
                 audio2audio_enable=False, ref_audio_input=None, ref_audio_strength=None):
        self.calls.append({
            "audio_duration": audio_duration,
            "prompt": prompt,
            "lyrics": lyrics,
            "infer_step": infer_step,
            "guidance_scale": guidance_scale,
            "scheduler_type": scheduler_type,
            "cfg_type": cfg_type,
            "omega_scale": omega_scale,
            "manual_seeds": manual_seeds,
            "batch_size": batch_size,
            "save_path": save_path,
            "format": format,
            "task": task,
            "src_audio_path": src_audio_path,
            "repaint_start": repaint_start,
            "repaint_end": repaint_end,
            "audio2audio_enable": audio2audio_enable,
            "ref_audio_input": ref_audio_input,
            "ref_audio_strength": ref_audio_strength,
        })
        wavio.write_wav(save_path, wavio.array("f", [0.2] * 1600), 8000, 2)
        return [save_path]


class AceStepBackendTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.work = os.path.join(self.tmp.name, "work")
        self.model_dir = os.path.join(self.tmp.name, "model")
        os.makedirs(self.work)
        os.makedirs(self.model_dir)
        _StubAceStepPipeline.calls.clear()
        _StubAceStepPipeline.init_kwargs.clear()
        self.pkg = types.ModuleType("acestep")
        self.mod = types.ModuleType("acestep.pipeline_ace_step")
        self.mod.ACEStepPipeline = _StubAceStepPipeline
        self.pkg.pipeline_ace_step = self.mod

    def tearDown(self):
        self.tmp.cleanup()

    def _run_backend(self, req):
        backend = AceStepBackend()
        job = Job(mock.MagicMock(is_set=lambda: False))
        with mock.patch.dict(sys.modules, {"acestep": self.pkg, "acestep.pipeline_ace_step": self.mod}):
            with mock.patch("portal_music.runtime.free_vram_bytes", return_value=12 * 1024**3), \
                 mock.patch("portal_music.protocol.emit"):
                backend.load({}, self.model_dir, job)
                return backend.run(req, job)

    def test_remake_passes_audio2audio_enable_and_all_expected_arguments(self):
        src = os.path.join(self.work, "source.wav")
        wavio.write_wav(src, wavio.array("f", [0.1] * 40000), 8000, 2)  # 2.5 s
        read_paths = []
        orig_read_wav = wavio.read_wav

        def spy_read_wav(path):
            read_paths.append(path)
            return orig_read_wav(path)

        req = {
            "op": "remake",
            "work_dir": self.work,
            "source": src,
            "duration_s": 2.5,
            "prompt": "80s synth-pop",
            "bpm": 120,
            "key": "F# minor",
            "lyrics": "neon lights",
            "instrumental": False,
            "strength": 0.7,
            "seed": 11,
            "roles": ["mix", "variation_2"],
        }
        with mock.patch("portal_music.wavio.read_wav", side_effect=spy_read_wav):
            results = self._run_backend(req)

        self.assertEqual([r.role for r in results], ["mix", "variation_2"])
        self.assertEqual(len(_StubAceStepPipeline.calls), 2)
        c1, c2 = _StubAceStepPipeline.calls
        self.assertEqual(c1["task"], "audio2audio")
        self.assertIs(c1["audio2audio_enable"], True)
        self.assertEqual(c1["ref_audio_input"], src)
        self.assertAlmostEqual(c1["ref_audio_strength"], 0.7)
        self.assertAlmostEqual(c1["audio_duration"], 2.5)
        self.assertEqual(c1["prompt"], "80s synth-pop, 120 BPM, F# minor")
        self.assertEqual(c1["lyrics"], "neon lights")
        self.assertEqual(c1["infer_step"], 60)
        self.assertEqual(c1["guidance_scale"], 15.0)
        self.assertEqual(c1["scheduler_type"], "euler")
        self.assertEqual(c1["cfg_type"], "apg")
        self.assertEqual(c1["omega_scale"], 10.0)
        self.assertEqual(c1["manual_seeds"], "11")
        self.assertEqual(c2["manual_seeds"], "12")
        self.assertEqual(c1["batch_size"], 1)
        self.assertEqual(c1["format"], "wav")
        self.assertTrue(c1["save_path"].startswith(self.work))
        self.assertIsNone(c1["src_audio_path"])
        self.assertIsNone(c1["repaint_start"])
        self.assertIsNone(c1["repaint_end"])
        # S3: source WAV is never loaded into memory by read_wav during remake.
        self.assertNotIn(src, read_paths)

    def test_remake_caps_strength_so_steps_always_run(self):
        src = os.path.join(self.work, "source.wav")
        wavio.write_wav(src, wavio.array("f", [0.1] * 16000), 8000, 2)
        for asked, check in [(1.0, lambda s: self.assertGreaterEqual(int((1 - s) * 60), 1)),
                             (0.0, lambda s: self.assertEqual(s, 0.0)),
                             (None, lambda s: self.assertEqual(s, 0.5))]:
            _StubAceStepPipeline.calls.clear()
            req = {"op": "remake", "work_dir": self.work, "source": src, "duration_s": 1.0,
                   "prompt": "calm", "strength": asked, "seed": 1, "roles": ["mix"]}
            self._run_backend(req)
            c = _StubAceStepPipeline.calls[0]
            self.assertIs(c["audio2audio_enable"], True)
            check(c["ref_audio_strength"])

    def test_extend_uses_real_file_duration_when_data_size_is_open_ended(self):
        src = os.path.join(self.work, "pipe_source.wav")
        wavio.write_wav(src, wavio.array("f", [0.1] * 40000), 8000, 2)  # 2.5 s
        with open(src, "r+b") as f:
            f.seek(40)
            f.write(struct.pack("<I", 0xFFFFFFFF))
        read_paths = []
        orig_read_wav = wavio.read_wav

        def spy_read_wav(path):
            read_paths.append(path)
            return orig_read_wav(path)

        req = {
            "op": "extend",
            "work_dir": self.work,
            "source": src,
            "duration_s": 5.0,
            "prompt": "ambient",
            "seed": 7,
            "roles": ["mix"],
        }
        with mock.patch("portal_music.wavio.read_wav", side_effect=spy_read_wav):
            results = self._run_backend(req)

        self.assertEqual([r.role for r in results], ["mix"])
        c = _StubAceStepPipeline.calls[0]
        self.assertEqual(c["task"], "extend")
        self.assertIs(c["audio2audio_enable"], False)
        self.assertEqual(c["src_audio_path"], src)
        self.assertAlmostEqual(c["repaint_start"], 2.5, places=4)
        self.assertAlmostEqual(c["repaint_end"], 7.5, places=4)
        self.assertAlmostEqual(c["audio_duration"], 7.5, places=4)
        self.assertNotIn(src, read_paths)


if __name__ == "__main__":
    unittest.main()
