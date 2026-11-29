# FGO Pet

**English** | [简体中文](README.zh-CN.md)

FGO Pet is a Windows 11 desktop companion inspired by Fate/Grand Order servants. It combines a desktop pet, focus sessions, daily activity, Todo items, AI dialogue, memory, Agent tasks, and optional speech in a local-first desktop experience.

The application uses WPF and .NET 8. Servant artwork, persona data, and knowledge are installed separately through data-only `.fgopetpack` packages. Model and Agent integration are optional; the pet and focus features remain available offline when they are not configured.

## Current release

**v0.1.2 is available for external testing as a Windows x64 ZIP.** It is a test build, not a signed or auto-updating public release.

Requirements:

- Windows 11 x64;
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0);
- at least one compatible `.fgopetpack` role package.

See the [v0.1.2 external testing notes](docs/release/0.1.2-test-notes.md) for scope, limitations, and the feedback template. See the [roadmap](docs/roadmap.md) for current and next-version priorities.

## Feature overview

- **Desktop companion and windows** — the pet stays on the desktop; chat and settings are independent taskbar windows, and the task panel adapts to available width.
- **Focus and Today** — preset or custom Pomodoro sessions (5–99 minutes of focus), pause and recovery, a daily timeline, and servant bond progress.
- **Dialogue and memory** — multi-turn conversations, history recovery, role persona and knowledge, with user-reviewed memory candidates.
- **Local stickers (current source)** — optional Mash text-and-sticker replies from a local catalog, with separately enabled collection of public web images into a managed library. Artwork is not bundled; see the [configuration guide](docs/guides/local-stickers.md). Conversation quality still requires user acceptance.
- **Todo and Agent** — tasks require confirmation before dispatch; Agent sources and project access are deny-by-default, while stop and unknown outcomes require source confirmation or explicit review.
- **Speech** — optional synthesis, auto-read, manual playback, stop, and retry; speech failures do not block other features.
- **Data and privacy** — safe sharing exports, private backup and restore, conversation deletion, and local data controls.

## ZIP quick start

1. Compare the ZIP SHA-256 with the supplied `SHA256SUMS` entry.
2. Extract the complete ZIP into a normal user-writable directory. Do not run it from inside the archive.
3. Start `FgoPet.App.exe`.
4. On first launch, import a `.fgopetpack`, choose an appearance, and set it as the active servant.
5. Configure an AI model, Agent, or speech provider only if needed; each setup can be skipped.

Role packages cannot execute code. FGO Pet validates their manifest, compatibility, paths, and file hashes. The application ZIP and `.fgopetpack` files are separate artifacts; do not embed a role package inside the application archive.

## Everyday use

- Select the pet controls to open chat and common actions.
- The workspace sidebar provides chat, Todo, focus, and settings; chat history and new conversations are available in the chat header.
- Sent messages appear on the right in content-sized bubbles; long text wraps within the available width.
- Chat first opens beside the character. Drag the compact window's top grip to reposition it; hiding and reopening keeps that position for the current run. Character movement does not pull Chat along, and screen changes keep it within the available work area.
- Chat uses one input card with editing above a fixed send/stop toolbar. Long drafts grow with available window space, then scroll internally; reading older messages keeps your place. Jump to bottom stays outside reply text, and empty context rows take no space. Copy remains keyboard accessible and confirms successful completion.
- History shows conversation titles and local times, 50 conversations per page; use Load more for older conversations. Select a title to continue chatting, or confirm deletion of one conversation. Deletion is unavailable while a reply is running and preserves approved memories. Data settings provide export, backup and restore, and bulk cleanup.
- Settings opens in its own window with Companion, Services, 她与你, and App groups. Pages share one heading and responsive forms; narrow windows use a top navigation selector. Light/dark colors follow the effective host theme, and recoverable drafts survive page changes. Connection testing and saving remain separate actions.
- **关系与成长 (Relationship & growth)** brings Memory and Understanding into “她记得的 / 她的想法” tabs. Saved memories open first; candidates, sources, corrections and settings expand on demand. Chat shows a review notice after a new memory candidate is saved for the current conversation. The two owners retain separate data, commands and approvals; browsing grants no access or model calls.
- Choose a **project folder** under Chat's image and context panel to set both the project identity and the current conversation's directory access, without registering an external Agent project. Changing or removing it preserves the unsent draft and revokes the old directory grant. Opening history restores the project identity but requires selecting the folder again for file access. Choosing a folder does not automatically send its contents, authorize external Agent execution, or bypass existing write approvals.
- Sending from compact chat keeps the current turn nearby and grows the window as the reply streams. At the height limit, replies scroll while the composer stays available; full reading opens when you choose Expand.
- The system tray can show the pet, open settings, or exit the application.
- `Esc` closes the current overlay or returns one level; primary controls expose keyboard focus and visible state feedback.

