"""Prepare a selected interaction library from verified local audio."""
import argparse
from array import array
import csv
import hashlib
import io
import json
import re
import struct
import subprocess
import tempfile
import wave
from pathlib import Path

PILOT = {"M01": ("ChrVoice_9000004", 71, "0_A2903"),
         "M08": ("ChrVoice_9000004", 77, "0_A2923"),
         "M18": ("Servants_800100", 83, "14_B200"),
         "M23": ("Servants_800100", 16, "0_B190"),
         "M32": ("ChrVoice_9000002", 87, "0_A071")}
DAILY = {**PILOT,
         "M02": ("ChrVoice_800100", 157, "14_H9001"),
         "M03": ("ChrVoice_9000002", 342, "0_A980"),
         "M04": ("ChrVoice_9000005", 66, "0_A3773"),
         "M09": ("ChrVoice_9000004", 44, "0_A2812"),
         "M22": ("Servants_800100", 15, "0_B180")}
SOCIAL = {**DAILY,
          "M36": ("ChrVoice_9000004", 131, "0_A3101"),
          "M37": ("ChrVoice_9000002", 139, "0_A1140"),
          "M40": ("ChrVoice_800100", 25, "0_H092")}
FULL = {**SOCIAL,
        "M07": ("ChrVoice_9000003", 279, "0_A2595"),
        "M10": ("ChrVoice_9000003", 74, "0_A2301"),
        "M13": ("ChrVoice_9000005", 189, "0_A4144"),
        "M15": ("ChrVoice_9000002", 60, "0_A1520"),
        "M16": ("ChrVoice_9000004", 65, "0_A2890"),
        "M19": ("Servants_800190", 16, "17_B190"),
        "M21": ("Servants_800100", 80, "14_B170"),
        "M24": ("ChrVoice_800190", 1, "17_G010"),
        "M29": ("ChrVoice_9000003", 188, "0_A2121"),
        "M35": ("ChrVoice_9000003", 16, "0_A2003")}
# Independent bank. Source identity, half-open PCM range and the audition's fixed
# gain in dB. The approved recordings are never read from the compressed preview.
DIALOGUE = {
    "D01": ("ChrVoice_9000003", 112, "0_A1702", 0, 99781, -7.7),
    "D02": ("ChrVoice_9000002", 217, "0_A421", 11025, 130536, -0.7),
    "D03": ("ValVoice_800100", 67, "0_V670", 5292, 109368, -5.6),
    "D04": ("ChrVoice_800100", 5, "0_G050", 0, 85516, -0.7),
    "D05": ("CampaignVoice_800100", 12, "Vo001_3005_002", 0, 93649, -8.4),
    "D06": ("ChrVoice_9000002", 267, "0_A661", 0, 56744, -2.7),
    "D07": ("Servants_800100", 82, "14_B190", 0, 72931, -4.6),
    "D08": ("ChrVoice_9000004", 260, "0_A3464", 0, 57537, -4.0),
    "D09": ("ChrVoice_800100", 6, "0_G051", 0, 167900, -3.2),
    "D10": ("Servants_800190", 40, "17_B880", 0, 73541, -6.1),
    "D11": ("ChrVoice_9000002", 138, "0_A1132", 0, 99139, -6.7),
    "D12": ("ChrVoice_9000003", 31, "0_A2083", 0, 93359, -5.8),
    "D13": ("ChrVoice_9000004", 244, "0_A3422", 0, 132451, -8.4),
    "D14": ("ChrVoice_9000002", 85, "0_A061", 0, 133922, -8.4),
    "D15": ("ChrVoice_9000005", 48, "0_A3722", 0, 158092, -7.1),
    "D16": ("ChrVoice_800100", 1, "0_G010", 3528, 57771, -6.6),
    "D17": ("ChrVoice_9000002", 250, "0_A591", 0, 92537, -6.8),
    "D18": ("ChrVoice_9000002", 252, "0_A601", 0, 109990, -6.3),
    "D19": ("ChrVoice_9000003", 191, "0_A2132", 0, 45800, -6.0),
    "D20": ("ChrVoice_9000005", 27, "0_A3652", 0, 134160, -8.2),
}
RATE = 44100


def digest(data):
    return hashlib.sha256(data).hexdigest()


def select(rows, bank, number, name):
    result, = [r for r in rows if r["音频包"] == bank and r["流名"] == name
               and number > 0 and int(r["流序号（从1起）"]) == number]
    return result


