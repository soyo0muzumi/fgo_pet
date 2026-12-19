# Hermes Mash adapter

`hermes-mash` connects Hermes Agent to the Windows Mash.Stage host as a Local Stage RPC L3 adapter. The `mash-desk-kit` MCP server exposes semantic performance, journal entries, Focus and Todo through stdio. Both use the active Hermes profile for configuration and adapter data. Run them against the same Hermes home that owns the Desktop Gateway settings, including when the installation and profile live in different directories.

## Personal Windows entry

The personal build starts the adapter through `Mash.exe` and `hermes_mash.personal`. The host starts Stage first, then runs an isolated Python child against the existing `mash` profile. Model discovery must succeed at the named loopback route before the adapter announces itself. The host retries a lost bridge with bounded backoff. Closing the host ends its child and leaves shared Hermes services running. Explicit offline mode skips the bridge.

The personal host passes an absolute `MASH_DESKTOP_STATE` to its child. The adapter, Desk Kit and scheduled workers use `data_root()` to select the same per-role archive under that root when launched with this setting. Independently configured processes without the setting retain their native profile state. The personal preview does not register Cron or modify another Hermes installation.

While connected, the personal adapter claims local slots in each role’s `routine.json`. Search is opt-in in the desktop profile. The isolated worker accepts only fixed public queries and uses Hermes search and page extraction. Results are reading lists or unverified leads. Daily writing uses only the personal mash profile’s explicit generation_profile. Sunday review remains a separate local summary. The adapter skips disabled slots and retries failures at most once. The seven-day display counts claimed jobs and estimates search/extraction tool calls, not provider billing. Run `python -B -m unittest discover -s tests -p test_routine.py` with the same environment as the personal tests.

The named local adapter retains selected PDF, DOCX, UTF-8 Markdown, TXT and CSV originals, plus the sanitized PNG or JPEG actually sent, under the desktop state's `hermes-inbox`. Each role and letter has a separate storage domain. Message references share identical content of the same type within that domain. Resolution checks the committed turn, attachment ID and content hash. Deleting a letter releases its managed objects. Standard mode continues to send document excerpts only.

Ordered messages use UTF-16 insertion offsets and at most eight attachments in total. History contains display metadata and ordered blocks. A missing block list preserves legacy presentation. The optional personal `deliver_file` MCP tool accepts generated Markdown, plain text, CSV or source (.py, .js, .cs) up to 128 KiB per file (source names are display-only and source bytes are stored and exported as .txt), or a PDF (8 MiB) or PNG (4 MiB) by basename from a temporary per-run outbox. Binary files are checked and snapshotted at registration. The outbox is cleared at turn end. PDF validation uses Windows.Data.Pdf on Windows or pypdf elsewhere. PNG requires Pillow. Missing decoders fail closed. Register results sequentially and echo each marker. It requires matching desktop and Stage state roots. The adapter binds each run to the active package ID and letter supplied by Stage. The tool resolves this binding by run ID, ignores the static role setting, and accepts no role or letter argument. Switching packages requires no MCP restart. The adapter requires a successful Desk Kit tool event in the same run. When the Gateway omits the result preview, the adapter also requires matching start and completion events, exactly one new registration during that call, and its exact marker in the final reply. Plain paths and MEDIA markers have no authority. The tool is absent from patrol. Deploying or reconfiguring a Gateway is separate from running the adapter.

Run `python -B tests/test_personal.py` with `src` on `PYTHONPATH` and the adapter dependencies available. The Windows build entry is `tools/scripts/build-mash-personal.ps1`. It requires the separately maintained Paladin Web assets and role pack as explicit, hash-checked inputs. The ZIP excludes the role pack. The build adapts the pinned renderer in the output directory for local reading and interruptible touch. Verify it with `node tests/FgoPet.App.Tests/Stage/personal-stage.test.mjs <path-to-published-pet-stage-r4>` from the repository root.

