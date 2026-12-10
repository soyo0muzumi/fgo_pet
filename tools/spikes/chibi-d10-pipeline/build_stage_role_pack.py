"""Build a local Mash role-pack candidate from contract-verified D10 frames."""

import argparse
import base64
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path, PurePosixPath
import zipfile

from PIL import Image

CORE_CLIPS = (
    "sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land",
    "holding_letter", "pending_cue", "catch", "react_touch", "thinking",
)


def uri(mime: str, payload: bytes) -> str:
    return f"data:{mime};base64," + base64.b64encode(payload).decode("ascii")


def verified(path: Path, expected: str) -> bytes:
    payload = path.read_bytes()
    if sha256(payload).hexdigest() != expected:
        raise ValueError(f"Image hash mismatch: {path.name}")
    return payload


def encode_clips(contract: Path) -> tuple[dict, dict]:
    clips, image_maps = {}, {}
    for name in CORE_CLIPS:
        home = contract / name
        data = json.loads((home / "clip.json").read_text(encoding="utf-8"))
        if data["clip"] != name or data["status"] != "rendered" or data["output"]["fps"] != 12:
            raise ValueError(f"{name} must be fully rendered at 12 fps")
        images = {}
        for frame in data["frames"]:
            payload = verified(home / frame["file"], frame["sha256"])
            with Image.open(BytesIO(payload)) as rgba, BytesIO() as output:
                rgba.save(output, format="WEBP", lossless=True, method=4)
                images[str(frame["index"])] = uri("image/webp", output.getvalue())
        if len(set(images.values())) < 2:
            raise ValueError(f"{name} has no distinct rendered poses")
        clips[name], image_maps[name] = data, images
        print(f"PACKED {name}: {len(images)} rendered frames", flush=True)
    return clips, image_maps


def build_pack(source: Path, contract: Path, out: Path, version: str) -> Path:
    clips, image_maps = encode_clips(contract)
    face = contract / "face-atlas"
    atlas = json.loads((face / "face-atlas.json").read_text(encoding="utf-8"))
    mask = atlas["fg_mask"]
    face_patches = {
        name: uri("image/png", verified(face / info["file"], info["sha256"]))
        for name, info in atlas["variants"].items()
    }
    with zipfile.ZipFile(source) as original:
        manifest = json.loads(original.read("package.json"))
        if manifest["package_id"] != "official.mash" or manifest["package_version"] == version:
            raise ValueError("Provide a different version and the existing official Mash base package")
        asset = manifest["stage"]["chibi"]
        old_bytes = original.read(asset["path"])
        if sha256(old_bytes).hexdigest() != asset["sha256"]:
            raise ValueError("Base Chibi data hash mismatch")
        props = json.loads(old_bytes)["propUris"]
        stage = json.dumps({
            "clips": clips, "clipPngUris": image_maps, "faceAtlas": atlas,
            "fgMaskUri": uri("image/png", verified(face / mask["file"], mask["sha256"])),
            "facePatchUris": face_patches, "propUris": props,
        }, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        if len(stage) > 64 * 1024 * 1024:
            raise ValueError("Chibi data exceeds the role-pack limit")
        asset["sha256"] = sha256(stage).hexdigest()
        manifest["package_version"] = version
        out.mkdir(parents=True, exist_ok=True)
        path = out / f"official.mash-{version}.fgopetpack"
        with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as target:
            target.writestr("package.json", json.dumps(manifest, ensure_ascii=False, indent=2))
            for file in manifest["files"]:
                relative = PurePosixPath(file)
                if relative.is_absolute() or ".." in relative.parts or "\\" in file or ":" in file:
                    raise ValueError("Unexpected path in base pack")
                target.writestr(file, stage if file == asset["path"] else original.read(file))
    with zipfile.ZipFile(path) as checked:
        if checked.testzip() is not None:
            raise ValueError("Role pack ZIP failed its CRC check")
    print(f"Chibi bundle bytes: {len(stage)}; role pack bytes: {path.stat().st_size}", flush=True)
    return path


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-pack", type=Path, required=True)
    parser.add_argument("--contract", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--version", required=True)
    args = parser.parse_args()
    print(build_pack(args.base_pack, args.contract, args.output_dir, args.version))
