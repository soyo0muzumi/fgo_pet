using System.Windows;
using FgoPet.App.Settings;

namespace FgoPet.App.Dialogue;

public interface ICompanionChatPresentation
{
    int UnreadCount { get; }
    string? LatestAssistantReply { get; }
    bool IsConfigurationRequired { get; }
    event Action? UnreadChanged;
    event Action? OpenRequested;
    event Action<SettingsSection>? SettingsRequested;
    void RequestOpen();
    void NavigateToCompanion();
}

public interface ICompanionChatWindow
{
    Window View { get; }
    Action? PresentationRequestedHandler { set; }
    Action? LayoutRequestedHandler { set; }
    void RestorePresentation();
}
