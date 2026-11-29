# Web Search Plugin

`CaptureAuthorization(scope)` returns a host-only revocation callback for the opt-in Dialogue sticker collector's DuckDuckGo grant. It becomes false on settings changes, scope loss, unavailable runtime or plugin stop. The background material researcher uses `ForRecipient` to bind each query to its separately authorized search provider. The tool checks the active Web Search grant at dispatch and skips cross-provider fallback.

`WebSearchPlugin` contributes the read-only `web.search` tool to the Native runtime. It uses the bundled DDGS DuckDuckGo helper first. If DuckDuckGo reports a rate limit or block, the host may send the same query once to Exa through the installed Agent Reach 1.6.1 adapter. Full-page reading remains the separately authorized Browser capability.

General research does not require a browser connection. The tool description guides focused follow-up searches for missing facts, candidate names and relevant source domains, then comparison of supported findings. A returned link or snippet does not attest that the destination page was read or that current availability was verified.

## Host and configuration

The optional [CodeBuddy connector](../../tools/integrations/codebuddy-search/README.md) runs independently and is distributed separately for local use. Its launcher starts the authenticated loopback search bridge and desktop with one temporary process credential. Account tokens are held in Windows Credential Manager and refreshed by the connector. A desktop process started with that credential offers CodeBuddy when enabling search. Existing grants retain their stored provider. CodeBuddy grants authorize foreground public searches through Tencent. The legacy `dsh-codebuddy` identifier and launch environment variable remain compatible with existing local integrations.

The host supplies the current grant, current role/conversation/project scope, the existing `IBoundedProcessRunner`, and the absolute path `WebSearch/FgoPet.WebSearch.exe` beneath the application directory. The public constructor is:

```csharp
WebSearchPlugin(
    Func<WebSearchSettings?> settings,
    Func<ToolScope, bool> scopeCurrent,
    IBoundedProcessRunner runner,
    string workerPath,
    Action<WebSearchDiagnostic>? diagnostics = null,
    Func<string?>? configurationError = null)
```

`WebSearchSettingsStore` owns the local `web-search.json` grant. Enabling search in Web access authorizes DuckDuckGo and the Exa fallback together. Existing single-provider grants retain their original recipient until search is turned off and enabled again. Toggles rotate the authorization identifier and revision. Opening settings is read-only. Malformed JSON can be repaired by an explicit settings action; an unreadable file is not overwritten.

The old three-field Tavily grant returns `WEB_SEARCH_PROVIDER_CHANGED` until the user explicitly enables the new provider. Existing credentials are not read, modified, or deleted. Provider changes cannot silently reuse consent for another external service.

`GetSnapshot()` exposes `Provider`, `Configured`, `Enabled`, `Available`, and `ErrorCode`. Missing, disabled, invalid, unreadable, provider-changed, and missing-runtime states are distinct. The tool implements `IToolAvailabilityProvider` for the current model catalog, while execution always revalidates the grant and scope. Availability checks the presence of the local executable; the connection test checks runtime compatibility and the network.

`CheckConnectionAsync` is an explicit settings-page operation. It requires an enabled grant and uses a fixed public query with one result. It returns a safe availability/error result, never source text or conversation data.

## Execution and results

Model arguments remain `query` (1–400 Unicode scalars, nonblank, no control characters) and optional `maxResults` (1–5, default 5). Extra or duplicate arguments are rejected before process creation. Model arguments cannot choose a provider, executable, script, endpoint, environment, or working directory.

The Windows bounded process runner allows one process for the bundle and two for the Windows uv Python launcher and interpreter. Both share the same memory/output limits and 45-second total deadline. The query is sent through stdin. Cancellation and plugin shutdown cancel the process. The grant and scope are checked before queueing, before each launch, at the runner's start boundary, and before returning results. Revocation discards in-flight results. If Agent Reach is absent, the original DuckDuckGo error is returned. An empty search, timeout, network error, or permission denial does not trigger fallback.

The DuckDuckGo helper accepts protocol version 1. It uses `ddgs==9.16.1` and only the DuckDuckGo HTML engine, with TLS verification enabled and redirects disabled. See [the integration](../../tools/integrations/web-search/README.md) for bundle details.

The Agent Reach adapter locates `agent-reach/Scripts/python.exe` in the absolute `UV_TOOL_DIR` or the default Windows per-user uv tools directory. It verifies package version 1.6.1 before calling the library's Exa search routine, blocks redirects, and normalizes the response to the same protocol. Only the query goes to Exa. No Agent Reach setup, account, browser session, webpage reader, or other channel is used. The pinned library may repeat an incomplete transport read once within its original deadline and does not retry rate limits. Neither provider visits returned links.

Results retain URL, title, snippet, capture time, and SHA-256 response snapshot hash. `coverage=search_snippets`, `exhaustive=false`, `sourceVersionKind=search_snapshot_sha256`, `returnedResults`, and clipping flags retain their meanings. Titles and snippets are capped at 256 and 2,000 Unicode scalars. Unsafe URLs are omitted. Helper output is capped at 128 KiB and the model payload at 48 KiB; omitted or clipped sources are disclosed. Search data cannot grant permissions or turn itself into confirmed memory.

Failures return allowlisted error codes, never stderr or exception text. Diagnostics contain only timestamp, hashed correlation, stage, and safe error code; they do not contain queries, URLs, source bodies, or local paths.

## Build and verification

The test package must include the complete helper directory, including its Python runtime, native dependencies, licenses, and `runtime-manifest.json`. `FgoPetWebSearchRuntime` points MSBuild at the built directory. A local `artifacts/web-search/runtime` is detected for development; otherwise the UI reports `WEB_SEARCH_RUNTIME_MISSING`. Publishing requires a prepared bundle. Testers do not install Python or pip.

```powershell
pwsh -File tools/integrations/web-search/build.ps1

dotnet build plugins/FgoPet.Plugin.WebSearch/FgoPet.Plugin.WebSearch.csproj -c Release -warnaserror
dotnet test tests/FgoPet.Capability.Tests/FgoPet.Capability.Tests.csproj -c Release --filter FullyQualifiedName~WebSearch
python -m pytest tests/web_search
```

Unit tests use synthetic bounded process results and temporary settings. Windows boundary tests pass both search entry points through the real bounded process runner with an invalid executable fixture, verifying request validation and safe launch-failure handling without network access. The bundled executable's `--self-test` checks its protocol, pinned dependency, and engine imports without network access. Network reachability and successful helper startup are separate checks and must not be inferred from these tests.
