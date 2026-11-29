# host

## Responsibilities

- `src/FgoPet.App/Composition` is the application composition root. It registers the shell and the capability-owned registration components.
- `FgoPet.DesktopShell` provides generic Windows startup/lifetime, windows, navigation, and presentation composition. It does not own feature business state. `AttachedPanelStateMachine` belongs to Platform.Contracts; Focus owns its compact-view content. The window owns DialogueWindowViewModel, including navigation, focus/read receipts and playback presentation; dialogue messages and editing remain in the shared ConversationViewModel.
- The shell places and closes a separate transient window for capability-owned content such as Todo Peek. Settings navigation consumes owner-supplied metadata. Settings pages share one Web root, retained while the window is hidden.
- Chat and Settings can also provide composition surfaces inside a transparent prop. The journal surface registers only ConversationMemory and Understanding. Each Settings or Journal surface owns its own route and page sessions.
- `FgoPet.DataManagement` owns named backup, restore, export, and cleanup workflows. `FgoPet.SettingsHost` owns settings document coordination and schema encoding.
- Memory context setup belongs to the Memory plugin's `MemoryRegistration`, invoked from App composition; the former host-side connector path is gone.

## Contract locations

The shell owns the approved Mash v2 application artwork in `Shell/Assets/AppIcon.svg`
and its multi-resolution Windows `AppIcon.ico`. DesktopShell embeds the ICO for
portrait, Chat, Settings and tray use; the App project uses the same file for its
native executable icon. Asset provenance and regeneration are documented beside
the source. No character-pack artwork or runtime files are needed to load this icon.

`SettingsSection` is in `FgoPet.Platform.Contracts/Settings`. `ISettingsNavigator` and `PackageDetailRoute` are in `FgoPet.UiSdk/Settings`. The shell consumes these contracts when composing capability pages and routes. UiSdk also publishes the existing privacy UI request ports; DataManagement supplies their singleton implementations and retains export/deletion policy and confirmation workflows.

`SettingsWebRootFactory` composes a single Web surface from catalog metadata and owner-supplied `ISettingsWebPage` modules. It restricts commands to the active page, isolates mutable handlers per host, and cancels outstanding page work on navigation or closure. It is the only SettingsWindow entry.

Settings uses capability-owned page modules with shared `margin.css` and `settings-components.css`. The shell owns direct grouped navigation, one heading, responsive top navigation below 580 CSS pixels, and per-page recoverable state; page owners retain their commands, permission checks and persistence. Effective host theme tokens recolor the root and its pages. The initial native window fits up to 1000 × 780 DIP within the work area. The catalog includes Web access under Services, composed from the App-owned adapter and the search/browser owners. It uses the shared settings controls and theme; opening it does not grant access or test a connection.

The Relationship & growth shell supplies one heading and the “她记得的 / 她的想法” tabs. Tabs navigate to the existing `ConversationMemory` and `Understanding` routes; they never forward commands under another owner's page ID. Native deep links, route cancellation and opaque per-owner page state remain intact. Both routes share one sidebar entry and the existing scroll region; no prototype window or extra sidebar is embedded. The page grid uses `minmax(0,1fr)` and the Understanding drawer cannot exceed its host width. Windows `RelationshipV2WebTests` covers both real owners with synthetic data, tab navigation, mutation isolation and viewport widths around 720px.

## Boundaries and remaining dependencies

The host composes modules and owns cross-cutting data-management workflows, not duplicate module state or feature rules. DesktopShell still has direct project references to Character and Dialogue; those implementation references remain to be consolidated, so the full module boundary migration is not complete. DataManagement still references the Dialogue and Memory implementations for its existing privacy services and page; Memory no longer references a host assembly.

## Safety

Backup, restore, export, and cleanup must preserve maintenance/quiescence gates and safe rollback behavior. Persist only sanitized diagnostics and exceptions.

## Validation

Use `tests/FgoPet.Windows.Tests` for shell and lifecycle integration, `tests/FgoPet.SettingsHost.Tests` for settings coordination, and `tests/FgoPet.EndToEnd.Tests` for backup/restore and other full application flows.

## Chat window

The React Chat surface requests composer, conversation and wide presentation through a closed host action. The native owner retains the same WebView, draft and window state while hiding/reopening, anchors size changes to the lower-right bounds and clamps them to the monitor work area. Chat does not inherit the portrait's topmost setting. Its minimum width is 328 DIP; conversation and composer minimum heights are 388 and 182 DIP, constrained by the available work area. The selected-window reader remains a backend capability; Chat exposes no window-text picker, preview or trigger.

The character click, contextual Chat action, tray Chat action and Ctrl+Alt+Space route to the same window. Closing hides it; reopening restores a minimized window and keeps its Web surface, draft and existing pending state. Character visibility is independent of Chat. The shell uses monitor work areas, a 16 DIP gap and margins, side flipping and physical HWND placement; management surfaces take input priority over an overlapping character.

`DialogueWindow` hosts one Dialogue-owned Chat Web surface, consumes its published session factory, and retains the original shared conversation/window view models. `ChatWebSurfaceFactory` owns the isolated WebView profile, trusted origin, finite command policy and theme subscription. `ChatWebHostActions` maps permitted metadata and actions to existing native owners; workspace navigation opens a separate catalog-owned window and carries the actual workspace/item identity.

