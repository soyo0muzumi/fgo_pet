# Chibi D10 Pipeline Contract (`chibi-camera/1` + `chibi-clip/2`)

> **Status: Experimental Non-Production Spike** (`tools/spikes/chibi-d10-pipeline/`). Not part of shipped product runtime or `.fgopetpack` release pipeline yet.

## 1. Purpose

Unifies the 3D-to-2D Cel rendering camera and per-frame runtime metadata across all D10 clips so that:
1. Switching between `sit`, `write`, `sleep`, `greeting`, `run`, `walk-drawer`, `drag-land`, and upcoming clips (`holding_letter`, `catch`, `pending_cue`) produces **zero scale jumps** and **consistent foot baseline alignment**.
2. Future model replacements only need to satisfy the rig bone contract and run the exporter/renderer scripts against this fixed spec.

## 2. Canonical Camera (`chibi-camera/1`, profile `d10-ortho-132-v1`)

- **Projection**: `ORTHO`, `ortho_scale = 1.32` m
- **Render Resolution**: `1024 × 1024` (Cycles 24 samples, transparent background) → downsampled via Lanczos to `512 × 512` straight RGBA at `12 fps` (`387.8788 px/m`).
- **Target Z**: `0.45 m` above ground (`target = anchor + (0, 0, 0.45)`).
- **Direction Offsets** (from target):
  - `right`: `(+1.424, -2.629, +0.310)` (looks at `(anchor_x, anchor_y, anchor_z + 0.45)` via `to_track_quat('-Z', 'Y')`)
  - `left`: `(-1.424, -2.629, +0.310)` (non-mirrored anatomical reverse 3/4 view)
- **Tracking Modes**:
  - `root_xy` (grounded clips): `anchor = (Root.x, Root.y, 0.0)`. Converts world-space locomotion (`run`, `walk-drawer`) into centered treadmill sprites while preserving exact `root_delta_m` per frame in `clip.json`.
  - `root_xyz` (airborne lift clips, i.e., `drag-land`): `anchor = (Root.x, Root.y, Root.z - 0.003)`. Prevents top-edge clipping during lift while matching `root_xy` identically when grounded (`Root.z == 0.003`).
- **Art-Direct Local Shading**: `art_direct()` subtracts `(Root.x, Root.y, 0.0)` before computing world-space shadow/highlight masks so clips whose animations start away from world origin (such as `run` and `walk-drawer`) receive identical shading.

## 3. `clip.json` v2 Schema (`chibi-clip/2`)

Every clip directory contains `clip.json` conforming to `clip-v2.schema.json`:
- `foot_baseline_px`: `[x, y]` projection of `(anchor_x, anchor_y, 0.0)` in top-left 512×512 pixel coordinates.
- `segments`: named playback slices (`entry`, `loop`, `exit`, `lift`, `hold`, `land`, `walk_loop`, `reach_pull`, `hover_in`, `hover_loop`, `drop_catch`) with 1-based inclusive `[start_frame, end_frame]` and `playback` mode (`once` | `loop` | `held`).
- `priority_tier`: arbitration tier (`P0` drag/cheek > `P1` catch/drawer/run > `P2` holding_letter > `P3` greeting > `P4` background `write`/`pending_cue`/`sit`/`sleep`).
- `face_overlay`: `{ enabled, mode ("sandwich_mask" | "fixed_blit" | "baked"), eligible_segments }`.
- `frames[]`: per-frame `index`, `source_frame`, `file`, `sha256`, `bbox`, `root_world_m`, `root_delta_m`, `head_anchor` (`center_px`, `roll_deg`, `eye_span_px`), `prop_sockets` (`hand_socket_l/r`, `palm_support_l/r`, `drawer_grip_l/r`, `sole_l/r` in `{ px, depth_m }`), and `events[]`.
