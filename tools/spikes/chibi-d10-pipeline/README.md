# Chibi D10 Unified Pipeline Spike (Non-Production)

Experimental Blender + Python tooling that enforces `chibi-camera/1` and `chibi-clip/2` across existing L3 `.blend` animations and planned clip templates.

## Files

- `camera-spec.json` — canonical orthographic camera & rig contract (`d10-ortho-132-v1`).
- `clip-v2.schema.json` — JSON Schema for `chibi-clip/2`.
- `clips-catalog.json` — 7 source clips and 5 gestures authored on a copy of the L3 armature.
- `author_desk_clips.py` — authors and saves the five Blender action projects to a separate output directory.
- `CONTRACT.md` — specification summary.
- `export_clip_metadata.py` — Blender script exporting `clip.json` v2 metadata, projected anchors/sockets, and dynamic segment inspection.
- `render_d10_unified.py` — Blender D10 cel-shaded beauty + matte renderer driven by `camera-spec.json`.
- `compose_and_sheet.py` — D10 outline compositor (`rgba/*.png`), `clip.json` hash/bbox updater, and `unified-camera-comparison.png` contact sheet generator.
- `validate_contract.py` — schema & geometric invariant checker producing `validation-report.json`.
- `build_stage_role_pack.py` — bundles all validated 12 fps clips into a local role-pack candidate using lossless WebP.

## Usage (Pilot Verification)

```powershell
$blender = '<absolute path to Blender>'
$py = '<absolute path to Python>'
$src = '<absolute path to the animation-L3 source directory>'
$out = Join-Path (Get-Location) 'artifacts/chibi-d10-pilot'

& $blender -b --python tools\spikes\chibi-d10-pipeline\export_clip_metadata.py -- --source-root $src --output-dir $out
& $blender -b --python tools\spikes\chibi-d10-pipeline\render_d10_unified.py -- --source-root $src --output-dir $out --mode pilot
& $py tools\spikes\chibi-d10-pipeline\compose_and_sheet.py --output-dir $out --mode pilot
& $py tools\spikes\chibi-d10-pipeline\validate_contract.py --output-dir $out --mode pilot
```

Use `--mode sit-review` on the unified renderer for the first-frame warm EEVEE sample. After approval, run the renderer and compositors with `--style warm`. Supply `--authored-root` to both metadata export and rendering to include the five authored clips. The exporter keeps their source filenames relative to the generated directory.
