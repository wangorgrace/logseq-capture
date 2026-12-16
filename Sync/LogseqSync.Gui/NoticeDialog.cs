using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LogseqSync.Gui;

public enum NoticeTone
{
    Info,
    Success,
    Warning,
    Error,
}

public static class NoticeDialog
{
    public static void Show(Window? owner, string title, string message, NoticeTone tone = NoticeTone.Info)
    {
        var dialog = new NoticeWindow(title, message, tone);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.ShowDialog();
    }
}

internal sealed class NoticeWindow : Window
{
    public NoticeWindow(string title, string message, NoticeTone tone)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 620;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        AllowsTransparency = true;
        Background = Brushes.Transparent;

        var toneBrush = ResolveBrush(tone switch
        {
            NoticeTone.Success => "SuccessBrush",
            NoticeTone.Warning => "WarningBrush",
            NoticeTone.Error => "ErrorBrush",
            _ => "PrimaryBrush",
        });
        var toneLabel = tone switch
        {
            NoticeTone.Success => "成功",
            NoticeTone.Warning => "注意",
            NoticeTone.Error => "错误",
            _ => "提示",
        };

        var root = new Border
        {
            Margin = new Thickness(18),
            CornerRadius = new CornerRadius(14),
            Background = ResolveBrush("Surface1Brush"),
            BorderBrush = ResolveBrush("HairlineStrongBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24),
            Effect = new DropShadowEffect
            {
                BlurRadius = 28,
                ShadowDepth = 6,
                Opacity = 0.55,
                Color = Colors.Black,
            },
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new DockPanel { LastChildFill = false };
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
                DragMove();
        };

        var markRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        markRow.Children.Add(new Border
        {
            Width = 8,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = toneBrush,
            VerticalAlignment = VerticalAlignment.Center,
        });
        markRow.Children.Add(new TextBlock
        {
            Text = toneLabel,
            Foreground = toneBrush,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(markRow);

        var closeButton = new Button
        {
            Content = "",
            Style = (Style)FindResource("GhostButtonStyle"),
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 10,
            Padding = new Thickness(8, 4, 8, 4),
            MinHeight = 0,
            HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "关闭",
        };
        closeButton.Click += (_, _) => Close();
        DockPanel.SetDock(closeButton, Dock.Right);
        header.Children.Add(closeButton);
        grid.Children.Add(header);
        Grid.SetRow(header, 0);

        var titleBlock = new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = ResolveBrush("InkBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 0),
        };
        grid.Children.Add(titleBlock);
        Grid.SetRow(titleBlock, 1);

        var messageScroll = new ScrollViewer
        {
            MaxHeight = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 8, 0, 0),
        };
        messageScroll.Content = new TextBlock
        {
            Text = message,
            FontSize = 13,
            Foreground = ResolveBrush("InkMutedBrush"),
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
        };
        grid.Children.Add(messageScroll);
        Grid.SetRow(messageScroll, 2);

        var okButton = new Button
        {
            Content = "好的",
            Style = (Style)FindResource("PrimaryButtonStyle"),
            IsDefault = true,
            IsCancel = true,
            MinWidth = 84,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };
        okButton.Click += (_, _) => Close();
        grid.Children.Add(okButton);
        Grid.SetRow(okButton, 3);

        root.Child = grid;
        Content = root;
        Loaded += (_, _) => okButton.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
    }

    private static Brush ResolveBrush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}
