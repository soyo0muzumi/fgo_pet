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
    public NativeApprovalDialog(ChatWebApproval approval)
    {
        Title = "请核对这项操作";
        Width = 620; Height = 560; MinWidth = 360; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        AllowButton = new Button { Content = "允许", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        DenyButton = new Button { Content = "不允许", IsDefault = true, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        DenyButton.SetResourceReference(Control.BackgroundProperty, SystemColors.HighlightBrushKey);
        DenyButton.SetResourceReference(Control.ForegroundProperty, SystemColors.HighlightTextBrushKey);
        DenyButton.FontWeight = FontWeights.SemiBold;
        AllowButton.Click += (_, _) => Decide(ChatApprovalDecision.Allow);
        DenyButton.Click += (_, _) => Decide(ChatApprovalDecision.Deny);
        actions.Children.Add(AllowButton); actions.Children.Add(DenyButton);
        DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = approval.ActionTitle ?? "操作确认", FontSize = 21,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        Summary = new TextBlock { Text = Display(approval.PlainTextSummary) ?? "请核对下方详情。",
            TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 0, 0, 14) };
        body.Children.Add(Summary);
        body.Children.Add(new TextBlock { Text = $"请在 {approval.ExpiresAt.ToLocalTime():HH:mm:ss} 前确认",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        body.Children.Add(new TextBlock { Text = "「允许」仅限本次操作。选「不允许」会跳过这项操作，关闭窗口会结束请求。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        Details = new TextBox { Text = Display(approval.PlainTextDetails) ?? "", IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 340, Margin = new Thickness(0, 8, 0, 0) };
        DetailsSection = new Expander { Header = "查看操作详情", Content = Details,
            IsExpanded = string.IsNullOrWhiteSpace(approval.PlainTextSummary) };
        body.Children.Add(DetailsSection);
        panel.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = panel;
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            Decide(ChatApprovalDecision.Cancel);
        };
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

    private static string? Display(string? value)
    {
        if (value is null) return null;
        return string.Join("\n", value.Split('\n').Where(line =>
        {
            var trimmed = line.Trim();
            const string label = "冻结版本：";
            return !(trimmed.StartsWith(label, StringComparison.Ordinal) &&
                int.TryParse(trimmed.AsSpan(label.Length).Trim(), out _));
        }));
    }
}