The desktop handles idle timing, focus, privacy and physical interruptions locally. Diary and weekly writing cues require a new saved entry, successful mirror sync and a supported action. A topic preference changes local query ranking, with the latest vote taking precedence. Related queries can be selected while the original title is still excluded by the seven-day rule.

## Runtime

The target is Hermes Agent v0.23.4 with its native Python environment and MCP SDK 2.x. Use the same profile and Python environment for the adapter, MCP server and Cron scripts. The Gateway API server must be listening on IPv4 loopback with its native API Server Key available to that profile. The adapter reads the key from the native YAML configuration, environment or Hermes profile secret loader. Models, TTS and web search providers are configured by Hermes.

From an environment where the package is available, use:

```powershell
python -m hermes_mash doctor
python -m hermes_mash install
python -m hermes_mash run
```

`doctor` probes the authenticated Gateway model catalog and checks discovery, MCP configuration and declared TTS settings. `install` registers the stdio MCP server and the two silent Hermes Cron scripts in the active profile. Run it again to apply Cron expression changes. It checks for conflicting server or script entries before replacing anything it owns. `run` opens the Stage adapter connection and reconnects when the Stage restarts.

For local source development, add this package's `src` directory to `PYTHONPATH` before running the commands. For durable MCP and Cron registration, the same Python must be able to import `hermes_mash` without relying on the invoking shell's `PYTHONPATH`.

## Hermes configuration

Set adapter options under `plugins.entries.hermes-mash.config` in the active profile's `config.yaml`. [The configuration schema](config.schema.json) lists the available fields.

```yaml
plugins:
  entries:
    hermes-mash:
      config:
        role_id: official.mash
        tts_mode: off
        generation_profile: mash-generation
        proactive:
          mode: gentle
          min_cooldown_minutes: 30
          daily_budget: 8
        patrol:
          enabled: true
          cron: "0 9 * * *"
          catch_up_on_startup: true
          topics: []
          search_tool: web_search
        diary:
          enabled: true
          daily_summary_cron: "30 22 * * *"
```

Cron follows the Hermes profile clock, which defaults to local system time. When `patrol.topics` contains public search phrases (3–100 characters), patrol rotates through them by local date and searches one directly, without asking the model to pick. Otherwise it can select one lead from bounded recent letters, curated Hermes memory, earlier clipping titles and topic feedback, or skip. The managed worker has a 75-second deadline. It can search once, read at most three public sources and use the patrol Desk Kit's `journal_list`, `journal_write` and `stage_express`. A verified note still requires at least two fetched sources. When the results contain a public lead but extraction does not provide enough sources, patrol can save one clearly labeled search clipping with a source link, without a desktop gesture. Startup catch-up and Cron share the same daily claim.

Evening diary generation uses redacted recent letters, corrections, and available Focus and completed Todo facts. The scheduled diary creates at most one automatic page per local date. Short drafts are allowed; an explicit `SKIP` does not write a page. Both entry points use the same writer. Missing configuration, invalid drafts and provider failures produce a diagnostic without a page. A separate selector may add one optional visualId from the role’s approved inventory. This inventory starts empty. Existing stickerId values remain readable. After a completed conversation turn, the adapter can ask the isolated writer whether the existing automatic page for that day warrants a supplement. It appends only new paragraphs and respects SKIP. Personal mode also checks the pause and daily-notes settings. Cron remains responsible for the initial page in standard mode. A successful append saves a per-page input digest in journal.json so retrying the same evidence after restart does not regenerate the page. Ambient care keeps Stage's local interruption and cue policy and falls back to a silent nod on Focus completion when possible. Each generation call, including its Gateway checks, has a 25-second deadline. Without generation_profile, the diary stays blank and ambient care uses its offline behavior. Patrol may still use its own profile.

### Separate generation Gateway

Set `patrol.generation_profile` to select a dedicated generation profile for patrol alone. Patrol otherwise uses the adapter's shared `generation_profile`.

