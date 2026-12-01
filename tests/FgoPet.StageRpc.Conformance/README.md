# Stage adapter conformance

Run the mock against an isolated, absolute sandbox directory.

```powershell
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- serve --stage-root <sandbox>
```

Run the conformance checks against an offline adapter fixture.

```powershell
dotnet run --project tests/FgoPet.StageRpc.Conformance -c Release -- check --tier L3 -- <python-executable> tests/FgoPet.StageRpc.Conformance/fixture_adapter.py L3
```

The Python fixture uses `websockets` 15. Choose the same tier for both arguments to exercise L1, L2, or L3. The runner gives the child process a private discovery directory through `FGO_PET_STAGE_ROOT` and writes pass or fail receipts to stdout. It validates transport authentication, L1 pulse and performance, L2 streamed text, and L3 tear, branch continuation, and memo acknowledgement. The fixture uses synthetic data and makes no model or web request outside the local mock.
