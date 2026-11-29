# Web search diagnostics (non-production)

Runs the shipped search plugin and actual Windows bounded process runner with a public synthetic query. It does not load or change app settings, user history, grants or credentials. Invoke only as an explicitly authorized connectivity diagnostic; the standalone fixture host does not establish production consent. Output is restricted to safe stages, errors, elapsed time and result counts.

Build with `dotnet build -c Release --artifacts-path <ignored-output> -p:RuntimeBin=<verified-candidate>`. Run with the absolute shipped helper path. This verifies the helper boundary, not a model answer or the running desktop's acceptance.
