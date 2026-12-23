import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)

from portal_music import models, wavio  # noqa: E402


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
        self.read()  # ready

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


if __name__ == "__main__":
    unittest.main()