The React Margin Chat surface uses a paper sheet, compact composer and serif companion thread. Composer, conversation and wide views retain the same Web surface in a borderless native window with a separate drag strip. History and model choices open in panels; the context panel exposes image and workspace actions using host availability. Image transmission details remain available in a collapsed disclosure. Native typography overrides the browser preview's compact mobile sizes. The shell context menu consumes the shared Margin native templates. Production Margin entry wiring suppresses the legacy attached button rail, including transitions from Focus back to Compact. Presentation consumes real snapshots and named bridge commands; it does not reproduce prototype Todo or pending simulations.

The portrait contextual actions route Today to `todo.peek` and Focus to the existing plugin-owned compact content. Focus setup has no entry toolbar. During a running session, the shell reserves transparent room above a ribbon near the portrait's feet for the plugin's hover controls, clamps that room to the work area and hit-tests only visible content. Reopening these entries does not restart the Focus owner or create a second cadence. Setup content receives the container height limit so its own scroll viewer can expose every field in a small work area. Stopping or completing Focus collapses the attached container instead of leaving the legacy entry rail visible.

CardDeck uses the same 1.47:1 closed footprint for every card. The stack handles ordering, shuffling and layout. Prop cards own their open and close animations and report their settled bounds through the shared expansion interface. The native window reserves expansion room at its anchor, and Escape asks the active prop to close before returning to the stack.

Todo leaves turn around the top binding. The completed pocket reads today's records from the Todo owner. The Chat envelope folds at the flap and paper hinge. Its drawer indexes the current letter's recent turns, while the full Chat window owns complete history. Tearing off the letter starts a new conversation through the shared owner. Removing a window feed only dismisses its temporary card. Journal chapters turn around the spine and open their corresponding Settings pages for reading and review.

Focus-V projects the Focus owner snapshot on four cylindrical counter drums and expands to 288 CSS pixels when there is room. The dial clips rotating glyphs to the fixed windows and staggers the drums during a borrow. The 10, 25 and 50 minute detents are available on the expanded card. The minute wheels retain 10-minute and 1-minute adjustments via drag, scroll and arrow keys. A drag previews the dial and submits the preset when released. Scroll input updates the display immediately and sends the accumulated setting after 150 ms of inactivity. The same Focus owner keeps counting across a fold or card change. Legacy remaining times above `99:59` show an overflow indicator, with the exact time available in the timer’s accessible label and tooltip.

The local transparent layers are generated from the approved Mash’s Desk Kit Focus-V artwork with the larger dial apertures. The exterior surfaces cover the internal actuator linkage. The reset animation starts when the Focus owner confirms the return to the selected preset. The CardDeck frontend build syncs the layers and runtime bundle into the desktop WebView2 resource directory.

Closing normally hides. Focus loss does not hide, hiding stops speech but does not stop generation, and real disposal detaches presentation subscriptions without disposing the shared conversation. Chat is placed near the portrait on first open. Its native compact drag strip is separate from the Web content; subsequent reopening and portrait movement retain the current position, constraining bounds to the window's monitor work area when needed. Minimized windows restore normal bounds before placement. Display, work-area and DPI changes recover off-screen bounds without re-anchoring to the portrait; expansion uses the same constraint. Invoking an already-visible window only activates it. Position and size stay in the current process and are not persisted. Settings keeps its existing portrait-relative placement.

## Settings Web presentation

The shared heading owns Back placement. Page cleanup objects may implement `goBack()` to handle nested navigation and return `true`; otherwise the shell returns to the section overview. Native Chat local workspace selection uses the folder picker and the Dialogue-owned `IChatWorkspaceSelection`; the shell neither accepts paths from Web payloads nor owns authorization state.

Local data and backup presentation (`Privacy`, localized as `本地数据与备份`) uses Chinese localization keys and Kawaii Minimal paper cards for export, private backup/restore and deletion. Restore and delete-all retain explicit inline confirmations; paths remain exclusively owned by the native picker. `MarginMemoryDataWebTests` and `PrivacyFlowWebTests` use synthetic bridge data or stub pickers/delegates to check confirmation/cancel dispatch, capability gating, error redaction and narrow-window actions. They perform no actual archive restoration; owner and backup round-trip tests remain separate safety evidence.

The production SettingsWindow contains one SettingsWebRootFactory surface. Page modules route through their registered ISettingsWebPage owners; the original SettingsViewModel and Web navigation stay synchronized. Native open requests select the requested page even when the window is already visible. Normal close hides and retains the root and its drafts; real disposal detaches navigation/theme subscriptions and closes the surface. The old WPF settings shell, page XAML and legacy constructors have been removed. Agent settings stay unavailable while that feature is not exposed.

The React and Astryx navigation groups settings under Companion, Conversation, Connections, Relationship & Growth, and App & Data. Search opens the owning page and can target the daily-name field or the Topic & Materials tab. Registered extension pages are listed under App & Data. Page modules continue to own their forms and draft lifetimes. Narrow windows wrap navigation and scroll the content independently. Build the native assets with `npm run build:native` in `Frontend/Settings` using the installed dependencies.

The maintained Chat React/TypeScript source is in `Frontend/Chat` (see its README for build and browser checks). Compact replies measure natural content height and report bounded 160–360 DIP changes, with the native drag strip outside that range. Explicit expansion supersedes queued content-height receipts.
