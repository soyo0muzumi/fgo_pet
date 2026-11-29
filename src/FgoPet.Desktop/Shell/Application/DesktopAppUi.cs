using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FgoPet.App.CardDeck;
using FgoPet.App.Dialogue;
using FgoPet.App.Lifetime;
using FgoPet.App.Main;
using FgoPet.App.Panels;
using FgoPet.UiSdk;
using FgoPet.App.Servants;
using FgoPet.App.Settings;
using FgoPet.App.Tray;
using FgoPet.App.Windowing;
using FgoPet.Character.Settings;
using FgoPet.Core.Portraits;

namespace FgoPet.App.Bootstrap;

public delegate Task PortraitActivation(PortraitSelection selection, CancellationToken cancellationToken);

/// <summary>Owns the production WPF windows, tray callbacks, and portrait context menu.</summary>
public sealed class DesktopAppUi : IDesktopAppUi, IDisposable
{
    private readonly TrayService _tray;
    private readonly ServantLibraryViewModel _libraryViewModel;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly SettingsWindow? _settingsWindow;
    private readonly PortraitWindow _portrait;
    private readonly PortraitWindowCoordinator _coordinator;
    private readonly IAppLifetime _lifetime;
    private readonly AppPaths _paths;
    private readonly IPortraitSurface _controller;
    private readonly ConversationViewModel? _conversation;
    private readonly DialogueWindow? _dialogueWindow;
    private readonly DialogueWindowViewModel? _dialogue;
    private readonly AttachedPanelViewModel? _attachedPanel;
    private readonly DialogueWindowPlacementCoordinator? _dialoguePlacement;
    private readonly PortraitActivation _activatePortrait;
    private readonly ICharacterSettingsStore? _characterSettings;
    private readonly CardDeckCoordinator? _cardDeck;
    private readonly Action? _openTodoWorkspace;
    private readonly ContextMenu _portraitMenu;
    private bool _initialized;
    private Task? _portraitRecovery;
    private bool _portraitHiddenByUser;

    /// <summary>Compatibility overload for legacy tests; production composition uses the shared DialogueWindow.</summary>
    public DesktopAppUi(
        TrayService tray,
        ServantLibraryViewModel libraryViewModel,
        SettingsWindow settingsWindow,
        SettingsViewModel settingsViewModel,
        PortraitWindow portrait,
        PortraitWindowCoordinator coordinator,
        IAppLifetime lifetime,
        AppPaths paths,
        IPortraitSurface controller,
        ConversationViewModel? conversation = null,
        PortraitActivation? portraitActivation = null,
        ICharacterSettingsStore? characterSettings = null,
        DialogueWindow? dialogueWindow = null,
        DialogueWindowViewModel? dialogue = null,
        AttachedPanelViewModel? attachedPanel = null,
        DialogueWindowPlacementCoordinator? dialoguePlacement = null,
        CardDeckCoordinator? cardDeck = null,
        Action? openTodoWorkspace = null)
        : this(
            tray,
            libraryViewModel,
            settingsViewModel,
            portrait,
            coordinator,
            lifetime,
            paths,
            controller,
            conversation,
            portraitActivation,
            characterSettings,
            dialogueWindow,
            dialogue,
            attachedPanel,
            dialoguePlacement,
            cardDeck,
            openTodoWorkspace)
    {
        _settingsWindow = settingsWindow;
    }
    public DesktopAppUi(
        TrayService tray,
        ServantLibraryViewModel libraryViewModel,
        SettingsViewModel settingsViewModel,
        PortraitWindow portrait,
        PortraitWindowCoordinator coordinator,
        IAppLifetime lifetime,
        AppPaths paths,
        IPortraitSurface controller,
        ConversationViewModel? conversation = null,
        PortraitActivation? portraitActivation = null,
        ICharacterSettingsStore? characterSettings = null,
        DialogueWindow? dialogueWindow = null,
        DialogueWindowViewModel? dialogue = null,
        AttachedPanelViewModel? attachedPanel = null,
        DialogueWindowPlacementCoordinator? dialoguePlacement = null,
        CardDeckCoordinator? cardDeck = null,
        Action? openTodoWorkspace = null)
    {
        _tray = tray;
        _libraryViewModel = libraryViewModel;
        _settingsViewModel = settingsViewModel;
        _portrait = portrait;
        portrait?.UseMarginEntries();
        _coordinator = coordinator;
        _lifetime = lifetime;
        _paths = paths;
        _controller = controller;
        _conversation = conversation;
        _dialogueWindow = dialogueWindow;
        _dialogue = dialogue;
        _attachedPanel = attachedPanel;
        _dialoguePlacement = dialoguePlacement;
        _cardDeck = cardDeck;
        _openTodoWorkspace = openTodoWorkspace;
        if (_cardDeck is not null)
        {
            portrait?.SuppressAttachedPanel();
            if (coordinator is not null) coordinator.UsePurePortraitTap = true;
            _cardDeck.HostNavigationRequested += OnCardDeckNavigationRequested;
            if (portrait is not null) portrait.ContextMenuOpening += OnPortraitContextMenuOpening;
        }
        if (_attachedPanel is not null)
        {
            _attachedPanel.SettingsRequested += OnAttachedPanelSettingsRequested;
            _attachedPanel.ExitRequested += OnAttachedPanelExitRequested;
        }
        _activatePortrait = portraitActivation
            ?? (controller is null ? ((_, _) => Task.CompletedTask) : controller.ActivateAsync);
        _characterSettings = characterSettings;
        _portraitMenu = CreatePortraitMenu();
        if (portrait is not null) portrait.ChatRequested += ShowDialogueWindow;
        _tray.ChatRequested += OnTrayChatRequested;
        _tray.ShowHideRequested += OnTrayShowHideRequested;
        _tray.RestoreRequested += OnTrayRestoreRequested;
        _tray.SettingsRequested += (_, _) => ShowSettings();
        _tray.OpenPackFolderRequested += (_, _) => OpenPackagesRoot();
        _tray.ExitRequested += (_, _) => Exit();
        if (_conversation is not null)
        {
            _conversation.SettingsRequested += section => ShowSettings(section);
        }
        if (_dialogueWindow is not null && _dialogue is not null)
        {
            _dialogueWindow.PresentationRequestedHandler = ShowDialogueWindow;
            if (dialoguePlacement is not null && coordinator is not null)
                _dialogueWindow.LayoutRequestedHandler = OnDialogueLayoutRequested;
            _dialogue.SettingsRequested += OnDialogueSettingsRequested;
        }
    }

