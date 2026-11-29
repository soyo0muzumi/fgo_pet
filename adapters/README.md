# Local Stage RPC adapters

Mash Stage runs the desktop, offline Focus and Todo, the relationship profile, and read-only journal and letter mirrors. Adapters connect a local harness to the Stage. The [wire schema](schemas/local-stage-rpc-v1.schema.json) describes protocol `1.0`.

| Tier | Stage interaction |
| --- | --- |
| L1 | Semantic performance, desktop pulses, proactive requests and acknowledgments. The letter stays read-only. |
| L2 | Adds live text, attachments and approval. Enable TTS only when a provider can deliver bounded PCM WAV. |
| L3 | Adds persona/profile sync, sealed letters, history search and branching, journal reconciliation and scheduled patrol. |

The current host negotiates L2 only when `streamingChat`, `attachments`, and `approvalBridge` are all declared. L3 additionally requires `tearCompaction`, history search and continuation, profile sync, memo correction and proactive scheduling. Always check the granted tier. Keep STT and realtime voice disabled unless there is an implementation and corresponding host support.

## Discovery and authentication

Read `$env:LOCALAPPDATA/FgoPet/runtime/stage-endpoint.json`, or `runtime/stage-endpoint.json` under the absolute `FGO_PET_STAGE_ROOT` override. Validate that the HTTP and WebSocket addresses use IPv4 loopback, the same port and the prescribed paths. Send `Authorization: Bearer <token>` on HTTP and the WebSocket upgrade, with no Origin header. Refuse redirects, keep the token out of URLs and logs, and cap JSON at 1 MiB. Re-read discovery after disconnection. The Stage rotates the port and token when it restarts.

1. POST `/v1/adapter/hello` with `supportedProtocolVersions: ["1.0"]`, the tier and capabilities.
2. Open the authenticated WebSocket at `/v1/events`. Use client WebSocket ping/pong for liveness. L1/L2 handshakes omit persona and profile.
3. Stage requests that expect a receipt, including letter history and memo write-back, retain the original `id` and `type`. Send an envelope with protocol version, timestamp, sequence and `payload: {ok, data, error}`.
4. Send `turn.*` through `/v1/commands/<type>`. Use `/v1/stage/perform` and `/v1/stage/propose-proactive` for semantic output. Keep raw tool logs out of projections and approvals fail-closed.
5. Persist L3 receipts before acknowledging mutations. Keep one active letter per role, carry the index revision, leave branch sources sealed and merge authoritative receipts. Apply user memo corrections above older recall in each turn.

## Example adapters and verification

- [Hermes L3](hermes-mash/README.md)
- [DeepSeek Harness L3](dsh-mash/README.md)
- [Python and TypeScript L1/L2](templates/README.md)

The templates use local echo text so development can begin without model credentials. The repository [conformance runner](../tests/FgoPet.StageRpc.Conformance/README.md) supplies a fresh Stage root and exercises authentication, the event stream and the selected tier. No Stage source changes are needed when adding an adapter.

## Build the Windows ZIPs

Run the packaging scripts from the source checkout with PowerShell 7.2+, the .NET 8 SDK and Windows tar. Use a complete Live2D runtime. The current application project graph also requires the existing WebSearch runtime during publish, so pass its path if it is outside the default artifact directory.

```powershell
$env:FGOPET_LIVE2D_RUNTIME = '<complete Live2D runtime>'
$env:FGOPET_WEB_SEARCH_RUNTIME = '<existing verified WebSearch runtime>'
pwsh -File tools/scripts/build-mash-stage-standalone.ps1
pwsh -File tools/scripts/build-mash-hermes-bundle.ps1 -StandaloneZip artifacts/releases/wp4/Mash-Stage-Standalone-win-x64.zip -HermesSource '<pinned Hermes Git checkout>' -PythonHome '<matching portable CPython x64>' -HermesSitePackages '<prepared Hermes Lib/site-packages>'
```

The scripts write to Git-ignored `artifacts/releases/wp4/` and generate `SHA256SUMS.txt`. The Bundle reuses the Standalone Stage payload. The Hermes inputs should be a version-matched runtime with the Gateway and MCP dependencies. Use a fresh program directory for upgrades. Profile data and the offline mirrors stay in the user state roots. Import the separately distributed role pack through Settings.
