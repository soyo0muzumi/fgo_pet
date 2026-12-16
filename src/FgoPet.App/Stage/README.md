# Mash Stage desktop

`FgoPet.App.exe` opens the R4 drawer at startup. The tray opens the R4 letter and settings. For a first start with no installed role, open the Settings Folio from the drawer, import a `.fgopetpack`, and activate an appearance. A pack opened from Explorer is offered in the native import picker.

The drawer, Settings Folio, Journal Book, Todo Clipboard and Chat Envelope use packaged WebView2 documents and per-document command lists. Focus and Todo use the local services. The journal reads its local mirror and writes memo corrections through the companion profile. Letter operations use the negotiated adapter, with read-only mirror access offline. Approval details stay in the native dialog.

Todo uses the local Board and Stage ETags. Paper priorities map to `low` (unmarked, the creation default), `normal` (important) and `high` (urgent). Right-click the upper clip for grouped lists and completed history.

The app project links Todo runtime assets from `assets/desk-kit/todo/runtime-export` into the build and publish outputs. Fonts go to `shared-r4/fonts`. Run `node assets/desk-kit/todo/verify_runtime.mjs <output>/Stage/Web` from the repository root to verify the manifest against an output. Publishing runs the same check and requires Node.js (verified with 24.16).

Click a drawer slot or drag the item out to place it on the desktop in its folded form. Use the item's controls to open it. Double-click its folded shell or designated clasp to ask Mash to put it away. Drag it onto the drawer or its handle to put it away directly.

In the Hermes bundle, the Settings Folio opens a compatible Windows Hermes Desktop installation on its Providers > Accounts page. The settings connection uses the bundle's loopback server, Hermes home and a separate Desktop data directory. When Desktop is unavailable, the same command opens the web dashboard, followed by the CLI wizard if needed.

## Stage assets in role packs

A version 1 package manifest can declare a `stage` object with `actions` (objects with `id` and `description`), `emotions` (IDs), `stickers` (objects with `id`, `label`, `intent` and `image`), and optional `chibi`. Both `image` and `chibi` reference a declared package file using a relative `path` and a 64-digit hexadecimal `sha256`.

The chibi JSON bundle includes the seven `chibi-clip/2` clips, the `chibi-face-atlas/1` atlas, and embedded PNG frame, patch, mask and prop images. Rasterize SVG props before packing. The host verifies size, type and hash before the application passes asset data to the Canvas renderer. The runtime uses the closest available baked frame when a pack contains a sparse pilot render.

## Verification

```powershell
dotnet build FgoPet.sln -c Release -warnaserror
dotnet test tests/FgoPet.Windows.Tests -c Release --filter FullyQualifiedName~StageR4DesktopWebTests
dotnet test FgoPet.sln -c Release
```

The focused acceptance tests open production WebView2 documents and exercise both the local commands and the loopback Stage RPC transport. For desktop review with isolated state, set `FGO_PET_STATE_ROOT`, `FGO_PET_STAGE_ROOT` and a distinct `FGO_PET_PIPE_SUFFIX` before launching the Release executable.