Use a dedicated Hermes profile in `profiles/mash-generation/` with its own loopback port and API key. Configure a provider in that profile. Keep the primary profile available for interactive letters and for patrol's native web provider. The profile name in `generation_profile` must match the generation Gateway's advertised model name.

```yaml
gateway:
  standalone: true
  multiplex_profiles: false
platforms:
  api_server:
    enabled: true
    extra:
      host: 127.0.0.1
      port: 8643
      model_name: mash-generation
platform_toolsets:
  api_server: []
agent:
  max_turns: 1
memory:
  memory_enabled: false
  user_profile_enabled: false
```

Set a distinct `API_SERVER_KEY` in the generation profile's own `.env` and start that profile's Gateway separately. The adapter checks the isolated configuration, authenticates to the named listener and checks its reported API toolsets before sending generation requests.

Enable `proactive_only` or `all_replies` to use the configured Hermes TTS provider. The adapter assembles a PCM WAV in the Stage cache and uses FFmpeg when a segment needs conversion. Microphone capture and realtime voice capabilities remain disabled.

## State and protocol

- Stage discovery uses `runtime/stage-endpoint.json` below `FGO_PET_STAGE_ROOT` or the standard Windows Stage root. Audio goes under the same root at `runtime/tts-cache/`.
- Selected PDF and DOCX files are staged under the same root at `runtime/staged/` when sending a letter. The adapter supplies only a bounded excerpt to Hermes. DOCX uses the standard library. PDF requires `pypdf` in the adapter's Python environment, available through the `hermes-mash[pdf]` extra. If it is absent, the turn returns `DOCUMENT_PARSER_UNAVAILABLE`.
- Adapter data lives in `HERMES_HOME/mash-data/<roleId>/`. Each role's history and revision are stored together in an atomically replaced `letters.json`. The journal and its correction records are committed together in `journal.json`.
- Main Channel identity stays stable across letters. Tear and branch create a new Hermes API session with a bounded source preview and recent turns. Hermes keeps its own context window and memory retention. Deleting a letter removes the adapter archive and returns a versioned Stage receipt.
- A memo receipt acknowledges the durable adapter journal and correction overlay. Every turn includes the overlay and current Stage profile. Agents cannot create, replace or remove legacy memos. Corrections stay local to the adapter and do not modify native Hermes memory. See [migration safeguards](MEMO-MIGRATION.md).
- Stage publishes `focus_done` after the Focus owner commits a work phase, `idle_resumed` from the desktop activity sensor, and `cue_clicked` from the Stage cue. Stage decides whether to present immediately or queue a cue. The adapter records the acknowledgment to update cooldown and budget.
- The MCP tools are `stage_express`, `journal_write`, `journal_list`, `journal_remove`, `focus_control` and `todo_board`. Todo changes use the Stage ETag, and completing a task with open steps requires explicit confirmation.
- Todo paper marks use `low` for ordinary tasks (the Stage creation default), `normal` for important tasks and `high` for urgent tasks. Omit priority on update to preserve the current mark.

## Verification

Run the Python integration suite and the Stage runner from the repository worktree with an interpreter that has the project's dependencies and pytest.

```powershell
$env:PYTHONPATH = Join-Path (Get-Location) adapters/hermes-mash/src
python -m pytest -q adapters/hermes-mash/tests
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L3 -- python adapters/hermes-mash/tests/conformance_adapter.py
```

The L3 launcher runs the shipping adapter entry point against a temporary Hermes home and a synthetic loopback Gateway. Native probes exercise the installed Hermes parser and Cron scheduler without model calls.

## Bundled Stage runtime

The Windows bundle starts the public desktop entry point and manages Hermes under the app's local state root. The default template reserves `mash-bundle-generation` for a separate loopback Gateway with an empty API toolset, one turn per request and independent memory and session state. Managed setup can pass the selected provider's API-key variables to this process. An explicitly configured generation profile keeps its own configuration and lifecycle.
