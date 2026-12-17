# Mash for DeepSeek Harness

`dsh-mash` is a TypeScript/Cordis Local Stage RPC L3 adapter targeting DeepSeek Harness `0.2.0-rc.2`. Build it with Node 22.19+.

```powershell
npm --prefix adapters/dsh-mash ci
npm --prefix adapters/dsh-mash run build
```

Load it through a Cordis Web profile overlay. Replace the path with the absolute path to the generated module.

```yaml
- insert:
    - id: dsh-mash
      name: 'C:/path/to/adapters/dsh-mash/dist/index.js'
      config:
        patrol:
          topics: []
```

```powershell
dsh web --patch C:/path/to/mash.cordis.yml --no-open
```

Open the Web profile on its normal loopback port 3080. The plugin exports a Schemastery form. A volatile field update updates the existing config reference and reschedules jobs, refreshes proactive controls or reconnects Stage when the endpoint or voice capability changes. The storage directory requires a plugin reload.

## Behavior

- A role owns one Main Channel and an authoritative archive in `DSH_HOME/mash-data/<roleId>`. Live Harness sessions follow the active letter. Tear requests native idle compaction when composed. A new session carries bounded source continuity in its dynamic system prompt. Branching keeps the source sealed and readable. Native Harness activity retains its own configured retention.
- Desk tools can read legacy memos. They can only write or remove diary entries and topic clippings. The journal owner atomically persists user memo corrections and deletion markers before acknowledging. Every model request gets the current Stage profile and the correction overlay. DSH has no universal exact update/delete capability across optional memory MCP servers. The adapter does not guess provider-specific fact IDs.
- The adapter uses DSH's native cron parsing and recurrence, plus a local-date admission record for startup catch-up. Profile-local time defaults to Windows local time. The configured DSH search provider is called only for non-empty patrol topics.
- Desk tools are scoped to the companion session. Todo writes use optimistic ETags. Completion with open steps needs a matching one-shot Stage approval.
- TTS is off by default. To enable it, set `voice.preferPluginService` to a Cordis service implementing `synthesizeWav(text, signal)` returning bounded PCM WAV. The standard profile has no compatible service mounted. STT and realtime duplex remain disabled.

## Verification

```powershell
npm --prefix adapters/dsh-mash run typecheck
npm --prefix adapters/dsh-mash test
npm --prefix adapters/dsh-mash run build
$env:MASH_DSH_CLI = Join-Path $env:APPDATA 'npm/node_modules/@deepseek-ai/dsh/lib/bin.js'
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L3 -- node adapters/dsh-mash/tests/conformance.mjs
```

The conformance launcher starts the installed DSH CLI in a private Web profile with an in-process synthetic LLM route. It exercises the shipping adapter module without external model traffic or the regular profile.
