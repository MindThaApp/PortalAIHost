import json
import os
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)

from portal_vision import models  # noqa: E402


def make_model(root, mid, task, engine="selftest", files=True):
    folder = os.path.join(root, mid)
    os.makedirs(folder)
    if files:
        with open(os.path.join(folder, "w.bin"), "wb") as f:
            f.write(b"x" * 50)
    models.write_model_json(folder, mid, task, engine, "non_commercial")
    return folder


class Worker:
    def __init__(self):
        env = dict(os.environ, PORTAL_VISION_SELFTEST="1", PYTHONPATH=HERE)
        self.p = subprocess.Popen([sys.executable, "-m", "portal_vision"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, text=True, env=env, cwd=HERE)
        self.read()

    def send(self, o):
        self.p.stdin.write(json.dumps(o) + "\n")
        self.p.stdin.flush()

    def read(self):
        return json.loads(self.p.stdout.readline())

    def close(self):
        self.send({"op": "quit"})
        self.p.wait(10)
        self.p.stdin.close()
        self.p.stdout.close()


class Tests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        self.img = os.path.join(self.root, "pic.png")
        open(self.img, "wb").write(b"not really a picture; the self-test never decodes")
        self.w = Worker()

    def tearDown(self):
        self.w.close()
        self.tmp.cleanup()

    def cmd(self, folder, mid, op, **kw):
        d = {"op": op, "model": mid, "model_dir": folder, "image": self.img}
        d.update(kw)
        return d

    def test_caption_and_ocr(self):
        cap = make_model(self.root, "cap1", "caption")
        ocr = make_model(self.root, "ocr1", "ocr")
        self.w.send(self.cmd(cap, "cap1", "caption", style="detailed", language="de"))
        e = self.w.read()
        self.assertEqual(e["event"], "result")
        self.assertIn("detailed", e["text"])
        self.assertIn("de", e["text"])
        self.w.send(self.cmd(ocr, "ocr1", "ocr"))
        e = self.w.read()
        self.assertEqual([l["text"] for l in e["lines"]], ["HELLO", "WORLD"])

    def test_task_mismatch_and_missing_picture(self):
        cap = make_model(self.root, "cap1", "caption")
        self.w.send(self.cmd(cap, "cap1", "ocr"))
        self.assertEqual(self.w.read()["code"], "model_not_installed")
        self.w.send(self.cmd(cap, "cap1", "caption", image=os.path.join(self.root, "none.png")))
        self.assertEqual(self.w.read()["code"], "decode_failed")

    def test_tampered_weights_refused(self):
        cap = make_model(self.root, "cap1", "caption")
        open(os.path.join(cap, "w.bin"), "wb").write(b"y" * 50)
        self.w.send(self.cmd(cap, "cap1", "caption"))
        self.assertEqual(self.w.read()["code"], "engine_error")

    def test_failure_does_not_echo_and_worker_survives(self):
        cap = make_model(self.root, "cap1", "caption")
        bad = os.path.join(self.root, "fail.png")
        open(bad, "wb").write(b"x")
        self.w.send(self.cmd(cap, "cap1", "caption", image=bad))
        e = self.w.read()
        self.assertEqual(e["code"], "engine_error")
        self.assertNotIn("fail.png", json.dumps(e))
        self.w.send(self.cmd(cap, "cap1", "caption"))
        self.assertEqual(self.w.read()["event"], "result")

    def test_cancel(self):
        cap = make_model(self.root, "cap1", "caption")
        slow = os.path.join(self.root, "slow.png")
        open(slow, "wb").write(b"x")
        self.w.send(self.cmd(cap, "cap1", "caption", image=slow))
        self.w.send({"op": "cancel"})
        self.assertEqual(self.w.read()["event"], "cancelled")

    def test_model_json_rejects_escape(self):
        f = os.path.join(self.root, "m")
        os.makedirs(f)
        json.dump({"id": "m", "task": "ocr", "engine": "rapidocr", "files": ["../x"]}, open(os.path.join(f, "model.json"), "w"))
        with self.assertRaises(ValueError):
            models.load_model_json(f)


if __name__ == "__main__":
    unittest.main()