    public void InitializeTray()
    {
        if (_initialized) return;
        _initialized = true;
        _lifetime.AttachPetWindow(_portrait);
        _coordinator.InitializeChatShortcut();
        _portrait.ContextMenu = _portraitMenu;
        _controller.StateChanged += OnPortraitStateChanged;
        _portrait.ManagementHitTest = IsManagementHit;
        _coordinator.GeometryChanged += OnGeometryChanged;
        if (_dialogueWindow is not null)
        {
            _dialogueWindow.IsVisibleChanged += OnManagementVisibilityChanged;
            _dialogueWindow.StateChanged += OnManagementStateChanged;
        }
        if (_settingsWindow is not null)
        {
            _settingsWindow.IsVisibleChanged += OnManagementVisibilityChanged;
            _settingsWindow.StateChanged += OnManagementStateChanged;
        }
    }

    public void ShowLibrary(string? offeredPackPath = null)
    {
        // Packless startup is a first-run flow in the existing DialogueWindow.
        // Keeping this route on the ordinary window guarantees a taskbar entry and
        // shares the same navigation/context contract as normal conversation.
        if (!string.IsNullOrWhiteSpace(offeredPackPath))
        {
            _libraryViewModel.PackFilePath = offeredPackPath;
        }
        ShowSettings(SettingsSection.RolePackages);
    }

    public void ShowDialogueWindow()
    {
        if (_dialogueWindow is null)
        {
            return;
        }

        if (_conversation is not null
            && _attachedPanel is not null
            && !string.IsNullOrWhiteSpace(_attachedPanel.ActiveServantId)
            && !string.Equals(_conversation.ActiveServantId, _attachedPanel.ActiveServantId, StringComparison.Ordinal))
        {
            _conversation.SetActiveServant(_attachedPanel.ActiveServantId);
        }

        if (_dialogueWindow.IsVisible && _dialogueWindow.WindowState != WindowState.Minimized)
        {
            _dialogueWindow.Activate();
            return;
        }

        // Restore the normal HWND bounds before measuring/clamping; minimized dimensions are not chat size.
        if (_dialogueWindow.WindowState == WindowState.Minimized) _dialogueWindow.WindowState = WindowState.Normal;
        // Independent native windows keep Chat restorable when the character is hidden.
        if (_coordinator is not null) _dialoguePlacement?.ApplyChatOnOpen(_dialogueWindow, _coordinator.PortraitDeviceBounds);
        _dialogueWindow.RestorePresentation();
        UpdateManagementPriority();
    }

