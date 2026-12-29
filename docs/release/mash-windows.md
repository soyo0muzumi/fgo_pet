# Mash Desktop Windows packaging

Build a role-free Windows x64 distribution from the current source:

    pwsh -NoProfile -File tools/scripts/build-mash-windows.ps1 -Version 0.99.6 -OutputDirectory packages/local/Mash-Windows-0.99.6 -Live2DRuntime <prepared-runtime>

The two outputs are Mash-Setup.msi (native per-user Windows Installer package) and Mash-Portable-win-x64.zip. Use a fresh output directory. Increment the three-part MSI version for upgrades. The packages are self-contained .NET 8; WebView2 Evergreen Runtime is a prerequisite. The installer is unsigned until a separate signing/release decision. Open the MSI directly; if the default file association does not launch it, use Windows Installer's standard UI. No self-extracting bootstrapper or temporary MSI copy is needed.

Installed application files: %LOCALAPPDATA%\Programs\Mash Desktop. The MSI creates a Start menu and desktop shortcut. Its installed entry is Mash.exe. The installed state lives separately at %LOCALAPPDATA%\MashDesktop and is never harvested or uninstalled by the MSI. The portable ZIP contains MashDesktop/Mash-Portable.exe and starts with an empty Data directory; create a local shortcut outside the app directory after extraction if desired. Do not ship an absolute Windows shortcut in a portable ZIP.

Role packs, original voice banks and personal profile/configuration are separate local inputs, not part of the generic application installer. The user can import a role via Settings and provision authorized local voice recordings under the state root. A move from a portable profile to an installed profile is a separate, explicit migration. Hermes remains independent of the application install/uninstall.

Before promoting a candidate, inspect both shortcut targets in the MSI, verify the installer hash and extracted files against the publish manifest, launch the two hosts against isolated state, and verify install/upgrade/uninstall on a disposable Windows user or VM. Never use the user's current app or state for an uninstall/upgrade smoke test.