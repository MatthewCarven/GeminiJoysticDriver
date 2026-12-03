using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Keyboard;
using JoystickMouse.Core.Output;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

namespace JoystickMouse.Overlay;

public partial class OnScreenKeyboardWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    private static readonly nint HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOSIZE = 0x0001;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    // Maps every logical (row, col) cell to its visual Button (wide Row-3 utility buttons share a Button across spanned cols).
    private readonly Button[,] _cellToButton = new Button[KeyboardLayout.Rows, KeyboardLayout.TotalCols];
    private readonly List<(Button Button, int Row, int ColStart, int ColEnd, SolidColorBrush DefaultBg)> _allButtons = [];

    private KeyboardLayer _renderedLayer = (KeyboardLayer)(-1);
    private ScreenRect _lastMonitor;
    private bool _lastDockAtTop;

    public event Action<KeyCoord>? KeyClicked;
    public event Action? LayerClicked;
    public event Action<SpecialKey>? SpecialKeyClicked;
    public event Action? CloseClicked;

    private static readonly SolidColorBrush KeyNormalBg = new(Color.FromRgb(30, 41, 59));
    private static readonly SolidColorBrush KeyUtilityBg = new(Color.FromRgb(23, 37, 58));
    private static readonly SolidColorBrush KeyEnterBg = new(Color.FromRgb(6, 78, 59));
    private static readonly SolidColorBrush KeyCloseBg = new(Color.FromRgb(127, 29, 29));
    private static readonly SolidColorBrush KeyNormalBorder = new(Color.FromRgb(51, 65, 85));
    private static readonly SolidColorBrush LeftActiveBg = new(Color.FromRgb(2, 132, 199));
    private static readonly SolidColorBrush LeftDimBg = new(Color.FromRgb(12, 74, 110));
    private static readonly SolidColorBrush RightActiveBg = new(Color.FromRgb(217, 119, 6));
    private static readonly SolidColorBrush RightDimBg = new(Color.FromRgb(120, 53, 15));
    private static readonly SolidColorBrush LeftBorderActive = new(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush RightBorderActive = new(Color.FromRgb(250, 204, 21));
    private static readonly SolidColorBrush HalfBorderIdle = new(Color.FromRgb(51, 65, 85));

    public OnScreenKeyboardWindow()
    {
        InitializeComponent();
        BuildKeyGrid();
        SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);
    }

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new nint(MA_NOACTIVATE);
        }
        return 0;
    }

    private void BuildKeyGrid()
    {
        SetupHalfGrid(LeftKeysGrid);
        SetupHalfGrid(RightKeysGrid);

        // Rows 0..2: individual letter/symbol keys
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < KeyboardLayout.TotalCols; c++)
            {
                AddKeyButton(r, c, c, KeyNormalBg, 18);
            }
        }

        // Row 3: wide merged stick-selectable utility keys
        AddKeyButton(3, 0, 1, KeyUtilityBg, 14); // Layer (abc / ABC / 123)
        AddKeyButton(3, 2, 4, KeyUtilityBg, 14); // Space
        AddKeyButton(3, 5, 6, KeyUtilityBg, 14); // Backspace
        AddKeyButton(3, 7, 8, KeyEnterBg, 14);   // Enter
        AddKeyButton(3, 9, 9, KeyCloseBg, 15);   // Close
    }

    private static void SetupHalfGrid(Grid grid)
    {
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        for (int r = 0; r < KeyboardLayout.Rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int c = 0; c < KeyboardLayout.HalfCols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private void AddKeyButton(int row, int colStart, int colEnd, SolidColorBrush defaultBg, double fontSize)
    {
        var coord = new KeyCoord(colStart, row);
        var btn = new Button
        {
            Margin = new Thickness(3),
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Background = defaultBg,
            BorderBrush = KeyNormalBorder,
            BorderThickness = new Thickness(1.5),
            Focusable = false
        };

        btn.Click += (_, _) =>
        {
            var def = KeyboardLayout.GetKey(_renderedLayer == (KeyboardLayer)(-1) ? KeyboardLayer.Lower : _renderedLayer, coord.Col, coord.Row);
            if (def.Meta == KeyboardMetaAction.CycleLayer) LayerClicked?.Invoke();
            else if (def.Meta == KeyboardMetaAction.CloseKeyboard) CloseClicked?.Invoke();
            else if (def.Special.HasValue) SpecialKeyClicked?.Invoke(def.Special.Value);
            else KeyClicked?.Invoke(coord);
        };

        bool isLeftHalf = colStart < KeyboardLayout.HalfCols;
        int localCol = isLeftHalf ? colStart : colStart - KeyboardLayout.HalfCols;
        int span = colEnd - colStart + 1;

        Grid.SetRow(btn, row);
        Grid.SetColumn(btn, localCol);
        Grid.SetColumnSpan(btn, span);

        (isLeftHalf ? LeftKeysGrid : RightKeysGrid).Children.Add(btn);
        _allButtons.Add((btn, row, colStart, colEnd, defaultBg));

        for (int c = colStart; c <= colEnd; c++)
            _cellToButton[row, c] = btn;
    }

    public void UpdateKeyboard(KeyboardOverlayState state)
    {
        if (!state.IsOpen)
        {
            if (Visibility == Visibility.Visible)
                Hide();
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Show();
            PositionOnMonitor(state.MonitorBounds, state.DockAtTop);
        }
        else if (_lastMonitor != state.MonitorBounds || _lastDockAtTop != state.DockAtTop)
        {
            PositionOnMonitor(state.MonitorBounds, state.DockAtTop);
        }

        if (_renderedLayer != state.Layer)
        {
            _renderedLayer = state.Layer;
            foreach (var entry in _allButtons)
            {
                entry.Button.Content = KeyboardLayout.GetKey(state.Layer, entry.ColStart, entry.Row).Label;
            }
        }

        SplitGapColumn.Width = state.IsSplitDualStick ? new GridLength(16) : new GridLength(4);

        string modeDesc = state.IsSplitDualStick
            ? (state.ConfirmMode == KeyboardConfirmMode.TwoThumbSplit ? "Dual-Stick · Two-Thumb (LB=Left, RB=Right)" : "Dual-Stick · Active Stick Wins")
            : "Single-Stick (Centered)";
        string aimDesc = state.AimMode == KeyboardAimMode.DirectPositional ? "Direct Aim" : "Stepping";
        HeaderTitle.Text = $"On-Screen Keyboard — {modeDesc} · {aimDesc}";

        HeaderHint.Text = state.IsSplitDualStick && state.ConfirmMode == KeyboardConfirmMode.TwoThumbSplit
            ? "LB: Left Key · RB: Right Key · Push down to Row 4 for Space / Back / Enter"
            : "Left Click: Type · Push down to Row 4 for Space / Back / Enter (or bind shortcuts)";

        // Highlight active half border
        if (!state.IsSplitDualStick)
        {
            LeftHalfBorder.BorderBrush = LeftBorderActive;
            RightHalfBorder.BorderBrush = LeftBorderActive;
        }
        else if (state.ConfirmMode == KeyboardConfirmMode.TwoThumbSplit)
        {
            LeftHalfBorder.BorderBrush = LeftBorderActive;
            RightHalfBorder.BorderBrush = RightBorderActive;
        }
        else
        {
            LeftHalfBorder.BorderBrush = state.ActiveSide == KeyboardSide.Left ? LeftBorderActive : HalfBorderIdle;
            RightHalfBorder.BorderBrush = state.ActiveSide == KeyboardSide.Right ? RightBorderActive : HalfBorderIdle;
        }

        Button leftSelectedBtn = _cellToButton[state.LeftCursor.Row, state.LeftCursor.Col];
        Button? rightSelectedBtn = state.IsSplitDualStick
            ? _cellToButton[state.RightCursor.Row, state.RightCursor.Col]
            : null;

        foreach (var entry in _allButtons)
        {
            var btn = entry.Button;
            if (ReferenceEquals(btn, leftSelectedBtn))
            {
                bool primary = !state.IsSplitDualStick || state.ConfirmMode == KeyboardConfirmMode.TwoThumbSplit || state.ActiveSide == KeyboardSide.Left;
                btn.Background = primary ? LeftActiveBg : LeftDimBg;
                btn.BorderBrush = Brushes.White;
            }
            else if (ReferenceEquals(btn, rightSelectedBtn))
            {
                bool primary = state.ConfirmMode == KeyboardConfirmMode.TwoThumbSplit || state.ActiveSide == KeyboardSide.Right;
                btn.Background = primary ? RightActiveBg : RightDimBg;
                btn.BorderBrush = Brushes.White;
            }
            else
            {
                btn.Background = entry.DefaultBg;
                btn.BorderBrush = KeyNormalBorder;
            }
        }
    }

    private void PositionOnMonitor(ScreenRect monitor, bool dockAtTop)
    {
        _lastMonitor = monitor;
        _lastDockAtTop = dockAtTop;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0) return;

        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        int physW = (int)Math.Round(Width * dpiX);
        int physH = (int)Math.Round(Height * dpiY);
        int margin = (int)Math.Round(48 * dpiY);

        int x = monitor.Left + (monitor.Width - physW) / 2;
        int y = dockAtTop
            ? monitor.Top + margin
            : monitor.Bottom - physH - margin;

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOSIZE);
    }
}