### AI model

Manage multiple model configuration profiles under **Settings → 对话 → 对话模型** (with built-in presets for cloud and local services including OpenAI, DeepSeek, Moonshot/Kimi, SiliconFlow, Ollama, LM Studio, and more). Each profile maintains its own display name, Base URL, saved model list, and API key. Testing the connection does not save drafts; only an explicit "Save connection" activates the configuration. API keys are stored under `fgo-pet/provider/<profileId>` in Windows Credential Manager (local loopback presets support key-optional operation) and are never written to settings files or exports. Drafts are isolated per profile; saved keys are never echoed back to the form. Each profile can store multiple model entries (via discovery or manual addition) with per-model context and output limits; the chat window model selector lists enabled models within the active profile, with cross-profile switching handled in Settings.

The following context, memory and ambient awareness changes are on the development branch, with real-provider and native Windows acceptance still pending.

Context capacity comes from a manual override, provider metadata, or known model information, in that order. An unknown model uses a clearly labelled conservative estimate. Requests reserve space for the selected output limit and count the complete prompt and tool definitions; estimates are not exact tokenizer counts.

New conversations can retrieve earlier messages from the same servant and project, with links to their source conversations. History defaults to the current project; turn off that filter to open older conversations from other projects. Unassigned history is separate from project history. Ambiguous references prompt a clarification.

Long conversations compact older complete exchanges while retaining recent raw messages and the current Todo draft. Compaction preserves the original history and survives restart and private backup restore. It also works when long-term memory is disabled. If compaction cannot safely fit the request, the input is retained and the app reports the problem.

Summary generation uses a separate budget based on the model's context window, independent of the normal reply limit. Native conversations can search and reread compacted original messages within the current conversation, role and project to recover details omitted by a summary. Summaries remain lossy; retaining the originals does not guarantee that every detail is present in each model request.

Ordinary and Native conversations receive fresh system-clock context directly. Native conversations can also reuse available tool evidence from the same conversation, role and project. Longer tool histories share the existing bounded compaction and retention rules; this is not unlimited archival. Each send permits up to 32 model requests and 64 tool calls, including summary work, with a final-response reservation. Browser access stays disabled until an explicit local grant and Chrome connection approval. Native conversations can open and read pages, click elements and fill text; each click or fill requires separate confirmation and a recent page snapshot. See the [Chrome integration guide](tools/integrations/chrome-browser/README.md) for permissions and interaction limits.

**Settings → 连接 → 联网与搜索** provides separate search and Chrome controls and connection tests. Web search tries DuckDuckGo first and can use Exa through a local uv installation of Agent Reach 1.6.1 if DuckDuckGo limits or blocks the request. To authorize this fallback with an existing DuckDuckGo grant, turn search off and enable it again. Enabling Chrome includes on-demand page images, and existing text-only grants require a one-time upgrade. A successful connection test reflects the connection at the time of the test. See the [search runtime guide](tools/integrations/web-search/README.md) for the bundled DuckDuckGo component.

Long-term memory candidates show their evidence and scope and require approval. Alongside stable facts and preferences, meaningful events, project milestones, corrections, plans, and shared experiences can become candidates when grounded in the current user message and worth recalling later. The preceding completed exchange can clarify references in the same conversation. Replies use local full-text search over enabled memories with separate labels for confirmed and automatically recorded entries. When no entry matches, the conversation proceeds without memory results. General servant preferences can be recalled across projects. Project memories stay within that project. Corrections select an exact memory and version, and edits, disabling and deletion take effect on subsequent requests.

