using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Profiles;
using JoystickMouse.Core.Targeting;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace JoystickMouse.Overlay;

public partial class GridOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private static readonly nint HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private ScreenRect _lastMonitorBounds;

    private static readonly SolidColorBrush DimBrush = new(Color.FromArgb(45, 10, 14, 24));
    private static readonly SolidColorBrush GridLineBrush = new(Color.FromArgb(180, 90, 210, 255));
    private static readonly SolidColorBrush ActiveCellFill = new(Color.FromArgb(65, 56, 189, 248));
    private static readonly SolidColorBrush ActiveCellStroke = new(Color.FromArgb(230, 56, 189, 248));
    private static readonly SolidColorBrush SubGridLineBrush = new(Color.FromArgb(150, 250, 204, 21));
    private static readonly SolidColorBrush SubCellFill = new(Color.FromArgb(85, 250, 204, 21));
    private static readonly SolidColorBrush CrosshairBrush = new(Color.FromArgb(245, 255, 90, 95));

    public GridOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyClickThroughStyle();
    }

    private void ApplyClickThroughStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public void UpdateOverlay(QuickTargetOverlayState state, bool showOverlay)
    {
        if (!state.IsActive || !showOverlay)
        {
            if (Visibility == Visibility.Visible)
                Hide();
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Show();
            ApplyClickThroughStyle();
        }

        if (_lastMonitorBounds != state.MonitorBounds)
        {
            _lastMonitorBounds = state.MonitorBounds;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != 0)
            {
                SetWindowPos(
                    hwnd, HWND_TOPMOST,
                    state.MonitorBounds.Left, state.MonitorBounds.Top,
                    state.MonitorBounds.Width, state.MonitorBounds.Height,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
        }

        RenderGrid(state);
    }

    private void RenderGrid(QuickTargetOverlayState state)
    {
        OverlayCanvas.Children.Clear();
        if (ActualWidth <= 1 || ActualHeight <= 1 || state.MonitorBounds.Width <= 0 || state.MonitorBounds.Height <= 0)
            return;

        double scaleX = ActualWidth / state.MonitorBounds.Width;
        double scaleY = ActualHeight / state.MonitorBounds.Height;

        double ToX(double px) => (px - state.MonitorBounds.Left) * scaleX;
        double ToY(double py) => (py - state.MonitorBounds.Top) * scaleY;

        var region = state.ActiveRegion;
        double rx = ToX(region.Left);
        double ry = ToY(region.Top);
        double rw = region.Width * scaleX;
        double rh = region.Height * scaleY;

        // Subtle backdrop inside active region
        var regionBg = new Rectangle
        {
            Width = rw,
            Height = rh,
            Fill = DimBrush,
            Stroke = ActiveCellStroke,
            StrokeThickness = 2
        };
        Canvas.SetLeft(regionBg, rx);
        Canvas.SetTop(regionBg, ry);
        OverlayCanvas.Children.Add(regionBg);

        // Highlighted Primary 3x3 Cell
        var pCell = state.HighlightedPrimaryCell;
        var pRect = new Rectangle
        {
            Width = pCell.Width * scaleX,
            Height = pCell.Height * scaleY,
            Fill = ActiveCellFill,
            Stroke = ActiveCellStroke,
            StrokeThickness = 2
        };
        Canvas.SetLeft(pRect, ToX(pCell.Left));
        Canvas.SetTop(pRect, ToY(pCell.Top));
        OverlayCanvas.Children.Add(pRect);

        // 3x3 Grid Divider Lines
        Draw3x3Lines(rx, ry, rw, rh, GridLineBrush, 1.5);

        // Option B: Dual-Stick 81-Zone Nested Sub-Grid inside the highlighted Primary Cell
        if (state.RightStickMode == QuickTargetRightStickMode.DualStick81Zone && state.HighlightedSecondaryCell.HasValue)
        {
            double px = ToX(pCell.Left);
            double py = ToY(pCell.Top);
            double pw = pCell.Width * scaleX;
            double ph = pCell.Height * scaleY;

            Draw3x3Lines(px, py, pw, ph, SubGridLineBrush, 1.0);

            var sCell = state.HighlightedSecondaryCell.Value;
            var sRect = new Rectangle
            {
                Width = sCell.Width * scaleX,
                Height = sCell.Height * scaleY,
                Fill = SubCellFill,
                Stroke = SubGridLineBrush,
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(sRect, ToX(sCell.Left));
            Canvas.SetTop(sRect, ToY(sCell.Top));
            OverlayCanvas.Children.Add(sRect);
        }

        // Crosshair at exact TargetPoint
        double cx = ToX(state.TargetPoint.X);
        double cy = ToY(state.TargetPoint.Y);
        const double cross = 10;

        OverlayCanvas.Children.Add(new Line
        {
            X1 = cx - cross, Y1 = cy, X2 = cx + cross, Y2 = cy,
            Stroke = CrosshairBrush, StrokeThickness = 2
        });
        OverlayCanvas.Children.Add(new Line
        {
            X1 = cx, Y1 = cy - cross, X2 = cx, Y2 = cy + cross,
            Stroke = CrosshairBrush, StrokeThickness = 2
        });

        // Depth badge
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 15, 23, 42)),
            BorderBrush = ActiveCellStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = new TextBlock
            {
                Text = $"L{state.Depth}/{state.MaxDepth} · {(state.RightStickMode == QuickTargetRightStickMode.DualStick81Zone ? "81-Zone" : "Micro-Nudge")}",
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            }
        };
        Canvas.SetLeft(badge, rx + 6);
        Canvas.SetTop(badge, Math.Max(4, ry + 6));
        OverlayCanvas.Children.Add(badge);
    }

    private void Draw3x3Lines(double x, double y, double w, double h, System.Windows.Media.Brush brush, double thickness)
    {
        for (int i = 1; i <= 2; i++)
        {
            double vx = x + w * i / 3.0;
            OverlayCanvas.Children.Add(new Line
            {
                X1 = vx, Y1 = y, X2 = vx, Y2 = y + h,
                Stroke = brush, StrokeThickness = thickness
            });

            double hy = y + h * i / 3.0;
            OverlayCanvas.Children.Add(new Line
            {
                X1 = x, Y1 = hy, X2 = x + w, Y2 = hy,
                Stroke = brush, StrokeThickness = thickness
            });
        }
    }
}
