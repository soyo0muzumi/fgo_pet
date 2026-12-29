# Mash Stage desktop

`FgoPet.App.exe` opens the R4 drawer at startup. The tray opens the R4 letter and settings. For a first start with no installed role, open the Settings Folio from the drawer, import a `.fgopetpack`, and activate an appearance. A pack opened from Explorer is offered in the native import picker.

The drawer, Settings Folio, Journal Book, Todo Clipboard and Chat Envelope use packaged WebView2 documents and per-document command lists. Focus and Todo use the local services. The journal reads its local mirror and writes memo corrections through the companion profile. Letter operations use the negotiated adapter, with read-only mirror access offline. Approval details stay in the native dialog.

Todo uses the local Board and Stage ETags. Paper priorities map to `low` (unmarked, the creation default), `normal` (important) and `high` (urgent). Right-click the upper clip for grouped lists and completed history.

The app project links Todo runtime assets from `assets/desk-kit/todo/runtime-export` into the build and publish outputs. Fonts go to `shared-r4/fonts`. Run `node assets/desk-kit/todo/verify_runtime.mjs <output>/Stage/Web` from the repository root to verify the manifest against an output. Publishing runs the same check and requires Node.js (verified with 24.16).

Click a drawer slot or drag the item out to place it on the desktop in its folded form. Use the item's controls to open it. Double-click its folded shell or designated clasp to ask Mash to put it away. Drag it onto the drawer or its handle to put it away directly.

In the Hermes bundle, the Settings Folio opens a compatible Windows Hermes Desktop installation on its Providers > Accounts page. The settings connection uses the bundle's loopback server, Hermes home and a separate Desktop data directory. When Desktop is unavailable, the same command opens the web dashboard, followed by the CLI wizard if needed.

## Stage assets in role packs

The profile photos and the pet's right-click menu use the same installed outfit catalog. Each registered outfit identifies its package, servant, appearance, version, preview digest and full-body alignment. The settings surface receives verified PNG data without file paths. The original package selector remains available for other appearances.

Both controls queue the same native switch. The previous checkmark and rendered pose remain visible until the new body and, when enabled, file handoff are ready and the selection is saved. The renderer then fades between poses or swaps directly with reduced motion. A failed switch retains the previous selection.

A version 1 package manifest can declare a `stage` object with `actions` (objects with `id` and `description`), `emotions` (IDs), `stickers` (objects with `id`, `label`, `intent` and `image`), and optional `chibi`. Both `image` and `chibi` reference a declared package file using a relative `path` and a 64-digit hexadecimal `sha256`.

The chibi JSON bundle includes seven required clip IDs and a `chibi-face-atlas/1` atlas. Rasterize SVG props before packing. The host verifies size, type and hash before the application passes asset data to the Canvas renderer. Legacy `chibi-clip/2` clips run at 12 fps and may use the closest available baked frame for sparse pilot renders.

Projected `chibi-clip/3` clips require a complete frame map, a bounded UV palette, per-frame coverage and pose data, and the `uv/1` overlay. Standing, daily and focus clips run at 24 fps. Head and cheek interactions retain their 12 fps timing. Focus uses 72 entry frames, a 96-frame loop and 72 exit frames. The renderer retraces a partial entry or returns to the nearest loop boundary before exiting. The package contains data only.

Projected daily clips use authored timing. Thinking plays 54 entry frames, loops the following 96 and exits over 42 frames. Nod, side glance and weight transfer each use 96 frames. Stretch and clothing adjustment use 120 each. The last five have one `once` segment. The verified inline map can hold a longer lossless clip alongside external shards. Daily idle gestures start after 20 seconds of free standing, wait 35–75 seconds between gestures and skip the last selection. The renderer starts a cold gesture at the first decoded frame.

The thinking image map can also use two `clipFiles` entries. `thinking` contains frames 1–96 and `thinking_tail` contains frames 97–192. Each file is a JSON object with no surrounding whitespace, its own SHA-256 and a 16 MiB limit. The host checks both ranges and verifies both files again before returning one `thinking` map to the player. The main index remains limited to 64 MiB.

Projected head, collar, wrist and ankle grabs use 55, 151, 110 and 133 frames at 12 fps. The `drag-land` alias shares the collar frames. Authored tracks own the lift, hold, landing and grip coordinates. Releasing before the hold reverses the partial lift. Shaking can append the 23-frame `land_dizzy` recovery. The ankle take contains its own spiral eyes and independently timed anger sprite. The projected walk cycles use 17 frames and the touch reaction uses 31.

