"""Build a versioned optional handoff data extension on an existing .fgopetpack.

Only the existing five authored data files are accepted; no script or executable
is exported. The v1 runtime consumes a fixed motion graph and prewarms its reachable
poses. Pruning unused authoring poses is lossless for this graph.
"""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

NAMES = ("timeline.json", "textures.json", "textures.bin", "flows.json", "flows.gz")
PREFIX = "stage/handoff/"

def compact(obj):
    return json.dumps(obj, ensure_ascii=False, separators=(",", ":")).encode("utf-8")

def build(base: Path, asset_dir: Path, output: Path, version: str, appearance: str):
    if output.exists() or base.resolve() == output.resolve():
        raise ValueError("Output must be a new file.")
    data = {name: (asset_dir / name).read_bytes() for name in NAMES}
    timeline = json.loads(data["timeline.json"])
    textures = json.loads(data["textures.json"])
    poses = set(range(120, 128)) | set(range(334, 353)) | set(range(7, 248, 30))
    for a, b, lo, hi in timeline["routes"]:
        poses.update(range(lo, hi))
    refs = {timeline["page"]}
    for i, frame in enumerate(timeline["timeline"]):
        if i not in poses:
            timeline["timeline"][i] = None  # Index positions remain stable.
        elif frame.get("baked"):
            refs.add(frame["baked"][0])
        else:
            refs.add(frame["plate"][0])
            refs.update(item[0] for item in frame["pieces"])
    old = data["textures.bin"]
    out = bytearray()
    new = {}
    for name, (start, length, w, h) in textures.items():
        if name in refs:
            new[name] = [len(out), length, w, h]
            out.extend(old[start:start+length])
    if set(new) != refs:
        raise ValueError("Missing reachable texture")
    data.update({"timeline.json": compact(timeline), "textures.json": compact(new), "textures.bin": bytes(out)})
    with ZipFile(base) as src:
        manifest = json.loads(src.read("package.json"))
        if not any(a["appearance_id"] == appearance for a in manifest["appearances"]):
            raise ValueError("Appearance absent from base role pack.")
        if manifest["package_version"] == version or manifest["stage"].get("handoff"):
            raise ValueError("Use an unextended base and a new version.")
        manifest["package_version"] = version
        manifest["stage"]["handoff"] = {
            "schema": "stage-handoff/1", "appearance_id": appearance,
            "assets": {n: {"path": PREFIX+n, "sha256": hashlib.sha256(b).hexdigest()} for n,b in data.items()}}
        manifest["files"] += [PREFIX+n for n in NAMES]
        with ZipFile(output, "x", compression=ZIP_DEFLATED, compresslevel=6) as dst:
            dst.writestr("package.json", compact(manifest))
            for info in src.infolist():
                if info.filename != "package.json":
                    dst.writestr(info, src.read(info))
            for name, raw in data.items():
                dst.writestr(PREFIX+name, raw)
    print(f"{len(poses)} poses, {len(refs)} textures, {sum(x[2]*x[3]*4 for x in new.values())/2**20:.2f} MiB decoded")
    print(f"{sum(map(len,data.values()))/2**20:.2f} MiB new data, {output.stat().st_size/2**20:.2f} MiB package")
if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("base", type=Path)
    parser.add_argument("assets", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--appearance", required=True)
    args = parser.parse_args()
    build(args.base, args.assets, args.output, args.version, args.appearance)