def clip(raw, expected_hash, start, end, frames):
    if digest(raw) != expected_hash or len(raw) != frames * 2:
        raise ValueError("Source identity mismatch")
    lo = round(RATE * start)
    hi = frames if end == round(frames / RATE, 4) else round(RATE * end)
    if not 0 <= lo < hi <= frames or hi - lo > RATE * 3:
        raise ValueError("Invalid crop")
    pcm = bytearray(raw[2*lo:2*hi])
    count = min(round(RATE * .003), (hi - lo)//2)
    for i in range(count):
        for offset in ([2*i] if lo else []) + ([-2*i-2] if hi < frames else []):
            value, = struct.unpack_from("<h", pcm, offset)
            struct.pack_into("<h", pcm, offset, round(value*i/count))
    return wave_bytes(pcm)


def dialogue_clip(raw, expected_hash, frames, lo, hi, gain_db):
    if digest(raw) != expected_hash or len(raw) != frames * 2:
        raise ValueError("Source identity mismatch")
    if not (0 <= lo < hi <= frames and hi - lo <= RATE * 4 and -14 <= gain_db <= 0):
        raise ValueError("Invalid dialogue cut or gain")
    gain = 10 ** (gain_db / 20)
    values = struct.iter_unpack("<h", raw[2*lo:2*hi])
    pcm = array("h", (round(value * gain) for value, in values))
    if struct.pack("=h", 1) != struct.pack("<h", 1):
        pcm.byteswap()
    return wave_bytes(pcm.tobytes())


def wave_bytes(pcm):
    data = io.BytesIO()
    with wave.open(data, "wb") as out:
        out.setparams((1, 2, RATE, 0, "NONE", ""))
        out.writeframes(pcm)
    return data.getvalue()


def save(dest, clips):
    dest.mkdir(parents=True, exist_ok=False)
    entries = []
    for key, data in clips.items():
        with (dest / (key + ".wav")).open("xb") as f:
            f.write(data)
        entries.append(dict(id=key, frames=(len(data)-44)//2, bytes=len(data), sha256=digest(data)))
    with (dest / "index.json").open("x", encoding="utf8") as f:
        json.dump(dict(version=1, clips=entries), f, indent=2)


def prepare(args):
    def rows(file):
        with (args.inventory/file).open(encoding="utf-8-sig", newline="") as f:
            return list(csv.DictReader(f))

    dialogue = args.selection == "dialogue"
    picks = [] if dialogue else rows("mash-42.csv")
    catalog = rows("mash-inventory.csv")
    names = json.loads((args.source / "out/AudioName.json").read_bytes())
    clips = {}
    with tempfile.TemporaryDirectory() as tmp:
        def run(exe, *params):
            return subprocess.run([exe.resolve(strict=True), *params], cwd=tmp,
                                  capture_output=True, timeout=45, check=True).stdout
        selection = {"dialogue": DIALOGUE, "full": FULL, "social": SOCIAL,
                     "daily": DAILY, "pilot": PILOT}[args.selection]
        for key, identity in selection.items():
            bank, number, name = identity[:3]
            row = select(catalog, bank, number, name)
            file, = [v["FileName"] for v in names if v["AssetName"] == f"Audio@{bank}.cpk.bytes"]
            if not re.fullmatch("[0-9a-f]{32}", file) or row["files/d713/ 下的文件名"] != file:
                raise ValueError("Catalog mismatch")
            if not dialogue:
                pick = select(picks, *identity)
                if pick["编号"] != key or any(row[k] != pick[k] for k in (
                        "去重编号", "原始 PCM SHA-256", "files/d713/ 下的文件名")):
                    raise ValueError("Catalog mismatch")
            archive = (args.source/"files/d713"/file).resolve(strict=True)
            if archive.parent != (args.source/"files/d713").resolve():
                raise ValueError("Invalid archive path")
            for suffix in [".acb", ".awb"]:
                if not (Path(tmp)/(bank+suffix)).exists():
                    run(args.cri, archive, bank+suffix)
            args_in = ["-s", str(number), "-i", bank+".awb"]
            info = run(args.vgm, "-m", *args_in).decode(errors="replace")
            if not re.search(r"stream name:\s*" + re.escape(name) + r"\s*$", info, re.M):
                raise ValueError("Unexpected stream name for " + key)
            with wave.open(io.BytesIO(run(args.vgm, "-p", *args_in))) as w:
                if w.getparams()[:3] != (1, 2, RATE):
                    raise ValueError("Unsupported format")
                raw = w.readframes(w.getnframes())
                sha, frames = row["原始 PCM SHA-256"], int(row["采样帧"])
                if dialogue:
                    clips[key] = dialogue_clip(raw, sha, frames, *identity[3:])
                else:
                    clips[key] = clip(raw, sha, float(pick["原声起点秒"]), float(pick["原声终点秒"]), frames)
            print(key, "verified", (len(clips[key])-44)//2)
    if not args.check_only:
        save(args.output, clips)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("inventory", "source", "cri", "vgm", "output"):
        parser.add_argument("--"+arg, type=Path, required=True)
    parser.add_argument("--check-only", action="store_true")
    parser.add_argument("--selection", choices=["pilot", "daily", "social", "full", "dialogue"], default="pilot")
    prepare(parser.parse_args())