The projected letter cycle uses three independently verified 24 fps shards. `letter_enter` has 86 frames, `holding_letter` loops over 72 frames and `letter_exit` has 82 frames. All three include the envelope and stand in the rendered scene. The projected 12 fps `greeting` preserves the 10-frame entry, 14-frame wave and separate 20-frame acknowledgement and timeout branches. Each frame has a projected UV map. A partial set is rejected.

On the personal desktop a topic invitation can request one wave, nod or thinking gesture before pickup. The proposal carries its expression through the gesture and the waiting pose. A physical interruption cancels the gesture and only the letter can resume. A narrated invitation skips the extra gesture and recorded call.

The personal desktop sends `queued_cue` while a preview is pending. Only the pet surface can confirm `proactive.presented` for the current local ticket. Two successive animation frames with a visible preview button, or an earlier trusted selection of the visible preview, allow the host to report `spoken`. This confirms a rendering opportunity. Audio playback, reading and discussion each have separate evidence. A second local receipt requires the actual holding loop on canvas before the recorded invitation can play. The ticket expires with the presentation or its owning connection. The shared desktop gate retains its original acknowledgment timing.

The optional projected rest cycle contains ten complete 24 fps clips. The three `tired_*` clips cover a standing nap in 84, 96 and 60 frames. The seven `rest_*` clips cover lowering, sitting, reclining, sleeping, looking back, sitting up and standing in 96, 48, 82, 50, 36, 84 and 84 frames. The player loads each family on demand, waits for its exit path to decode and releases the bitmaps on return to standing. It keeps the eyes closed during the sleep loop and applies the authored eyelid track during waking.

For projected characters with a one-shot head pat, hold the left mouse button on the hair and stroke horizontally to play the authored reaction once per press. Pulling upward starts a head grab. A stationary click can still open a waiting letter. Stroking never opens one.

The optional `turn_front` and `turn_back` segments on `sit` connect the angled standing loop to front-facing pat, cheek, wave, legacy thinking, head grab and wrist grab clips. Keep both segments outside the standing loop. Projected daily motions already begin in the angled pose. The renderer resumes an interrupted turn from its current angle, delays action receipts until the action is drawn and skips the turn in reduced motion. The physical file handoff retains its own poses and timing.

## Interaction voice

The desktop reads an optional local catalog from `Voice/Interactions/mash-v1` under the state root. The catalog supplies sizes and hashes for up to 23 allowed IDs. Verified mono PCM16 recordings are preloaded separately from the role pack and TTS cache. Interaction voice defaults to off with its own volume at 65%. Missing clips leave the associated action available.

The daily library adds short, low-amplitude lip movements on explicit nod and thinking cues. An automatic acknowledgement stays silent. Pats and cheek pokes share a 2.5-second voice cooldown and a limit of three reactions in any 12 seconds. Each gesture tracks its own sequence of up to three voiced reactions. It resets 12 seconds after its last voice. Silent touches still animate and do not restart the timer.

The social selection adds M36 for an explicit wave, M37 for an invitation and M40 for a question. Each has a 15-second cooldown. A spoken proposal suppresses the separate call even if its narration finishes before the waiting pose. Emotion-only requests can occasionally play a short nonverbal reaction. The isolated audition samples every eligible mood for review. The desktop owns all M-series choices.

The full selection adds M10 for a third cheek poke, M07 for a bow after repeated contact and M13 for an early tap during a side glance. The two longer reactions share a 60-second cooldown. M15 and M16 require a drawn hold. A complete landing can trigger M18 or M19 at contact. A dizzy recovery uses M21 on a painted spiral-eye frame and suppresses ordinary landing audio.

Local focus starts can play M29 during the first entry. A committed local change from planned to completed can play M35. A pending focus greeting and the five seconds following its playback start suppress that cheer. M24 requires an explicit task acknowledgement. The audition provides one through a sample task in its temporary database. Ordinary Todo creation and file receipt do not acknowledge a delegation.

Only the pet surface can acknowledge a drawn reaction. A file dropped on the pet must reach the current draft. An animated handoff also waits for the first settled frame. A completed local work session can drive the mouth from the playback envelope during the exit. Reading or preparing speech takes priority and discards pending reactions. Muting, hiding or changing the active role cancels playback.

The configured reader takes priority over adapter narration. Both preempt recorded reactions. The host checks the cue generation again when it claims the audio channel. Automatic reactions require 600 ms of quiet after the last reader releases the channel and 450 ms after a recorded clip ends. A missed cue is discarded. Direct petting, cheek taps, lifting, landing and file handoffs retain their contact timing. Dismissing a personal invitation stops only its own narration.

