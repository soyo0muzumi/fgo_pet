# Relationship v2 desktop acceptance

Non-production, isolated acceptance runner. It opens the production SettingsWindow and both production page adapters over a newly created temporary SQLite database containing synthetic data. No model provider or automatic worker is created; no installed settings, credentials or user database are read.

Build with `dotnet build tools/spikes/relationship-v2-acceptance/RelationshipAcceptance.csproj -c Release -m:1`. Run the generated executable with an evidence directory as its first argument and an optional window title as its second. Closing the window exits the runner. Evidence stays in the supplied directory; no completion is reported externally.

Keyboard shortcuts are runner-only: F6 cycles native window widths (1000 / 720 / 721 / 390 / 320 DIP); F7 cycles WebView2 zoom (100% / 125% / 150%); F8 saves a window-WebView screenshot. These controls are not installed in production. Runtime metadata records only fixed stages, sizes and safe result codes.