The memory settings offer an opt-in for recording low-risk experiences supported by verifiable user messages. Memory can consolidate duplicate reports, add details, and link a new state to its earlier history. Relevant records can appear in conversation as unreviewed past statements. Deleting a required source removes dependent automatic records and marks affected confirmed memories as having incomplete sources. The per-servant limit of 200 entries and 40,000 characters includes both kinds of memory and disabled entries. When either limit is reached, new writes that would exceed it stop. Budgeting, compaction and memory mechanisms draw on the pinned MIT sources in [Third-party notices](THIRD-PARTY-NOTICES.md).

An optional local experience index can associate related messages from separate conversations within the same role and project. It runs when you explicitly start a new desktop conversation, and linked originals are available through on-demand experience search. This feature is off by default.

### Ambient awareness (development branch)

Settings → 关系与成长 → 她的想法 → Settings includes a separate **Ambient awareness** card. Activity context defaults on for Focus, reminders and the shared local Todo book; that task book is shared across companions and projects. The clock remains available independently. Application overview defaults off: explicitly save approval for the current model to include application names, foreground status and window counts. This overview does not read window titles or content. Changing the model requires saving approval again.

**Allow a window** lists open window titles only when clicked. Choosing one permits repeated background text reads of that same window during the current app session. Scope, model or window-title changes, closure and revocation invalidate the permission; choosing another window replaces it. The host samples approved sources every 15 seconds, and observations expire after two minutes. Opening the page does not enumerate windows or grant access.

**Allow limited background thought** defaults off. Once explicitly enabled, meaningful changes can trigger a model request without a new user message. Each activity permits at most one request, with a minimum five-minute interval between background requests within one app session and an independent allowance of six calls per rolling 24 hours, adjustable from 1 to 24. Each request is capped at 4,096 input tokens and 384 output tokens, additional to chat and memory extraction. No tools are offered, and this work does not initiate messages or rewrite long-term Understanding. Its tentative result can inform later conversation only while its source context remains current. Input limits may shorten or omit sources; a result does not establish that the whole source was read.

### Understanding review (development branch)

Settings → 关系与成长 → 她的想法 separates saved interpretations, items waiting for approval and archived items. Automatic understanding is opt-in for the current companion/project and model recipient, starting with new material. Proposals require review; Bounded mode permits independently checked low-impact interpretations to take effect provisionally. Reading, external processing, saving and conversation use remain separate choices. The adjustable daily allowance defaults to 12 background dispatches shared across scopes, including classification and retries; proxy-internal retries may add upstream calls. Foreground chat takes priority. Correcting does not approve a candidate; forgetting removes its versions while keeping original messages. Opening the page does not grant permissions or trigger a model request.

### Local scene tools (development branch)

Native conversations can inspect a Todo's complete details with `todo.get` and resume the exact paused Focus session with `focus.resume`, retaining the existing owners. Only `focus.resume`, `reminder.create` and `reminder.cancel` use the new per-call native confirmation (default deny); other native Command tools stay denied.

One-shot local reminders require confirmation of the exact message, date/time and time zone. They persist across restarts, notify through the Windows tray while the app is running, and catch up at most 24 hours late on the next start; older reminders expire. The app does not schedule notifications while closed. Submitted, failed and unknown outcomes remain distinct, and unknown outcomes are not automatically retried. Deleting the source conversation removes its reminders; restoring a backup does not re-arm historical reminders.

For image reading, choose, paste or drop one local PNG/JPEG into the chat composer, then Send. Selection alone does not send it. Supported connections are the disclosed official DeepSeek `deepseek-flash` and OpenAI `gpt-4.1-mini` routes, plus the exact local Buddy subscription route (`custom-openai-compatible`, `http://127.0.0.1:8326/v1`, `buddy/deepseek-v4.1-flash`) forwarded to Tencent CodeBuddy CN. Other routes remain disabled. Buddy may save or re-encode attachments, retry requests or switch accounts; the app does not impose a shared upstream request cap. Stop/timeouts cannot recall images already sent. Within FGO Pet, selection expires and is cleared on cancellation or scope/model changes, and image bytes are not saved in history or checkpoints. Explicitly enabling Chrome browser access also permits on-demand webpage image reading; existing text-only grants require a one-time upgrade in Web access settings. After reading a page, the model can request one rendered element or viewport capture per run. This does not grant desktop capture or background file access, and low-detail images carry no OCR accuracy guarantee. Native paste and production UI-to-service image quality require separate acceptance from automated protocol and isolated WebView2 drop tests.