    public void ShowSettings(SettingsSection? section = null)
    {
        _settingsViewModel.Select(section ?? SettingsSection.Personalization);
        ShowSettingsWindowCore();
    }

    public void ShowSettingsPage(string settingsPageId)
        => ShowSettingsPage(settingsPageId, null);

    private void ShowSettingsPage(string settingsPageId, string? itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPageId);
        _settingsViewModel.Navigate(settingsPageId);
        ShowSettingsWindowCore(itemId);
    }

    private void ShowSettingsWindowCore(string? itemId = null)
    {
        _settingsWindow?.NavigateToSelectedPage(itemId);

        if (_settingsWindow is null)
        {
            return;
        }

        if (_settingsWindow.IsVisible)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            if (_coordinator is not null) _dialoguePlacement?.ApplyOnOpen(_settingsWindow, _coordinator.PortraitDeviceBounds);
            UpdateManagementPriority();
            _settingsWindow.Activate();
            return;
        }

        if (_coordinator is not null) _dialoguePlacement?.ApplyOnOpen(_settingsWindow, _coordinator.PortraitDeviceBounds);
        _settingsWindow.Show();
        _settingsWindow.Activate();
        UpdateManagementPriority();
    }

    public ContextMenu PortraitMenu => _portraitMenu;

    public void ShowFirstStartChat()
    {
        if (_dialogue is null)
        {
            return;
        }

        _dialogue.NavigateTo(MainNavigationTarget.Companion);
        ShowDialogueWindow();

        if (_dialogue.Conversation.IsConfigurationRequired)
        {
            ShowSettings(SettingsSection.ModelConnection);
        }
    }
    public void ShowPortrait()
    {
        _lifetime.AttachPetWindow(_portrait);
        _coordinator.InitializePlacement();
        _portrait.Show();
        _cardDeck?.ShowIdlePeek();
    }

    public void Dispose()
    {
        if (_cardDeck is not null)
        {
            _cardDeck.HostNavigationRequested -= OnCardDeckNavigationRequested;
            if (_portrait is not null) _portrait.ContextMenuOpening -= OnPortraitContextMenuOpening;
            _cardDeck.Dispose();
        }
        if (_portrait is not null) _portrait.ChatRequested -= ShowDialogueWindow;
        _tray.ChatRequested -= OnTrayChatRequested;
        if (_portrait is not null) _portrait.ManagementHitTest = null;
        if (_coordinator is not null) _coordinator.GeometryChanged -= OnGeometryChanged;
        if (_dialogueWindow is not null)
        {
            _dialogueWindow.IsVisibleChanged -= OnManagementVisibilityChanged;
            _dialogueWindow.StateChanged -= OnManagementStateChanged;
        }
        if (_settingsWindow is not null)
        {
            _settingsWindow.IsVisibleChanged -= OnManagementVisibilityChanged;
            _settingsWindow.StateChanged -= OnManagementStateChanged;
        }
        _tray.ShowHideRequested -= OnTrayShowHideRequested;
        _tray.RestoreRequested -= OnTrayRestoreRequested;
        if (_controller is not null) _controller.StateChanged -= OnPortraitStateChanged;
        if (_dialogue is not null)
        {
            _dialogue.SettingsRequested -= OnDialogueSettingsRequested;
            if (_dialogueWindow is not null)
            {
                _dialogueWindow.PresentationRequestedHandler = null;
                _dialogueWindow.LayoutRequestedHandler = null;
            }
        }
        if (_attachedPanel is not null)
        {
            _attachedPanel.SettingsRequested -= OnAttachedPanelSettingsRequested;
            _attachedPanel.ExitRequested -= OnAttachedPanelExitRequested;
        }
    }

    private void OnDialogueSettingsRequested(SettingsSection section) => ShowSettings(section);

    private void OnAttachedPanelSettingsRequested(SettingsSection section) => ShowSettings(section);

    private void OnAttachedPanelExitRequested() => Exit();

    private void OnPortraitContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_cardDeck is null || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        _cardDeck.ToggleStack();
    }

    private void OnCardDeckNavigationRequested(string target)
    {
        switch (target)
        {
            case CardDeckHostNavigationTargets.Dialogue:
                ShowDialogueWindow();
                break;
            case CardDeckHostNavigationTargets.TodoWorkspace:
                if (_openTodoWorkspace is not null) _openTodoWorkspace();
                else _attachedPanel?.OpenTasks();
                break;
            case CardDeckHostNavigationTargets.SettingsAwareness:
                ShowSettingsPage("Understanding");
                break;
            case CardDeckHostNavigationTargets.SettingsMemory:
                ShowSettingsPage("ConversationMemory");
                break;
            case CardDeckHostNavigationTargets.SettingsTopics:
                ShowSettingsPage("Understanding", "topic-materials");
                break;
            case CardDeckHostNavigationTargets.Settings:
                ShowSettings();
                break;
        }
    }

    private ContextMenu CreatePortraitMenu()
    {
        var menu = new ContextMenu
        {
            MaxWidth = 268, MaxHeight = 430,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 250, 248)),
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 31, 27)),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI"), FontSize = 13,
        };
        menu.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FgoPet.UiSdk;component/Ui/Shell/MarginContextMenu.xaml"),
        });
        menu.Style = (Style)menu.FindResource("MarginContextMenu");

        var chatStroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(158, 96, 120));
        var chat = Item(
            MarginStrings.Get("entry.chat"),
            (_, _) => ShowDialogueWindow(),
            "M 2 3 C 2 2.4 2.4 2 3 2 L 11 2 C 11.6 2 12 2.4 12 3 L 12 8 C 12 8.6 11.6 9 11 9 L 6 9 L 3 12 L 3 9 C 2.4 9 2 8.6 2 8 Z",
            chatStroke);
        chat.Foreground = chatStroke;
        chat.InputGestureText = "Ctrl+Alt+Space";
        menu.Items.Add(chat);

        var today = Item(
            MarginStrings.Get("entry.today"),
            (_, _) => _attachedPanel?.OpenTasks(),
            "M 3 2 L 11 2 C 11.5 2 12 2.5 12 3 L 12 11 C 12 11.5 11.5 12 11 12 L 3 12 C 2.5 12 2 11.5 2 11 L 2 3 C 2 2.5 2.5 2 3 2 Z M 4.5 7 L 6.5 9 L 9.5 5");
        today.IsEnabled = _attachedPanel is not null;
        menu.Items.Add(today);

        var focus = Item(
            MarginStrings.Get("entry.focus"),
            (_, _) =>
            {
                if (_attachedPanel is null) return;
                if (_attachedPanel.State == FgoPet.Core.Panels.AttachedPanelState.ExpandedFocus)
                {
                    _attachedPanel.Escape();
                    return;
                }
                if (_attachedPanel.State == FgoPet.Core.Panels.AttachedPanelState.Collapsed) _attachedPanel.PortraitClick();
                if (_attachedPanel.State != FgoPet.Core.Panels.AttachedPanelState.ExpandedFocus) _attachedPanel.FocusClick();
            },
            "M 7 2 A 5 5 0 1 0 7 12 A 5 5 0 1 0 7 2 Z M 7 4.5 L 7 7 L 9 7");
        focus.IsEnabled = _attachedPanel?.CompactSurface is not null;
        menu.Items.Add(focus);

        menu.Items.Add(new Separator());

        menu.Items.Add(Item(
            MarginStrings.Get("entry.settings"),
            (_, _) => ShowSettings(),
            "M 2 4 L 12 4 M 4 2.5 L 4 5.5 M 2 7 L 12 7 M 9 5.5 L 9 8.5 M 2 10 L 12 10 M 6 8.5 L 6 11.5"));

        menu.Items.Add(new Separator());

        menu.Items.Add(Item(
            MarginStrings.Get("entry.hide"),
            (_, _) => ToggleOwnedPortrait(),
            "M 2 7 C 3.5 4 10.5 4 12 7 C 10.5 10 3.5 10 2 7 Z M 7 5.5 A 1.5 1.5 0 1 0 7 8.5 A 1.5 1.5 0 1 0 7 5.5 Z"));

        menu.Items.Add(Item(
            MarginStrings.Get("entry.exit"),
            (_, _) => Exit(),
            "M 5 3 L 2 3 L 2 11 L 5 11 M 9 4 L 12 7 L 9 10 M 5 7 L 12 7"));

        menu.Opened += (_, _) =>
        {
            focus.InputGestureText = _attachedPanel?.IsCompactSurfaceActive == true ? "进行中" : "";
        };

        foreach (var action in menu.Items.OfType<MenuItem>())
            action.Style = (Style)menu.FindResource("MarginContextAction");
        return menu;
    }

    private static MenuItem Item(string title, System.Windows.RoutedEventHandler handler, string? iconPathData = null, System.Windows.Media.Brush? iconStroke = null)
    {
        var item = new MenuItem { Header = title };
        item.Click += handler;
        if (!string.IsNullOrEmpty(iconPathData))
        {
            var stroke = iconStroke ?? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(102, 97, 89));
            var icon = new System.Windows.Shapes.Path
            {
                Width = 14,
                Height = 14,
                Data = System.Windows.Media.Geometry.Parse(iconPathData),
                Stroke = stroke,
                StrokeThickness = 1.2,
                StrokeLineJoin = System.Windows.Media.PenLineJoin.Round,
                StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
                StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
                Fill = System.Windows.Media.Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            item.Icon = icon;
        }
        return item;
    }

    private void OpenPackagesRoot()
    {
        Directory.CreateDirectory(_paths.PackagesRoot);
        Process.Start(new ProcessStartInfo("explorer.exe", _paths.PackagesRoot) { UseShellExecute = true });
    }

    private void OnPortraitStateChanged(object? sender, EventArgs e) =>
        _portrait.Dispatcher.BeginInvoke(() =>
        {
            if (!_portrait.IsVisible && !_portraitHiddenByUser)
            {
                ShowPortrait();
            }
        });

    private void OnTrayRestoreRequested(object? sender, EventArgs e)
    {
        if (!_portrait.IsVisible) ToggleOwnedPortrait();
        ShowDialogueWindow();
    }

    private void OnTrayChatRequested(object? sender, EventArgs e) => ShowDialogueWindow();

    private void UpdateManagementPriority()
    {
        if (_portrait is null) return;
        // The companion's topmost setting does not apply to Chat. Its owned dialogs
        // also remain ordinary windows so users can reach their source window.
        if (_dialogueWindow is not null) _dialogueWindow.Topmost = false;
        if (_settingsWindow is not null) _settingsWindow.Topmost = _portrait.Topmost;
    }

    private void OnManagementVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateManagementPriority();
    private void OnManagementStateChanged(object? sender, EventArgs args) => UpdateManagementPriority();
    private bool IsManagementHit(Point screenPoint) => Contains(_dialogueWindow, screenPoint) || Contains(_settingsWindow, screenPoint);
    private static bool Contains(Window? window, Point screenPoint)
    {
        return TransientSurfacePlacement.ContainsScreenPoint(window, screenPoint);
    }
    private void OnDialogueLayoutRequested()
    {
        if (_dialogueWindow?.IsVisible == true && _dialogueWindow.WindowState == WindowState.Normal)
            _dialoguePlacement?.ApplyChatOnOpen(_dialogueWindow, _coordinator.PortraitDeviceBounds);
    }
    private void OnGeometryChanged()
    {
        OnDialogueLayoutRequested();
        if (_settingsWindow?.IsVisible == true && _settingsWindow.WindowState != WindowState.Minimized)
            _dialoguePlacement?.ApplyOnOpen(_settingsWindow, _coordinator.PortraitDeviceBounds);
    }

    private void OnTrayShowHideRequested(object? sender, EventArgs e)
    {
        if (_portrait.Dispatcher.CheckAccess())
        {
            ToggleOwnedPortrait();
            return;
        }

        _portrait.Dispatcher.BeginInvoke(ToggleOwnedPortrait, DispatcherPriority.Send);
    }

    private void ToggleOwnedPortrait()
    {
        if (_portrait.IsVisible)
        {
            _portraitHiddenByUser = true;
            _portrait.Hide();
            return;
        }

        _portraitHiddenByUser = false;
        if (_controller is null || _controller.CurrentFrame is not null || _characterSettings is null)
        {
            ShowPortrait();
            _portrait.Activate();
            return;
        }

        if (_portraitRecovery is null || _portraitRecovery.IsCompleted)
        {
            _portraitRecovery = RecoverAndShowPortraitAsync();
        }
    }

    private async Task RecoverAndShowPortraitAsync()
    {
        var selection = _characterSettings?.Load().Selection;
        if (selection is null)
        {
            ShowSettings(SettingsSection.RolePackages);
            return;
        }

        try
        {
            await _activatePortrait(selection, CancellationToken.None);
            ShowPortrait();
            _portrait.Activate();
        }
        catch (Exception error)
        {
            ShowSettings(SettingsSection.RolePackages);
            MessageBox.Show(
                $"人物加载失败：{error.Message}",
                "FGO Pet",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Exit()
    {
        _lifetime.RequestNormalExit();
    }
}
