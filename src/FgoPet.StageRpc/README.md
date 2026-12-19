# Local Stage RPC

This module provides the .NET 8 loopback transport for Stage RPC 1.0. It uses Kestrel with one explicit IPv4 listener, a dynamically assigned port, and no console logging provider. The discovery file is written atomically with a Windows ACL for the current user.

All routes require Bearer authentication. Requests with an Origin header are rejected before authentication. HTTP bodies and WebSocket messages are limited to 1 MiB. Each connection accepts one adapter at a time and negotiates its effective L1, L2, or L3 tier. The Stage host can send requests over the event connection and match replies by both the original id and type. An acknowledged reply uses `{ok,data,error}` as its payload.

`CompanionStageBridge` exposes the presentation port for the active letter, routes history requests to the connected adapter, and reads local mirrors when reads are unavailable from the adapter. The profile store owns pending memo corrections. The bridge publishes them in order and marks a correction synchronized after the adapter acknowledges it.

Hermes L3 connections may opt in to `orderedAttachments`. The additional `managedAttachments` capability enables the host-only `letter.attachment.resolve` request for a role, letter, turn and attachment. It cannot be resolved through an offline mirror or a public HTTP route. The desktop validates the returned scope and content digest before local access.

The application supplies the role identity and local capability owners. The project does not configure a model, capture microphone input, or launch an adapter. The synthetic transport and conformance runner live under `tests/FgoPet.StageRpc.Conformance`.

Run the transport and mirror tests with `dotnet test tests/FgoPet.StageRpc.Tests/FgoPet.StageRpc.Tests.csproj -c Release`.