### Agent

A development preview of QQ private chat is available under Settings → Services → QQ, disabled by default. A locally paired account has its own conversation for the selected role and project; its first message creates the conversation, and `/新对话` starts another without switching the desktop chat. Single PNG/JPEG images with optional text are supported on image-capable model connections. Unsent desktop images stay private to their desktop send. Actions needing approval must be initiated and confirmed on the desktop. Existing desktop-linked pairings require choosing **Use current role and project** to enable the new mode. Real QQ account and native settings UI acceptance remain pending; see the [QQ module guide](plugins/FgoPet.Plugin.Qq/README.md).

Under **Settings → Capabilities → Agent Connection**, detect and approve a real source, select allowed projects, and explicitly confirm the permission scope. Unapproved sources or projects cannot receive tasks, and revocation takes effect immediately. A stop request is never presented as a confirmed stop, and an outcome-unknown dispatch is never retried automatically.

### Speech

Live2D characters support cursor attention, a gentle head hover reaction, chat Thinking,
short emotion motions, idle sleep with click-to-wake, and audio-driven lip sync.
Chat waiting uses an upward side glance; the text answer turns back toward you,
nods once and keeps a closed-mouth expression.
Completion or cancellation releases these offsets smoothly. Text alone does not drive lip sync.
Model and motion data are supplied separately in character packs; available reactions depend on the pack.

Under **Settings → Capabilities → Speech**, select and test a speech provider. Playback supports stop, retry, and long-text splitting, with temporary audio cleaned up by the playback lifecycle.

## Security and privacy boundaries

- API keys are stored in Windows Credential Manager.
- The experimental Expression inbox keeps explicit wording/rhythm feedback from original Mash user messages as local pending candidates, separate from Memory and Self. It never learns from Mash replies or activates candidates automatically; candidates participate in data export and deletion. Expression reply changes remain disabled by default.
- Relay and Adapter pairing credentials use protected local state and are excluded from user backups.
- The Agent protocol excludes full prompts, reasoning, tool arguments, terminal output, credentials, and unnecessary local paths.
- Todo dispatch, memory approval, project authorization, and irreversible data operations require explicit user actions.
- A safe sharing export is not a complete backup; private backups exclude credentials, role-package assets, and Agent pairing state.
- Private restore validates and stages a copy, then closes the app. Reopen it to restore before normal services start. A failed restore rolls back; an uncertain rollback stops startup and preserves recovery materials.
- FGO artwork, Atlas files, audio, and extracted assets are not stored in this repository.

## Developer entry points

Requirements: Windows, .NET SDK 8.0.x, and PowerShell 7.

Repository layout: `src/` contains the app bootstrap, kernel, desktop host, platform, and shared UI SDK; `plugins/` contains capability plugins and providers; `tests/` contains unit, integration, and architecture checks; `tools/` contains scripts, installers, integrations, probes, and auxiliary Python tools.

```powershell
dotnet build FgoPet.sln -c Release -warnaserror
dotnet test FgoPet.sln -c Release
pwsh -File tools/scripts/test-architecture.ps1
pwsh -File tools/scripts/test-phase4.ps1
```

Further documentation:

- [Developer guide](docs/guides/development.md) — complete build, test, repository, and ZIP candidate workflow;
- [Architecture policy](tests/architecture/README.md) — project ownership, dependency policy, and verification entry points;
- [Current project policy](tests/architecture/policy.json) and [shrinking-only dependency baseline](tests/architecture/baseline.json);
- [Agent integration guide](docs/guides/agent-integration.md);
- [Codex Adapter guide](docs/guides/codex-adapter.md);
- [Release candidate workflow](docs/release/README.md);
- [Documentation index](docs/README.md).

Release scripts create local candidates only. They do not grant authorization to push, tag, upload, or create a public Release.