### Personal dialogue recordings

The 1.0.26 Paladin player also accepts a separate local bank in `Voice/Interactions/mash-dialogue-v1` under the state root. Prepare it with `tools/scripts/prepare_mash_interaction_voice.py --selection dialogue` using the authorized local inventory, source and decoders. Keep recordings outside the repository and distribution. The desktop checks each bank independently. The dialogue bank accepts only D01 through D20, up to four seconds each, in mono 44.1 kHz PCM16.

For an idle ordinary letter the desktop can offer the eligible reply IDs in `stageObservation.dialogueVoices`. A turn-bound `stage.perform` may select one with `dialogueVoice`. The first matching draw must confirm every requested body and face component. A topic invitation can instead request D05 through `stage.propose_proactive`. It needs a visible invitation and a matching held-letter beat. Silence on either path suppresses the legacy automatic reaction for that expression or topic.

Playback uses the interaction volume and the recording's mouth envelope. A start reserves 45 seconds across dialogue clips and five minutes for that clip within the process. A busy channel, interruption, stale turn or missed draw discards the cue. The two speech readers retain priority. Action receipts describe drawing only.

## Contact sounds

The host maps each surface and cue to a fixed local effect in `Web/shared-r4/sfx`. The V5 1.0.26 candidate adds gesture, handoff, drawer, stationery and timer cues. Earlier packs keep their original prop sounds. There is no path or audio payload in a sound request. File handoff cues must match the active session. The renderer uses the painted clip and frame, and drops missed cues. Attachment acceptance and its voice receipt remain independent of the paper effects.

Effects are enabled by default. Until the first separate adjustment, the level follows the existing reading volume. The 0–100 control applies to effects only. Playback uses 55% of that level and ducks to 40% of the result during narration or an interaction voice. The host applies a 105 ms gap and stops sound on mute, suspension or a role change.

Run `python tools/scripts/mash-hermes/generate-stage-foley.py` to verify the twelve original PCM effects. The Windows test `FoleySurfaces_PlayOnlyLocalCues_AndRemainIndependentOfSpeech` checks playback and access by surface in isolated state. For silent V5 desktop smoke tests, set `FGO_PET_PILOT_QUIET=1` in the test process and use `--v5-pilot-smoke`. This mutes test media players and sets the temporary narration level to zero.

## Personal expression receipts

An eligible personal letter can carry a single pre-send observation. The renderer reports whether thinking uses an independent clip. The host intersects that mapping with the loaded role catalog and clip index. The pinned standing renderer keeps its standing pose and omits thinking from the available body actions.

The private turn-bound form of `stage.perform` uses the current role, letter and connected adapter. Only the pet surface can acknowledge `character.expression`. The tool waits up to 1.5 seconds for first paint, or 5 seconds for a nod or wave that can follow a thinking exit. Legacy gesture sounds use a separate beat window after a matching body draw. Both audio paths recheck the current role, audio generation and permission to play. Normal performance and speech requests keep their existing response timing.

