using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FgoPet.Dialogue.Contracts;

namespace FgoPet.App.Dialogue;

internal sealed class NativeApprovalDialog : Window
{
    private readonly DispatcherTimer expiry;
    private bool closing;
    public ChatApprovalDecision Decision { get; private set; } = ChatApprovalDecision.Cancel;
    internal TextBox Details { get; }
    internal TextBlock Summary { get; }
    internal Expander DetailsSection { get; }
    internal Button AllowButton { get; }
    internal Button DenyButton { get; }
    internal Button CancelButton { get; }
    public NativeApprovalDialog(ChatWebApproval approval)
    {
        Title = "Review operation";
        Width = 620; Height = 560; MinWidth = 360; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        AllowButton = new Button { Content = "Allow once", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        DenyButton = new Button { Content = "Deny operation", IsDefault = true, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        CancelButton = new Button { Content = "Cancel task", IsCancel = true, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        DenyButton.SetResourceReference(Control.BackgroundProperty, SystemColors.HighlightBrushKey);
        DenyButton.SetResourceReference(Control.ForegroundProperty, SystemColors.HighlightTextBrushKey);
        DenyButton.FontWeight = FontWeights.SemiBold;
        AllowButton.Click += (_, _) => Decide(ChatApprovalDecision.Allow);
        DenyButton.Click += (_, _) => Decide(ChatApprovalDecision.Deny);
        CancelButton.Click += (_, _) => Decide(ChatApprovalDecision.Cancel);
        actions.Children.Add(AllowButton); actions.Children.Add(DenyButton); actions.Children.Add(CancelButton);
        DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = approval.ActionTitle ?? "Review proposed operation", FontSize = 21,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        Summary = new TextBlock { Text = approval.PlainTextSummary ?? "A concise summary is unavailable. Read the complete frozen details below.",
            TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 14) };
        body.Children.Add(Summary);
        body.Children.Add(new TextBlock { Text = $"Confirm before {approval.ExpiresAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        body.Children.Add(new TextBlock { Text = "Allow once applies only to this exact operation and version. Deny skips this operation; Cancel task ends the request. Closing this window cancels the task.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        Details = new TextBox { Text = approval.PlainTextDetails, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 340, Margin = new Thickness(0, 8, 0, 0) };
        DetailsSection = new Expander { Header = "Full frozen details & arguments", Content = Details,
            IsExpanded = string.IsNullOrWhiteSpace(approval.PlainTextSummary) };
        body.Children.Add(DetailsSection);
        panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = panel;
        FocusManager.SetFocusedElement(this, DenyButton);
        expiry = new DispatcherTimer(DispatcherPriority.Send, Dispatcher);
        expiry.Tick += (_, _) => ArmExpiry();
        Loaded += (_, _) =>
        {
            DenyButton.Focus();
            ArmExpiry();
        };
        Deactivated += (_, _) => Decide(ChatApprovalDecision.Cancel);
        IsVisibleChanged += (_, _) =>
        {
            if (IsLoaded && !IsVisible) Decide(ChatApprovalDecision.Cancel);
        };
        Closing += (_, _) =>
        {
            closing = true;
            expiry.Stop();
        };

        void ArmExpiry()
        {
            expiry.Stop();
            var remaining = approval.ExpiresAt - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) Decide(ChatApprovalDecision.Cancel);
            else
            {
                expiry.Interval = remaining < TimeSpan.FromMinutes(1) ? remaining : TimeSpan.FromMinutes(1);
                expiry.Start();
            }
        }

        void Decide(ChatApprovalDecision requested)
        {
            if (closing) return;
            Decision = approval.ExpiresAt > DateTimeOffset.UtcNow ? requested : ChatApprovalDecision.Cancel;
            Close();
        }
    }
}
