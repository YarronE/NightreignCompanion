using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed class OverlayWindow : Window
{
    private readonly MapDiagram _diagram = new() { IsOverlay = true, IsHitTestVisible = false, Focusable = false };

    internal OverlayWindow()
    {
        Title = "NightreignCompanion 路线叠加";
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _diagram;
        SourceInitialized += (_, _) => NativeWindow.ApplyOverlayStyles(this);
        PreviewMouseDown += (_, e) => e.Handled = true;
        PreviewKeyDown += (_, e) => e.Handled = true;
    }

    internal void Present(SessionDocument session, RoutePlan plan, Rect bounds)
    {
        if (!plan.HasDrawablePath || plan.Stops.IsEmpty) throw new InvalidOperationException("No confirmed route geometry is available.");
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        _diagram.Update(session, plan);
        Show();
        NativeWindow.ApplyOverlayStyles(this);
    }
}
