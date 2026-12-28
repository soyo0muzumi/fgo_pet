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
python -m hermes_mash init-soul
python -m hermes_mash run
```

`doctor` probes the authenticated Gateway model catalog and checks discovery, MCP configuration and declared TTS settings. `install` registers the stdio MCP server and the two silent Hermes Cron scripts in the active profile, and seeds `SOUL.md` only when absent, using the profile-local `SOUL.seed.md` (if present) or the generic [SOUL.mash.md](SOUL.mash.md) example. `init-soul` seeds on demand; `--force` explicitly resets to that seed. Keep custom persona, preferences, memories and dialogue in each Hermes profile outside the repository. A local seed must be UTF-8, at most 64 KiB, and contain the four ordered anchor/evolving markers once each. Existing `SOUL.md` is not modified during installation, and an invalid seed never overwrites it. Run `install` again to apply Cron expression changes. It checks for conflicting server or script entries before replacing anything it owns. `run` opens the Stage adapter connection and reconnects when the Stage restarts.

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

Evening diary generation uses redacted recent letters, corrections, read-only snapshots of Hermes global memory (`memories/USER.md` and `memories/MEMORY.md` when enabled in Hermes config), any evolved companion notes extracted from the active Mash profile's `SOUL.md` evolving block (`<!-- mash-soul:evolving:start -->` … `<!-- mash-soul:evolving:end -->`), and available Focus and completed Todo facts. The scheduled diary creates at most one automatic page per local date. Short drafts are allowed; an explicit `SKIP` does not write a page. Both entry points use the same writer. Missing configuration, invalid drafts and provider failures produce a diagnostic without a page. A separate selector may add one optional visualId from the role’s approved inventory. This inventory starts empty. Existing stickerId values remain readable. After a completed conversation turn, the adapter can ask the isolated writer whether the existing automatic page for that day warrants a supplement. It appends only new paragraphs and respects SKIP. Personal mode also checks the pause and daily-notes settings. Cron remains responsible for the initial page in standard mode. A successful append saves a per-page input digest in journal.json so retrying the same evidence after restart does not regenerate the page. Ambient care keeps Stage's local interruption and cue policy and falls back to a silent nod on Focus completion when possible. Each generation call, including its Gateway checks, has a 25-second deadline. Without generation_profile, the diary stays blank and ambient care uses its offline behavior. Patrol may still use its own profile.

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

The personal Windows host can attach a private, optional `stageObservation` snapshot to an ordinary Mash `letter.send` on the same connected Hermes L3 session. The snapshot describes the host's selected activity, reason, posture, emotion, motion restrictions and mapped actions. The host samples the selection before sending a letter and omits hidden or stale state. The adapter rejects snapshots older than five seconds, invalid category values and mismatched roles. It discards unrecognized fields. It forwards only allowlisted categories in the current turn's instructions. Original linked brief sessions retain their native input and session ID.

`invitationSelected` records a click on an invitation for the same letter, role and connection for up to five minutes. A successful send consumes it. It conveys no approval or read receipt. Available mappings grant no tool permissions and cannot confirm what appeared on screen. The observation is omitted from the adapter's saved letter turns.

### Reading notes

Personal scheduled searches can use the configured personal `generation_profile` for one additional reading request per eligible search. The reader uses the same isolated zero-tool Gateway as personal topic selection. It receives a fixed catalog label and up to three numbered excerpts of at most 1,200 characters each. The adapter filters links and common sensitive patterns locally. It supplies no source URLs, letter history, user profile or attachments to the reader. Reading and selection are separate calls and may incur provider charges. The search and extraction counter does not include model calls.

A note requires two distinct public hosts with different passages. The adapter filters near-duplicate excerpts before requesting a comparison and checks the same source numbers when validating the reply. A manual and its source page can share most of their text. In that case the reader receives only the first copy. The remaining passages keep their original numbers, and the clipping keeps its source links.

Each point must reference a passage sent to the reader and supply a short exact match within it. The adapter restores titles and links from the original search results. It saves paraphrased points in the clipping and a comparison and question in its annotation. The raw excerpts and evidence fields are discarded. Matching text checks attribution only. The comparison is a model interpretation of excerpts and can be mistaken.

Missing configuration, insufficient material, abstention or a rejected result leaves the original list or lead intact. Reading never triggers another search. Existing clippings are not reprocessed.

### Topic reminders

In personal mode, returning from idle can prompt one invitation to chat or look at a reading list together. The evening check-in can also use a topic after confirming activity that day. An ordinary idle return with no suitable topic stays quiet. Morning, lunch and Focus completion keep their usual wording. The desktop's interruption checks, pause switch, invitation limit and cooldown still apply.

Selection uses the current role's automatic reading lists from the last seven local dates. A list needs a known catalog label and links to at least two distinct public hosts. Ordinary reading invitations also need a match in recent user text or positive topic feedback. A validated comparison from Mash's own reading catalog can qualify independently as described below. Negative feedback suppresses the corresponding topic. The selector skips unverified leads, native brief sessions and excluded topics. It never initiates a web search. The desktop search switch controls collection of new material.

The adapter ranks up to three candidates locally. Set `proactive.generation_profile` under the personal profile's `hermes-mash` plugin config to use the separate zero-tool Gateway for topic invitations alone. This setting takes precedence over the shared `generation_profile` for this decision. It does not enable searches, the reading model or diary writing.

When this topic-specific profile is configured, a personal Mash invitation can draw on completed exchanges, confirmed interests, topic feedback and shared activities even with no clippings. Local matching considers up to 16 user turns from the past seven local dates, excluding file turns and imported briefs. The adapter uses a fixed subject catalog, checks corrections and negative preferences, and can offer a conversation after at least ten minutes of Focus today or a completed Todo. Task titles, exact durations, preference text and conversation excerpts stay out of the selector request. These invitations do not create journal entries.

Each eligible opportunity allows one generation request and may incur provider charges. The selector sends only numbered catalog labels, mention and follow-up flags, age in days, and the occasion and time of day. Letter excerpts, entry IDs, page text and URLs stay out of the selection request. The model can decline with `SKIP` or choose a candidate, opening gesture and expression together. The adapter accepts a single line such as `1 nod happy`. Gestures are `nod`, `thinking`, `greet_proactive` and `hold` (go directly to the letter). Expressions are `happy`, `serious`, `shy`, `surprised` and `sleepy`. A legacy number alone retains the original invitation. The existing letter flow resolves the chosen clipping when the user replies with its reference.

Without a generation profile, the first local match is used. A declined, invalid, failed or stale selection sends no invitation and consumes no invitation slot. After selection the adapter can use a validated reading annotation locally. A clipping without one retains the short invitation to read together.

For a conversation the selector may add a second line containing a short question. A local question covers missing or unsuitable phrasing. A temporary reference connects the delivered question to the first matching reply on the same active letter and adapter connection. It expires with the invitation's time allowance and is discarded on use. The ordinary reply model receives the question as context. The user's message stays unchanged. The delivery ledger uses opaque topic keys and stores no question text. Repeated mentions of the same subject on one local date share a key.

On the personal desktop `queued_cue` reserves the invitation slot while its preview is pending. Stage sends `spoken` once the preview has a visible rendering opportunity. The status is independent of voice playback, opening and discussion. If the preview expires unseen, the reservation and cooldown still apply. The topic remains eligible for a later opportunity and a one-time follow-up remains available.

For a proposal linked to a clipping, Stage's `spoken` acknowledgment suppresses further reminders about that clipping for the rest of the local day, even if it is later dismissed. The usual cooldown and daily budget still apply. Other related clippings remain eligible.

The adapter records a discussion for the active role only when the letter explicitly references a valid topic via `topicRefId`, the archive contains a new pair of nonblank text turns, and Stage accepts `turn.completed`. Opening a letter, rating a topic, or mentioning similar words does not count. Existing discussion records are preserved.

### Invitation timing

Personal Mash checks today's messages within the same 16 completed text exchanges before sending invitations, including morning, lunch, evening and Focus reminders. An explicit request for a quiet day still applies after an unrelated question or a restart while the request remains in that window. The user can explicitly welcome invitations again. A brief quiet request applies to the latest exchange only. A direct statement about being busy or in a meeting pauses invitations for up to one cooldown period (60 minutes in personal mode) or until the next eligible exchange. Returning to the conversation leaves the desktop's safety checks and delivery cooldown in force.

A request to leave a recognized subject alone today covers that subject and matching reading invitations. Other subjects remain available. The request itself provides no evidence of interest for future invitations. A later explicit request to resume that subject can lift the pause on the same day.

Focus and completed Todo invitations can be paused, declined and resumed separately. An explicit future opt-out naming one activity applies to that activity even in a reply to another invitation. A successful request to resume still requires matching activity on the day of the invitation. The usual Focus completion reminder is independent of these invitations.

With a topic-specific generation profile, repeated numbered Stage events with the same role, local date, letter revision, occasion and candidate set share one selection attempt per cooldown. This also covers a decision to skip, a failed request or an invalid reply. The adapter keeps at most 16 attempts in memory for the current connection. Reconnecting resets this short history. It preserves the delivery budget and cooldown in the role's ledger.

After Stage acknowledges a topic as `spoken`, dismissing it or letting its bubble time out gives other topics priority. With dismissals on three distinct dates in the last seven local dates (the personal `ignore_limit`), the adapter pauses the dismissed topic keys until that count falls below the limit. Different topics count toward the same threshold. A new signal with a different key can still qualify. An expired queue entry, an opened invitation with no reply or a record without a delivery date does not count toward this threshold. These dismissals never create a negative preference or a discussion record.

### Replies and follow-up questions

Personal Mash uses local Chinese-language cues in a linked text reply. Postponement, changing the subject and declining an invitation do not count as discussions. Postponement extends the normal quiet period and leaves the subject eligible on a later date. A change of subject ends that thread. An explicit opt-out suppresses the related subject across conversations and readings until the user explicitly invites it back or selects more of a related reading. A timeout or an unanswered invitation never establishes a dislike. These rules are conservative heuristics and cannot resolve every ambiguous sentence.

An ordinary completed message can also opt out when it explicitly names a single catalog subject and asks to stop in future. It uses the same opaque subject key as a linked reply. A temporary pause, quoted example, specific item or ambiguous subject does not establish that long-term choice. Matching a reading against recent letters requires an eligible completed exchange. A third-party example alone can neither establish nor cancel an independently confirmed interest.

The adapter looks for unfinished work in the same seven-date window as other conversations. Within the same letter, adjacent short progress updates can carry forward an unambiguous activity for up to two hours between updates. A clear completion can close the preceding issue. Separate recognized details such as a turning motion and lip sync can have different outcomes. The adapter checks for later completion, corrections and opt-outs before proposing a follow-up.

A follow-up requires a new local date and at least twelve hours since the latest progress update. A definite unresolved problem also holds back a generic invitation or clipping on the same subject during that time. A slow pace alone still permits a light invitation. The selector receives the fixed subject label and existing flags. The adapter chooses the specific question locally. Stage's `spoken` acknowledgment consumes that follow-up once, even if the user does not answer. A cue that expires before display can be reconsidered.

The existing per-role `proactive.json` ledger stores response kinds, local dates and opaque subject and turn references. The adapter derives details from available letters at selection time, without copying excerpts to the ledger, changing the relationship profile or writing Hermes memory. This adds no model requests or new Stage operations.

### Picking up a conversation

With the personal topic profile enabled and invitations allowed, an explicit question such as “上次我们聊到哪了？” can add one temporary cue to the current ordinary Hermes request. It uses only catalog names and the last supported status in the active letter. The user can name a subject or a specific detail. An ambiguous request gets no cue. The original message and session stay unchanged. The separate topic selector receives no recap, letter text or detail.

The adapter considers up to 16 completed text exchanges over seven local dates. It excludes file turns and imported briefs and checks corrections, withdrawals, pauses and negative feedback. Asking for a recap supplies no new progress or independent reading interest. A short reply can pick up a named subject in the same letter. A new letter or an intervening file exchange breaks that link. These local Chinese-language patterns can miss indirect references.

Personal Mash keeps the on-screen recap local when a new sheet opens manually, after inactivity or on a new day. It omits both the previous letter preview and the raw history from that first ordinary request. With the topic profile enabled and invitations allowed, a named continuation or a clearly related update can receive one temporary cue from the preceding letter's final completed user exchange on the same or preceding local date. Only fixed subject names, supported details and status language can appear. A reference to yesterday requires a matching local date and a reference to just now requires a gap of at most two hours. A generic request to continue does not restore another letter's text.

Selecting an archived letter to continue explicitly retains its existing bounded history behavior. Before a first reply commits, different personal message IDs select distinct new sessions. An exact retry keeps its original session ID. Later messages use the committed session. These rules govern adapter-supplied context and leave the Hermes memory system and the local archive format unchanged.

Run `python -B -m unittest discover -s tests -p test_personal_continuation.py` from the adapter directory with its source directory on `PYTHONPATH`.

Run `python -B -m unittest discover -s tests -p test_personal_boundaries.py` for the request and invitation checks. Run `python -B tests/test_personal_month.py` with the same environment for three independent 30-day simulations. Each uses a temporary local state directory and synthetic external responses. Standard output contains one JSON event summary per scenario.

Run `python -B tests/test_personal_ninety_days.py` in the same environment to replay 90 consecutive days in a single temporary archive. The replay includes restarts, changes of subject, expired previews, corrections, activity invitations and sustained load. Its JSON summary contains event types and outcomes without letter text or task names.

### Mash's interests and changing views

When the user asks about a specific subject, the adapter limits recalled perspectives to that subject. A general question can recall up to two. Recognized questions about Mash and requests to guess a user preference supply no independent evidence of a user interest, including for related clippings. A separate statement in the same message can still contribute.

With the topic-specific generation profile enabled, the same invitation decision can also offer a catalog subject and an angle from Mash's perspective. The selector sees the angle as part of the fixed label. It receives no additional fields or requests. A local sentence preserves the chosen perspective. A malformed decision still cancels the invitation. A well-formed decision with a short Chinese question missing its salutation uses the local question for that angle.

* An active evening can introduce a curiosity without asserting a reading experience or a preference on the user's part. The same quiet checks apply to a default evening check-in.
* A discovery needs an automatic interest entry with a validated two-source comparison. The invitation uses the saved observation and question locally. A list of links alone cannot qualify.
* A provisional view needs evidence on two distinct local dates within the existing seven-date window. Evidence can come from verified comparisons and completed exchanges where Mash contributed a relevant thought. Repeated identical contributions count once. A consistent angle across dates can narrow the choices. Unfinished topics keep their existing follow-up window.
* Only a Stage `spoken` acknowledgment establishes a shared perspective. These personal invitations are spaced at least two local dates apart. An explicit counterexample in a successfully bound reply can offer a second angle from the third date after sharing, while the original evidence remains available. An objection does not grant a permanent preference or opt-out.

For direct questions about Mash's interests, the adapter can include up to two recent, still-supported catalog perspectives in the ordinary conversation context. It rechecks the role, corrections, recent evidence and opt-outs. The delivery ledger retains the sharing date and opaque view and reply references. No letter text or generated phrasing is copied into it. The adapter does not edit Hermes memory, persona files or tool permissions. The main conversation Gateway continues to use its own tool policy.

An earlier short answer to a delivered question can still support a view after a later objection. The adapter checks the original reply reference against the same 16 recent exchanges over seven local dates. Deleting the source letter or losing that exchange from the window removes its contribution.

Run `python -B -m unittest discover -s tests -p test_mash_interests.py` in the adapter test environment.

### Personal reply status

The Gateway can return a model catalogue while a local model service is still starting. For a personal letter on the main route, the bridge can check the OS listener table with the optional `psutil` module. It only recognizes a single selected custom provider at an explicit IPv4 loopback HTTP port with no configured fallback. The check has a half-second budget and sends no request. An absent listener can produce a send-time notice in the composer. An ambiguous route or an unavailable check leaves the ordinary wait behaviour in place.

After 12 seconds without reply text the composer offers to keep waiting or stop. After 30 seconds it suggests checking the model service. Tool execution, questions and approvals take priority. The notices stay out of the letter, model context and tool receipts. They never resend or stop a turn.

### Personal expressions

The personal Desk Kit exposes `stage_express(run, action_id?, emotion?)` only through the host's existing MCP tool policy. For an opt-in profile that already uses file delivery, the narrow allowlist is `mcp_servers.mash-desk-kit.tools.include: [deliver_file, stage_express]`. The adapter does not edit that policy. The desktop, adapter and personal MCP process must use the same local state root. General and patrol tools retain their existing signatures.

For a personal Paladin desktop with the [local dialogue bank](../../src/FgoPet.App/Stage/README.md#personal-dialogue-recordings), setting `mcp_servers.mash-desk-kit.env.MASH_DIALOGUE_VOICE` to the string `"1"` adds the optional `voice_id` argument to that tool. Omitting the setting restores the original signature. No additional tool permission or model request is required.

The adapter describes the available Japanese lines in the current turn's instructions. Silence is the default. The model can add one offered ID to the same action or emotion call when its meaning fits the intended reply. The temporary delivery lease restricts the choice to this turn. Quiet requests, attachments, invitation selections and soft follow-ups receive no voice options. The tool cannot supply audio, paths or speech text. The desktop decides whether the recording can play.

D05 belongs exclusively to the separate proactive topic selector. An optional final ` D05` on its first decision line requests a new-letter cue. The adapter strips the choice from the displayed text. The desktop checks that the invitation is still present and held before playing it.

Check the Python executable configured for the Desk Kit itself when a tool can be found but invocation reports an unknown name. It needs the adapter dependencies including the MCP SDK. Verify stdio initialization, both tool registrations in the active profile and a turn-bound call after a runtime change. The isolated server test uses a temporary profile, a real MCP child and simulated Stage receipts.

Only an ordinary, non-topic letter with managed delivery and a fresh idle observation makes a turn eligible. The personal tool resolves the active role, letter and eligible action IDs from the temporary delivery lease. It accepts a listed action, a published emotion, or both. The desktop rechecks the connection, role, active turn, renderer and local priorities before accepting at most one request per turn. There is no automatic retry.

The adapter includes examples for the available actions and emotions in the current turn's instructions. The model decides whether to react. Ordinary questions, requests for quiet and ambiguous messages can go straight to a written reply. A deliberate expression on the daily player suppresses the automatic end-of-turn nod. Recent confirmed actions and faces are left out of the next examples without changing the eligible tool arguments.

For eligible personal text replies, a clear Chinese conversational cue can suggest concern, anticipation or a light tone. The adapter keeps a short cue in memory for up to two more exchanges within 15 minutes of the first signal and the same local date. A compatible follow-up may offer a single face-only example from the current catalog. A short acknowledgment, a matching or unknown desktop expression, a resolved concern or the last follow-up gets a written-response suggestion without the tool reminder. These are optional instructions. The model still chooses the response, and a desktop observation cannot confirm how a previous expression looked.

Only the latest reply acknowledged by Stage on the same connection, role, channel and active letter can carry the cue forward. A new topic, withdrawal, correction, attachment, failed turn, unavailable desktop observation or restart breaks the link. The adapter does not rebuild it from archived text, copy it into the proactive ledger or send it to the separate topic selector. It requires no extra model calls or changes to file delivery, playback or tool permissions. Ambiguous or indirect wording can miss the local patterns.

Run `python -B -m unittest discover -s tests -p test_personal_emotion.py` from the adapter directory with its source directory on `PYTHONPATH`.

For sessions in which the model copies an earlier tool call, the optional [mash-stage-turn](plugins/mash-stage-turn) plugin can repeat the current binding beside the latest user message on the provider request copy. Enable it only in the local `mash` profile using Hermes plugin management. The plugin requires Hermes' `llm_request` middleware, an API server session with a desktop Mash ID, a single valid system binding and a final user message. It leaves the letter, stored history, tool permissions and tool arguments unchanged. A stale call still fails the original lease check. Disabling the plugin leaves the adapter's turn instructions in place.

Check `data.outcome` in a successful tool response. `rendered`, `partial` and `substituted` describe the first Canvas draw for the requested components. `body` checks the resolved clip, `face` checks a drawn facial patch and `symbol` checks a separate emotion mark. A symbol alone counts as partial. `rejected`, `interrupted` and `unconfirmed` provide no proof of drawing. An older host returning only `accepted: true` yields `unconfirmed`.

The host keeps one short-lived terminal result in memory. The next eligible ordinary send on the same connection, role, appearance, package version and letter can include `stageObservation.lastExpression` for up to 90 seconds. The desktop consumes it on successful dispatch. The adapter validates the requested categories, outcome, reason and component flags before including it in turn instructions. No correlation IDs, free text, extra request or tool permissions are needed.

* `completed` means all requested components reached the renderer's end checks. The body checks the matching final pose and return. An expression checks a sustained target and release. An ongoing thought can continue until the turn ends.
* `partial` and `substituted` describe which requested components met those checks. Only a `true` body or face flag counts for that component.
* `interrupted` covers a superseding interaction or unavailable surface. `unconfirmed` covers missing evidence, a long rendering gap or a timeout. Neither triggers replay.

The terminal result concerns the observed performance interval. It cannot certify every intermediate frame, audio playback, visibility to the user, delivery or acceptance. Run `python -B -m unittest discover -s tests -p test_stage_observation.py` from the adapter directory with its source directory on `PYTHONPATH`.

- Stage discovery uses `runtime/stage-endpoint.json` below `FGO_PET_STAGE_ROOT` or the standard Windows Stage root. Audio goes under the same root at `runtime/tts-cache/`.
- Selected PDF and DOCX files are staged under the same root at `runtime/staged/` when sending a letter. The adapter supplies only a bounded excerpt to Hermes. DOCX uses the standard library. PDF requires `pypdf` in the adapter's Python environment, available through the `hermes-mash[pdf]` extra. If it is absent, the turn returns `DOCUMENT_PARSER_UNAVAILABLE`.
- Adapter data lives in `HERMES_HOME/mash-data/<roleId>/`. Each role's history and revision are stored together in an atomically replaced `letters.json`. The journal and its correction records are committed together in `journal.json`.
- Main Channel identity stays stable across letters. The standard adapter starts tear and branch sessions with a bounded source preview and recent turns. [Personal Mash](#picking-up-a-conversation) reserves that history transfer for explicit continuation. Hermes keeps its own context window and memory retention. Deleting a letter removes the adapter archive and returns a versioned Stage receipt.
- A memo receipt acknowledges the durable adapter journal and correction overlay. Every turn includes the overlay and current Stage profile. Agents cannot create, replace or remove legacy memos. Corrections stay local to the adapter and do not modify native Hermes memory. See [migration safeguards](MEMO-MIGRATION.md).
- Stage publishes `focus_done` after the Focus owner commits a work phase, `idle_resumed` from the desktop activity sensor, and `cue_clicked` from the Stage cue. Stage decides whether to present immediately or queue a cue. The adapter records the acknowledgment to update cooldown and budget.
- The MCP tools are `stage_express`, `journal_write`, `journal_list`, `journal_remove`, `focus_control` and `todo_board`. Todo changes use the Stage ETag, and completing a task with open steps requires explicit confirmation.
- Todo paper marks use `low` for ordinary tasks (the Stage creation default), `normal` for important tasks and `high` for urgent tasks. Omit priority on update to preserve the current mark.

## Verification

Run the Python integration suite and the Stage runner from the repository worktree with an interpreter that has the project's dependencies and pytest.

```powershell
$env:PYTHONPATH = Join-Path (Get-Location) adapters/hermes-mash/src
python -m pytest -q adapters/hermes-mash/tests
python -B -m unittest discover -s adapters/hermes-mash/tests -p test_personal_cadence.py
node --test tests/FgoPet.App.Tests/Stage/letter-wait.test.mjs
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L3 -- python adapters/hermes-mash/tests/conformance_adapter.py
```

The L3 launcher runs the shipping adapter entry point against a temporary Hermes home and a synthetic loopback Gateway. Native probes exercise the installed Hermes parser and Cron scheduler without model calls.

## Bundled Stage runtime

The Windows bundle starts the public desktop entry point and manages Hermes under the app's local state root. The default template reserves `mash-bundle-generation` for a separate loopback Gateway with an empty API toolset, one turn per request and independent memory and session state. Managed setup can pass the selected provider's API-key variables to this process. An explicitly configured generation profile keeps its own configuration and lifecycle.
