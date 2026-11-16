# speech

## Responsibilities

Own provider-neutral speech synthesis contracts, the OpenAI-compatible adapter, text filtering/splitting, playback lifecycle, cancellation, temporary audio cleanup, DND-gated auto-read, and speech connection settings.

## Non-responsibilities

Do not own conversation/session state, Todo or Focus state, Agent Relay/dispatch, credentials, or desktop-window lifecycle. The composition root wires speech into the existing DialogueWindow and PortraitWindow surfaces without creating another window or provider fallback path.

## Production projects

- `plugins/FgoPet.Plugin.Speech/Contracts/FgoPet.Speech.Core.csproj`
- `plugins/FgoPet.Plugin.Speech/Core/FgoPet.Plugin.Speech.Core.csproj` (capability registration)
- `plugins/FgoPet.Plugin.Speech/Infrastructure/FgoPet.Speech.Infrastructure.csproj`
- `plugins/FgoPet.Plugin.Speech/Desktop/FgoPet.Speech.Desktop.csproj`

The public namespaces remain `FgoPet.Core.Speech`, `FgoPet.Infrastructure.Speech`, and `FgoPet.App.Speech` / `FgoPet.App.Settings` so the first stable point does not require a consumer-wide rename.

## Public playback boundary

`Contracts/Contracts/IConfiguredSpeechPlayback.cs` exposes saved-configuration playback, stop, read-only state and state notifications. It does not expose raw synthesis, settings mutation, credentials, devices or disposal. Provider selection, text filtering, auto-read/DND rules, generation cancellation and audio cleanup stay in the existing `SpeechPlaybackCoordinator`.

`SpeechPlaybackResult` is compiled once by Speech.Core; its existing `FgoPet.App.Speech` namespace is retained for source compatibility. The namespace does not imply a reference to an application or Desktop assembly. Desktop Shell owns the playback consumer; rebuild and deploy the whole application when its referenced contracts change.

State notifications may be raised on a worker thread. Each desktop consumer must marshal updates to its own UI dispatcher and invalidate queued work when its request or lifetime changes. The port does not create a UI dispatcher or claim to be a thread-affine event source.

## Unit-test projects

- `tests/FgoPet.Speech.Core.Tests/FgoPet.Speech.Core.Tests.csproj`
- `tests/FgoPet.Speech.Infrastructure.Tests/FgoPet.Speech.Infrastructure.Tests.csproj`
- `tests/FgoPet.Speech.Desktop.Tests/FgoPet.Speech.Desktop.Tests.csproj`

## Dependencies and security

The module owns `SpeechSettings` and `ISpeechSettingsStore`, and consumes the protected credential contract and implementation. It must not depend on Dialogue, Todo, Focus, Agent transport, or desktop-shell implementation. OpenAI-compatible keys remain in Windows Credential Manager; local services (IndexTTS) connect only to a service the user already started. Speech text, credentials, raw audio, reference-audio paths, and local paths are not sent through Agent or written to diagnostics.

## Composition

`FgoPet.App` references `FgoPet.Speech.Desktop` and remains the composition root. `src/FgoPet.Desktop/Settings` implements the speech-owned settings port as one section of the schema-v2 document; no second settings or dialogue shell is introduced.

The host's existing explicit factory passes the same `SpeechPlaybackCoordinator` singleton to Desktop Shell's `DialogueWindowViewModel` through `IConfiguredSpeechPlayback`. Settings preview retains its existing implementation-level use within the Speech surface. No second playback instance or alias with a separate lifetime is created. The host owns disposal of synthesis, playback and the audio player; disposing the window consumer only stops its current playback and detaches its own subscriptions.

`WpfSpeechAudioPlayer` optionally obtains one presentation observer per playback.
`WavSpeechEnvelope` derives bounded 20 ms RMS frames from PCM 8/16/24/32-bit or float
32/64-bit WAV data in memory. It rejects truncated, unsupported, oversized or overly
long data for animation while retaining normal playback. No audio or text goes to
the observer: only normalized energy (including playback volume) or null on stop.
The player samples against `MediaPlayer.Position` after `MediaOpened`, so opening
latency and playback rate do not advance the mouth prematurely. Cancellation,
completion and failure stop the timer and release presentation; superseded sessions
cannot release the new session's presentation. The configured playback port is unchanged.

The host's `Live2DSpeechBinding` owns role identity and dispatcher delivery. Speech
does not reference Live2D or the Desktop shell. Both local IndexTTS and external
OpenAI-compatible services share the same WAV playback path.

## Validation

Run all three speech test projects plus the affected solution tests and Release build. Project/reference changes also require Phase 4; the workflow includes speech source and Dialogue project-file paths without changing its three-round or failure criteria.

Core-only tests protect contract availability and the absence of raw-synthesis/disposal methods. Desktop tests call the real coordinator through the port and retain auto-read/DND, manual playback and late-audio cancellation coverage. Dialogue tests exercise dispatcher delivery, stale notifications/results, context changes, disposal and continued text chat. The architecture gate checks both evaluated project references and the actual Dialogue AssemblyRef table.

Real provider playback, sound quality/latency, DPI, IME, multi-monitor, Narrator, and high-contrast checks remain manual acceptance boundaries. Contract doubles are not device or provider acceptance.

Settings presentation uses `SpeechWebPage` over the existing connection view model and native voice-file picker. The former SpeechConnectionPage XAML is removed; synthesis, credentials and playback ownership remain unchanged.

Settings presentation uses localized Chinese FGO Pet web controls in `speech.js` (`SpeechWebPage`) over `SpeechConnectionViewModel` and the native voice-file picker, with playback and auto-read options under a presentation-only disclosure. Provider-specific connection and reference-voice controls, presets, preview, immediate key/voice operations, and two-step voice-deletion confirmation retain their existing owner commands and safety boundaries. Unrecognized service content and voice names remain literal text (never interpreted as HTML), and credentials stay write-only and never enter navigation state. `MarginServiceSettingsWebTests` and `SpeechSettingsFlowWebTests` check the production page with synthetic data, narrow-window layout, retry, and command dispatch without contacting real providers or playing audio.
