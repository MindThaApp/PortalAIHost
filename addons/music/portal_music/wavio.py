"""32-bit float WAV reading and writing with the standard library only (the wave module cannot do float)."""
from __future__ import annotations

import os
import struct
import sys
from array import array

FLOAT_FORMAT = 3
PCM_FORMAT = 1
EXTENSIBLE = 0xFFFE


def read_wav_info(path: str) -> tuple[int, int, int]:
    """Reads only the WAV headers and returns (rate, channels, frames) without loading sample bytes."""
    with open(path, "rb") as f:
        head = f.read(12)
        if len(head) < 12 or head[:4] != b"RIFF" or head[8:12] != b"WAVE":
            raise ValueError("not a WAV file")
        fmt = None
        data_size = None
        while True:
            chunk = f.read(8)
            if len(chunk) < 8:
                break
            cid, size = chunk[:4], struct.unpack("<I", chunk[4:])[0]
            if cid == b"fmt ":
                fmt = f.read(size)
            elif cid == b"data":
                start = f.tell()
                f.seek(0, os.SEEK_END)
                remaining = max(0, f.tell() - start)
                data_size = min(size, remaining)
                break
            else:
                f.seek(size, os.SEEK_CUR)
            if size % 2:
                f.seek(1, os.SEEK_CUR)
    if fmt is None or data_size is None or len(fmt) < 16:
        raise ValueError("WAV file has no format or data")
    tag, channels, rate, _, _, bits = struct.unpack("<HHIIHH", fmt[:16])
    if tag == EXTENSIBLE and len(fmt) >= 26:
        tag = struct.unpack("<H", fmt[24:26])[0]
    if channels < 1 or rate < 1:
        raise ValueError("WAV file has no channels or rate")
    if not ((tag == FLOAT_FORMAT and bits == 32) or (tag == PCM_FORMAT and bits in (16, 24, 32))):
        raise ValueError("unsupported WAV format")
    width = bits // 8
    frames = data_size // (channels * width)
    return rate, channels, frames


def wav_duration_s(path: str) -> float:
    rate, _, frames = read_wav_info(path)
    return frames / rate


def read_wav(path: str) -> tuple[int, int, array]:
    """Returns (rate, channels, interleaved float samples). Accepts float32 and 16/24/32-bit PCM."""
    with open(path, "rb") as f:
        head = f.read(12)
        if len(head) < 12 or head[:4] != b"RIFF" or head[8:12] != b"WAVE":
            raise ValueError("not a WAV file")
        fmt = None
        data = None
        while True:
            chunk = f.read(8)
            if len(chunk) < 8:
                break
            cid, size = chunk[:4], struct.unpack("<I", chunk[4:])[0]
            if cid == b"fmt ":
                fmt = f.read(size)
            elif cid == b"data":
                data = f.read(size)
            else:
                f.seek(size, os.SEEK_CUR)
            if size % 2:
                f.seek(1, os.SEEK_CUR)
    if fmt is None or data is None or len(fmt) < 16:
        raise ValueError("WAV file has no format or data")
    tag, channels, rate, _, _, bits = struct.unpack("<HHIIHH", fmt[:16])
    if tag == EXTENSIBLE and len(fmt) >= 26:
        tag = struct.unpack("<H", fmt[24:26])[0]
    if channels < 1:
        raise ValueError("WAV file has no channels")
    if tag == FLOAT_FORMAT and bits == 32:
        out = array("f")
        out.frombytes(data[: len(data) // 4 * 4])
        if sys.byteorder == "big":
            out.byteswap()
    elif tag == PCM_FORMAT and bits in (16, 24, 32):
        out = array("f")
        width = bits // 8
        n = len(data) // width
        scale = float(1 << (bits - 1))
        for i in range(n):
            v = int.from_bytes(data[i * width:(i + 1) * width], "little", signed=True)
            out.append(v / scale)
    else:
        raise ValueError("unsupported WAV format")
    frames = len(out) // channels
    del out[frames * channels:]
    return rate, channels, out


def write_wav(path: str, samples: array, rate: int, channels: int) -> None:
    """Writes a float32 WAV. Creates a new file only: an existing file is never replaced."""
    data = array("f", samples)
    if sys.byteorder == "big":
        data.byteswap()
    raw = data.tobytes()
    header = b"RIFF" + struct.pack("<I", 36 + len(raw)) + b"WAVEfmt " + struct.pack(
        "<IHHIIHH", 16, FLOAT_FORMAT, channels, rate, rate * channels * 4, channels * 4, 32) + b"data" + struct.pack("<I", len(raw))
    with open(path, "xb") as f:  # exclusive create
        f.write(header)
        f.write(raw)


def duration_s(samples: array, rate: int, channels: int) -> float:
    return len(samples) / channels / rate


def to_stereo(samples: array, channels: int) -> array:
    if channels == 2:
        return samples
    out = array("f")
    if channels == 1:
        for v in samples:
            out.append(v)
            out.append(v)
        return out
    frames = len(samples) // channels
    for i in range(frames):
        out.append(samples[i * channels])
        out.append(samples[i * channels + 1])
    return out


def make_loop(samples: array, rate: int, channels: int, fade_s: float = 0.05) -> array:
    """Makes the end flow into the start: the tail is faded under a crossfade with the head, so the file loops without a click.

    The result is shorter than the input by the fade length."""
    fade = int(rate * fade_s)
    frames = len(samples) // channels
    if fade < 2 or frames <= fade * 4:
        return samples
    import math
    keep = frames - fade
    out = array("f", samples[: keep * channels])
    for i in range(fade):
        t = (i + 1) / (fade + 1)
        a = math.cos(t * math.pi / 2)  # tail out
        b = math.sin(t * math.pi / 2)  # head in
        for c in range(channels):
            tail = samples[(keep + i) * channels + c]
            head = samples[i * channels + c]
            out[i * channels + c] = head * b + tail * a
    return out


def limit_peak(samples: array, ceiling: float = 0.98) -> None:
    peak = max((abs(v) for v in samples), default=0.0)
    if peak > ceiling and peak > 0:
        k = ceiling / peak
        for i in range(len(samples)):
            samples[i] *= k
