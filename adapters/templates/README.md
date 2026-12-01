# Runnable Stage RPC templates

Start Mash Stage, or use the repository conformance runner as shown below. The templates reconnect when discovery becomes available. Use L1 for a focus-completion nod and L2 for a streamed local echo. In L2 the example acknowledges staged attachment titles and consumes window text excerpts. The sample never initiates a privileged action, so it requires no approval request. When adding privileged work, send `turn.approval` and require a matching, unexpired explicit grant.

From the repository root on Windows:

```powershell
python -m pip install -r adapters/templates/python/requirements.txt
npm --prefix adapters/templates/typescript ci
python adapters/templates/python/adapter.py L1
node --experimental-strip-types adapters/templates/typescript/adapter.ts L2
```

Python 3.12+ and Node 22.19+ are required. To test both tiers with each real template, run each line below with `L1` in both places and repeat with `L2`.

```powershell
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L1 -- python adapters/templates/python/adapter.py L1
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L1 -- node adapters/templates/typescript/adapter.ts L1
```

Use an isolated writable `TEMP` and `TMP` if the system temporary directory is unavailable. See the [adapter guide](../README.md) for negotiation and transport.