The desktop continues observing the same request independently. Releasing the semantic slot only allows a return to rest. The player checks the resolved final pose, exit and return, and checks that a requested face took effect and faded. A suspension, physical interruption or lost confirmation cannot produce a completed result. The host allows six seconds for the return once the gesture and any continuing thought are released. It cancels only the matching intent. See the [Hermes adapter](../../../adapters/hermes-mash/README.md#personal-expressions) for the optional one-turn result.

## Personal activity and interruption

For a personal topic invitation ending in a separate short question, the bubble previews the question. Opening the letter retains the full comparison, question and topic reference. Single-paragraph invitations keep their original display.

The personal desktop selects the body from current events on each tick. A turn and a visible invitation belong to the active role, appearance, package version and adapter connection. Dragging, landing and direct touch take priority. After an interruption the desktop checks which requests still apply. The three-second semantic gesture limit stays independent of conversation and invitation lifetimes.

A running turn can maintain thinking. With the daily set, the desktop waits 600 ms before lifting the hand. A deliberate expression replaces the default acknowledgment for that turn. A nod or wave can follow the authored thinking exit without raising the hand again while waiting for the reply. Automatic nods are spaced at least 30 seconds apart within an uninterrupted session. Physical contact and visible letters take priority. An open or shelved question waits quietly for input.

With a projected letter cycle, the current invitation or pending interaction owns the displayed letter. Opening it immediately shows the existing envelope window. Only opening the corresponding item from the displayed hold can trigger an offer. Dismissal and expiry return through the pickup poses. Opening during pickup retraces the displayed portion. A physical interruption can resume a still-valid hold without repeating the call. A bare `present_prop` request cannot manufacture a letter or acknowledge a pending interaction. Legacy single-clip packs retain their invitation playback.

The daily player settles an idle gesture on focus entry. A new conversation or letter can follow the current focus exit, wake or envelope return. The player samples the latest requested action after the transition. It withholds first-draw receipts for that action during the preceding pose. Direct manipulation, reduced motion and suspension can interrupt the transition.

Five minutes of continuous eligible inactivity suspend idle fidgets in personal mode. The projected rest cycle requires an available desktop activity sample, an idle character and no pending interaction. It requests a single standing nap at five minutes, sitting at ten and sleep at fifteen. Missing samples, long sampling gaps, focus, quiet mode and reduced motion reset the timer. Packs without this cycle keep the standing fallback.

Brief activity during sleep or a first touch requests a half-awake glance. After five seconds without sustained activity she settles back to sleep. Further contact or sustained input wakes her. A direct grab or a file handoff takes physical control. The wake glance may play M03 and an explicit wake may play M36 on the final stand. Both reuse the existing clip cooldowns and speech gate. Ordinary emotions cannot wake a sleeping character.

## Verification

```powershell
dotnet build FgoPet.sln -c Release -warnaserror
dotnet test tests/FgoPet.Windows.Tests -c Release --filter FullyQualifiedName~StageR4DesktopWebTests
node --test tests/FgoPet.App.Tests/Stage/personal-expression.test.mjs tests/FgoPet.App.Tests/Stage/pet-interaction.test.mjs
node --test tests/FgoPet.App.Tests/Stage/interaction-voice.test.mjs
dotnet test tests/FgoPet.App.Tests -c Release --filter FullyQualifiedName~FgoPet.App.Tests.Stage.
dotnet test plugins/FgoPet.Plugin.Content/Tests -c Release --filter FullyQualifiedName~StagePackAssetTests
dotnet test FgoPet.sln -c Release
```

The Node tests use synthetic fixtures by default. For the optional local V5 check, set `FGO_PET_TEST_MASH_V5_INDEX` to the authorized package's `stage/chibi.json`. Set `FGO_PET_TEST_MASH_V5_WEB` to a candidate's `pet-stage-r4` directory to test its player. This exercises the local timeline and face calculations with a substitute canvas.

For a muted Windows playback test, point `FGO_PET_TEST_DIALOGUE_ROOT` to the data directory containing the complete personal dialogue bank. Run `dotnet test tests/FgoPet.Windows.Tests -c Release --filter FullyQualifiedName~PersonalDialoguePlayback_MutedBankAndNarrationInterruption` to check media completion, envelope samples and speech priority.

The Foley surface acceptance test validates all 15 bundled PCM WAV files and exercises the real WebView2 cue routing, playback lifecycle, volume and speech ducking. Its default deterministic media endpoint avoids a dependency on a hosted runner's audio device; set `FGO_PET_FOLEY_NATIVE=1` to run the same assertions through the actual WPF MediaPlayer on a Windows desktop with audio available.

The focused acceptance tests open production WebView2 documents and exercise both the local commands and the loopback Stage RPC transport. For desktop review with isolated state, set `FGO_PET_STATE_ROOT`, `FGO_PET_STAGE_ROOT` and a distinct `FGO_PET_PIPE_SUFFIX` before launching the Release executable.

For the wardrobe test, point `FGO_PET_WARDROBE_PALADIN` and `FGO_PET_WARDROBE_VOYAGER` at local Paladin 1.0.26 and Voyager 1.0.27 pack archives. Run `dotnet test tests/FgoPet.Windows.Tests -c Release --filter FullyQualifiedName~WardrobeP4_RealWebViewSwitchAndNativeFileDrop`.

### Letter Markdown

Assistant letter prose uses the offline CommonMark/GFM parser in chat-envelope-r4/markdown-parser.js. The bundle derives from the existing pinned Chat frontend dependencies; its entry is Frontend/Chat/scripts/letter-markdown-entry.mjs and the adjacent license inventory covers the bundled dependencies. The renderer builds allowlisted DOM elements from the AST and never inserts model HTML or automatically loads remote images. Valid HTTP(S) source links open in the system browser only after a trusted user click and native URL validation; unsafe URLs remain inert. The original turn text, stored history and ordered attachment IDs are unchanged. Regenerate the parser using the Chat frontend lockfile and esbuild (browser platform, IIFE, minified); update the license inventory if the input dependency graph changes. Run tests/FgoPet.App.Tests/Stage/letter-markdown.test.mjs.
