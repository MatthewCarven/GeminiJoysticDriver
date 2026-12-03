using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using JoystickMouse.Core.Calibration;
using JoystickMouse.Core.Engine;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Keyboard;
using JoystickMouse.Core.Profiles;
using JoystickMouse.Overlay;
using JoystickMouse.Platform;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;

namespace JoystickMouse;

public sealed class BindingRowViewModel : INotifyPropertyChanged
{
    public ActionId Action { get; init; }
    public string Label { get; init; } = "";
    public string Hint { get; init; } = "";

    private string _bindingDisplay = "Unbound";
    public string BindingDisplay
    {
        get => _bindingDisplay;
        set
        {
            if (_bindingDisplay != value)
            {
                _bindingDisplay = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BindingDisplay)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class RawAxisRowViewModel : INotifyPropertyChanged
{
    public int Index { get; init; }
    public string Name => $"Axis {Index}";

    private double _value;
    public double Value
    {
        get => _value;
        set
        {
            if (Math.Abs(_value - value) > 0.002)
            {
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueText)));
            }
        }
    }

    public string ValueText => $"{_value:+0.00;-0.00}";
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private readonly SdlInputService _input = new();
    private readonly Win32MouseOutput _mouse = new();
    private readonly Win32KeyboardOutput _keyboardOutput = new();
    private readonly WindowsMonitorProvider _monitors = new();
    private readonly ProfileStore _profileStore = new();
    private readonly JoystickMouseEngine _engine;
    private readonly GridOverlayWindow _overlay = new();
    private readonly OnScreenKeyboardWindow _keyboardWindow = new();
    private readonly DispatcherTimer _pollTimer;
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();

    private IReadOnlyList<ControllerInfo> _controllers = [];
    private ControllerProfile _profile = ControllerProfile.CreateDefaultForGameController("default", "No Controller");
    private bool _suppressUiEvents = true;

    // Button binding capture state
    private ActionId? _capturingAction;
    private RawControllerSnapshot? _captureBaseline;

    // Stick calibration wizard state
    private readonly StickCalibrationSession _calSession = new();
    private bool _calibratingSecondary;

    private readonly ObservableCollection<BindingRowViewModel> _bindingRows = [];
    private readonly ObservableCollection<RawAxisRowViewModel> _rawAxisRows = [];
    private long _lastTickMs;

    public MainWindow()
    {
        InitializeComponent();
        _engine = new JoystickMouseEngine(_mouse, _monitors, _keyboardOutput);

        _keyboardWindow.KeyClicked += coord => _engine.Keyboard.TypeKeyAt(coord, _keyboardOutput);
        _keyboardWindow.LayerClicked += () => _engine.Keyboard.CycleLayer();
        _keyboardWindow.SpecialKeyClicked += key => _keyboardOutput.SendSpecialKey(key);
        _keyboardWindow.CloseClicked += () => _engine.Keyboard.Close();

        PopulateComboBoxes();
        InitializeBindingRows();
        RawAxesItemsControl.ItemsSource = _rawAxisRows;
        SyncUiFromProfile();

        _input.DevicesChanged += () => Dispatcher.BeginInvoke(RefreshControllers);

        if (!_input.Initialize(out string? err))
        {
            StatusText.Text = $"SDL2 init error: {err}";
        }
        else
        {
            RefreshControllers();
        }

        _pollTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8) // ~125 Hz polling
        };
        _pollTimer.Tick += PollTimer_Tick;
        _pollTimer.Start();

        Closed += MainWindow_Closed;
    }

    private void PopulateComboBoxes()
    {
        _suppressUiEvents = true;
        TargetRightModeCombo.ItemsSource = new[]
        {
            new KeyValuePair<QuickTargetRightStickMode, string>(QuickTargetRightStickMode.MicroNudge, "Option A: Micro-Nudge inside cell"),
            new KeyValuePair<QuickTargetRightStickMode, string>(QuickTargetRightStickMode.DualStick81Zone, "Option B: Dual-Stick 81-Zone (9×9)"),
            new KeyValuePair<QuickTargetRightStickMode, string>(QuickTargetRightStickMode.Disabled, "Disabled")
        };
        TargetRightModeCombo.DisplayMemberPath = "Value";
        TargetRightModeCombo.SelectedValuePath = "Key";

        TargetTriggerModeCombo.ItemsSource = new[]
        {
            new KeyValuePair<QuickTargetTriggerMode, string>(QuickTargetTriggerMode.TapToDrill, "Tap-to-Drill (aim + tap Quick Target)"),
            new KeyValuePair<QuickTargetTriggerMode, string>(QuickTargetTriggerMode.FlickAndRelease, "Flick-and-Release (hold Quick Target + flick)")
        };
        TargetTriggerModeCombo.DisplayMemberPath = "Value";
        TargetTriggerModeCombo.SelectedValuePath = "Key";

        DefaultRightModeCombo.ItemsSource = new[]
        {
            new KeyValuePair<RightStickMode, string>(RightStickMode.Scroll, "Smooth 2D Scroll (Default)"),
            new KeyValuePair<RightStickMode, string>(RightStickMode.FineCursor, "Fine / Sniper Cursor"),
            new KeyValuePair<RightStickMode, string>(RightStickMode.RadialShortcuts, "Radial Shortcuts (Extensible)"),
            new KeyValuePair<RightStickMode, string>(RightStickMode.Disabled, "Disabled")
        };
        DefaultRightModeCombo.DisplayMemberPath = "Value";
        DefaultRightModeCombo.SelectedValuePath = "Key";

        KbAimModeCombo.ItemsSource = new[]
        {
            new KeyValuePair<KeyboardAimMode, string>(KeyboardAimMode.DirectPositional, "Direct Positional Aim (instant half-grid)"),
            new KeyValuePair<KeyboardAimMode, string>(KeyboardAimMode.CursorStepping, "Cursor Stepping (classic key-by-key)")
        };
        KbAimModeCombo.DisplayMemberPath = "Value";
        KbAimModeCombo.SelectedValuePath = "Key";

        KbConfirmModeCombo.ItemsSource = new[]
        {
            new KeyValuePair<KeyboardConfirmMode, string>(KeyboardConfirmMode.ActiveStickWins, "Active Stick Wins (Left Click types active key)"),
            new KeyValuePair<KeyboardConfirmMode, string>(KeyboardConfirmMode.TwoThumbSplit, "Two-Thumb Split (LB/RightClick = Left, RB/LeftClick = Right)")
        };
        KbConfirmModeCombo.DisplayMemberPath = "Value";
        KbConfirmModeCombo.SelectedValuePath = "Key";

        _suppressUiEvents = false;
    }

    private void InitializeBindingRows()
    {
        var meta = new (ActionId Action, string Label, string Hint)[]
        {
            (ActionId.QuickTarget, "Quick Target (3×3 Grid)", "Enter central target mode / confirm & subdivide"),
            (ActionId.QuickTargetBack, "Quick Target Undo", "Zoom out one grid level"),
            (ActionId.QuickTargetCancel, "Quick Target Cancel", "Exit grid overlay immediately"),
            (ActionId.LeftClick, "Left Click (Hold to Drag)", "Primary mouse button"),
            (ActionId.RightClick, "Right Click", "Context menu button"),
            (ActionId.MiddleClick, "Middle Click", "Wheel click / open in new tab"),
            (ActionId.DoubleClick, "Double Click", "Instant double left-click"),
            (ActionId.SwitchMonitor, "Switch Monitor", "Jump cursor & grid to next display"),
            (ActionId.ToggleEnabled, "Pause / Resume Driver", "Temporarily disable mouse output"),
            (ActionId.ToggleKeyboard, "Toggle On-Screen Keyboard", "Open/close the split-stick floating keyboard"),
            (ActionId.KeyboardEnter, "Keyboard: Enter (Shortcut)", "Optional button for Enter while OSK is open"),
            (ActionId.KeyboardBackspace, "Keyboard: Backspace (Shortcut)", "Optional button for Backspace while OSK is open"),
            (ActionId.KeyboardSpace, "Keyboard: Space (Shortcut)", "Optional button for Space while OSK is open"),
            (ActionId.KeyboardLayer, "Keyboard: Cycle Layer (Shortcut)", "Optional button to switch abc / ABC / 123 while OSK is open"),
            (ActionId.HoldPrimaryFineAim, "Hold: Primary Fine Aim", "Hold to slow primary stick for pixel precision"),
            (ActionId.HoldRightStickFineAim, "Hold: Right Stick → Fine Aim", "Mode-shift right stick to Fine Cursor while held"),
            (ActionId.HoldRightStickScroll, "Hold: Right Stick → Scroll", "Mode-shift right stick to Scroll while held"),
            (ActionId.HoldRightStickRadial, "Hold: Right Stick → Radial", "Mode-shift right stick to Radial Shortcuts while held")
        };

        foreach (var item in meta)
        {
            _bindingRows.Add(new BindingRowViewModel
            {
                Action = item.Action,
                Label = item.Label,
                Hint = item.Hint
            });
        }
        BindingsItemsControl.ItemsSource = _bindingRows;
    }

    private void RefreshControllers()
    {
        _suppressUiEvents = true;
        _controllers = _input.GetConnectedControllers();

        ControllerCombo.ItemsSource = _controllers.Select(c =>
            $"{c.Name} ({(c.IsGameController ? "Gamepad" : "Generic USB")})").ToList();

        if (_controllers.Count > 0)
        {
            int idx = 0;
            if (_input.ActiveController is not null)
            {
                for (int i = 0; i < _controllers.Count; i++)
                {
                    if (_controllers[i].InstanceId == _input.ActiveController.InstanceId)
                    {
                        idx = i;
                        break;
                    }
                }
            }

            ControllerCombo.SelectedIndex = idx;
            SelectControllerAtIndex(idx);
        }
        else
        {
            _input.CloseActive();
            StatusText.Text = "No controller detected — plug in an Xbox, PlayStation, or generic USB joystick.";
        }
        _suppressUiEvents = false;
    }

    private void SelectControllerAtIndex(int index)
    {
        if (index < 0 || index >= _controllers.Count) return;

        bool forceRaw = ForceRawModeCheck.IsChecked == true;
        if (_input.SelectController(index, forceRaw) && _input.ActiveController is { } info)
        {
            _profile = _profileStore.LoadOrCreate(info);
            PopulateAxisSelectors(Math.Max(6, info.AxisCount));
            SyncUiFromProfile();
            StatusText.Text = $"Connected: {info.Name} ({(info.IsGameController ? "Gamepad" : "Raw USB")} · {info.AxisCount} axes, {info.ButtonCount} buttons)";
        }
    }

    private void PopulateAxisSelectors(int axisCount)
    {
        var items = Enumerable.Range(0, axisCount)
            .Select(i => new KeyValuePair<int, string>(i, $"Axis {i}"))
            .ToList();

        foreach (var combo in new[] { PrimaryAxisXCombo, PrimaryAxisYCombo, SecondaryAxisXCombo, SecondaryAxisYCombo })
        {
            combo.ItemsSource = items;
            combo.DisplayMemberPath = "Value";
            combo.SelectedValuePath = "Key";
        }

        _rawAxisRows.Clear();
        for (int i = 0; i < axisCount; i++)
            _rawAxisRows.Add(new RawAxisRowViewModel { Index = i });
    }

    private void SyncUiFromProfile()
    {
        _suppressUiEvents = true;

        TargetRightModeCombo.SelectedValue = _profile.TargetRightStickMode;
        TargetTriggerModeCombo.SelectedValue = _profile.TargetTriggerMode;
        DefaultRightModeCombo.SelectedValue = _profile.DefaultRightStickMode;

        MaxDepthSlider.Value = _profile.MaxTargetDepth;
        MaxDepthValueText.Text = _profile.MaxTargetDepth.ToString();

        SectorThresholdSlider.Value = _profile.TargetSectorThreshold;
        SectorThresholdText.Text = _profile.TargetSectorThreshold.ToString("0.00");

        ShowOverlayCheck.IsChecked = _profile.ShowGridOverlay;
        AutoExitOnClickCheck.IsChecked = _profile.AutoExitTargetOnClick;

        CursorSpeedSlider.Value = _profile.CursorSpeedPxPerSec;
        CursorSpeedText.Text = ((int)_profile.CursorSpeedPxPerSec).ToString();

        FineSpeedSlider.Value = _profile.FineCursorSpeedPxPerSec;
        FineSpeedText.Text = ((int)_profile.FineCursorSpeedPxPerSec).ToString();

        ScrollSpeedSlider.Value = _profile.ScrollSpeedNotchesPerSec;
        ScrollSpeedText.Text = ((int)_profile.ScrollSpeedNotchesPerSec).ToString();

        InvertScrollCheck.IsChecked = _profile.InvertScrollY;

        KbAimModeCombo.SelectedValue = _profile.KeyboardAimMode;
        KbConfirmModeCombo.SelectedValue = _profile.KeyboardConfirmMode;
        KbSplitDualStickCheck.IsChecked = _profile.KeyboardSplitDualStick;

        // Calibration tab
        if (PrimaryAxisXCombo.ItemsSource is null)
            PopulateAxisSelectors(6);

        PrimaryAxisXCombo.SelectedValue = _profile.PrimaryStick.X.AxisIndex;
        PrimaryAxisYCombo.SelectedValue = _profile.PrimaryStick.Y.AxisIndex;
        PrimaryDeadzoneSlider.Value = _profile.PrimaryStick.Deadzone;
        PrimaryDeadzoneText.Text = _profile.PrimaryStick.Deadzone.ToString("0.00");
        PrimaryCurveSlider.Value = _profile.PrimaryStick.ResponseExponent;
        PrimaryCurveText.Text = _profile.PrimaryStick.ResponseExponent.ToString("0.0");
        PrimaryInvertXCheck.IsChecked = _profile.PrimaryStick.X.Inverted;
        PrimaryInvertYCheck.IsChecked = _profile.PrimaryStick.Y.Inverted;

        SecondaryEnabledCheck.IsChecked = _profile.SecondaryStick.Enabled;
        SecondaryAxisXCombo.SelectedValue = _profile.SecondaryStick.X.AxisIndex;
        SecondaryAxisYCombo.SelectedValue = _profile.SecondaryStick.Y.AxisIndex;
        SecondaryDeadzoneSlider.Value = _profile.SecondaryStick.Deadzone;
        SecondaryDeadzoneText.Text = _profile.SecondaryStick.Deadzone.ToString("0.00");
        SecondaryInvertXCheck.IsChecked = _profile.SecondaryStick.X.Inverted;
        SecondaryInvertYCheck.IsChecked = _profile.SecondaryStick.Y.Inverted;

        UpdateCalibrationSummaryText();
        RefreshBindingDisplays();

        _suppressUiEvents = false;
    }

    private void RefreshBindingDisplays()
    {
        foreach (var row in _bindingRows)
        {
            var b = _profile.GetBinding(row.Action);
            row.BindingDisplay = b?.DisplayName ?? "Unbound";
        }
    }

    private void UpdateCalibrationSummaryText()
    {
        var p = _profile.PrimaryStick;
        PrimaryAxesSummary.Text = $"X: Axis {p.X.AxisIndex} [{p.X.Min:0.00} .. {p.X.Center:0.00} .. {p.X.Max:0.00}]   Y: Axis {p.Y.AxisIndex} [{p.Y.Min:0.00} .. {p.Y.Center:0.00} .. {p.Y.Max:0.00}]";
        var s = _profile.SecondaryStick;
        SecondaryAxesSummary.Text = $"X: Axis {s.X.AxisIndex} [{s.X.Min:0.00} .. {s.X.Center:0.00} .. {s.X.Max:0.00}]   Y: Axis {s.Y.AxisIndex} [{s.Y.Min:0.00} .. {s.Y.Center:0.00} .. {s.Y.Max:0.00}]";
    }

    private void PollTimer_Tick(object? sender, EventArgs e)
    {
        long nowMs = _frameClock.ElapsedMilliseconds;
        double dt = _lastTickMs == 0 ? 0.008 : (nowMs - _lastTickMs) / 1000.0;
        _lastTickMs = nowMs;

        var raw = _input.Poll();
        UpdateRawMonitor(raw);

        // 1. Calibration Wizard capture mode (suppresses mouse output while calibrating)
        if (_calSession.Phase is CalibrationPhase.SamplingCenter or CalibrationPhase.SamplingRange)
        {
            _calSession.FeedSample(raw);
            return;
        }

        // 2. Button Binding capture mode
        if (_capturingAction.HasValue)
        {
            if (TryDetectPressedInput(raw, _captureBaseline, out var detected))
            {
                _profile.SetBinding(_capturingAction.Value, detected);
                BindPromptText.Text = $"Bound {_capturingAction.Value} → {detected.DisplayName}";
                _capturingAction = null;
                _captureBaseline = null;
                RefreshBindingDisplays();
            }
            return;
        }

        // 3. Normal Engine Tick
        var status = _engine.Tick(raw, _profile, dt);

        // Update HUD Overlays
        _overlay.UpdateOverlay(status.OverlayState, _profile.ShowGridOverlay);
        _keyboardWindow.UpdateKeyboard(status.KeyboardState);

        // Update UI visualizer & status
        DrawStickScope(PrimaryStickCanvas, status.PrimaryStick, _profile.PrimaryStick.Deadzone,
            status.OverlayState.IsActive ? Colors.DeepSkyBlue : Colors.LimeGreen);
        DrawStickScope(SecondaryStickCanvas, status.SecondaryStick, _profile.SecondaryStick.Deadzone,
            Colors.Gold);

        StickReadoutText.Text = $"L: ({status.PrimaryStick.X:+0.00;-0.00}) ({status.PrimaryStick.Y:+0.00;-0.00})   R: ({status.SecondaryStick.X:+0.00;-0.00}) ({status.SecondaryStick.Y:+0.00;-0.00})";

        string modeLabel = !status.DriverEnabled
            ? "PAUSED"
            : status.KeyboardState.IsOpen
                ? $"ON-SCREEN KEYBOARD ({status.KeyboardState.Layer})"
                : status.OverlayState.IsActive
                    ? $"QUICK TARGET L{status.OverlayState.Depth}/{status.OverlayState.MaxDepth}"
                    : $"Normal · Right Stick: {status.ActiveRightStickMode}{(status.PrimaryFineAimHeld ? " · Fine Aim" : "")}";

        LiveModeText.Text = $"Mode: {modeLabel}";
        ToggleActiveBtn.Content = status.DriverEnabled ? "Active (Pause)" : "Paused (Resume)";
    }

    private void UpdateRawMonitor(RawControllerSnapshot raw)
    {
        if (raw.Axes.Length > _rawAxisRows.Count)
            PopulateAxisSelectors(raw.Axes.Length);

        for (int i = 0; i < raw.Axes.Length && i < _rawAxisRows.Count; i++)
            _rawAxisRows[i].Value = raw.Axes[i];

        var pressed = new List<string>();
        for (int i = 0; i < raw.Buttons.Length; i++)
            if (raw.Buttons[i]) pressed.Add($"B{i}");
        for (int i = 0; i < raw.Hats.Length; i++)
            if (raw.Hats[i] != HatDirection.Centered) pressed.Add($"Hat{i}:{raw.Hats[i]}");

        RawButtonsReadout.Text = pressed.Count > 0
            ? $"Pressed: {string.Join(", ", pressed)}"
            : "Pressed: none";
    }

    private static bool TryDetectPressedInput(RawControllerSnapshot current, RawControllerSnapshot? baseline, out InputBinding detected)
    {
        detected = null!;

        // Check buttons first
        for (int i = 0; i < current.Buttons.Length; i++)
        {
            bool wasDown = baseline is not null && i < baseline.Buttons.Length && baseline.Buttons[i];
            if (current.Buttons[i] && !wasDown)
            {
                detected = InputBinding.Button(i);
                return true;
            }
        }

        // Check hats / D-Pad
        for (int i = 0; i < current.Hats.Length; i++)
        {
            var prev = baseline is not null && i < baseline.Hats.Length ? baseline.Hats[i] : HatDirection.Centered;
            if (current.Hats[i] != HatDirection.Centered && current.Hats[i] != prev)
            {
                detected = InputBinding.Hat(i, current.Hats[i]);
                return true;
            }
        }

        // Check triggers / axes moved significantly from baseline
        for (int i = 0; i < current.Axes.Length; i++)
        {
            float prev = baseline is not null && i < baseline.Axes.Length ? baseline.Axes[i] : 0f;
            float delta = current.Axes[i] - prev;
            if (delta > 0.65f && current.Axes[i] > 0.5f)
            {
                detected = InputBinding.AxisPos(i, 0.45f);
                return true;
            }
            if (delta < -0.65f && current.Axes[i] < -0.5f)
            {
                detected = InputBinding.AxisNeg(i, 0.45f);
                return true;
            }
        }

        return false;
    }

    private static void DrawStickScope(Canvas canvas, Vector2D vec, float deadzone, Color dotColor)
    {
        canvas.Children.Clear();
        double w = canvas.Width;
        double h = canvas.Height;
        double cx = w / 2.0;
        double cy = h / 2.0;
        double r = Math.Min(w, h) / 2.0 - 6;

        // Outer circle
        var outer = new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Fill = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            Stroke = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(outer, cx - r);
        Canvas.SetTop(outer, cy - r);
        canvas.Children.Add(outer);

        // Deadzone circle
        double dr = r * Math.Clamp(deadzone, 0.05, 0.6);
        var dz = new Ellipse
        {
            Width = dr * 2,
            Height = dr * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(120, 148, 163, 184)),
            StrokeDashArray = [2, 2],
            StrokeThickness = 1
        };
        Canvas.SetLeft(dz, cx - dr);
        Canvas.SetTop(dz, cy - dr);
        canvas.Children.Add(dz);

        // Crosshair axes
        var axisBrush = new SolidColorBrush(Color.FromArgb(70, 148, 163, 184));
        canvas.Children.Add(new Line { X1 = cx - r, Y1 = cy, X2 = cx + r, Y2 = cy, Stroke = axisBrush });
        canvas.Children.Add(new Line { X1 = cx, Y1 = cy - r, X2 = cx, Y2 = cy + r, Stroke = axisBrush });

        // Stick position dot
        double dx = cx + vec.X * r;
        double dy = cy + vec.Y * r;
        var dot = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = new SolidColorBrush(dotColor),
            Stroke = Brushes.White,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(dot, dx - 6);
        Canvas.SetTop(dot, dy - 6);
        canvas.Children.Add(dot);
    }

    // --- UI Event Handlers ---

    private void ControllerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        SelectControllerAtIndex(ControllerCombo.SelectedIndex);
    }

    private void RefreshControllers_Click(object sender, RoutedEventArgs e) => RefreshControllers();

    private void ToggleActive_Click(object sender, RoutedEventArgs e)
    {
        _engine.IsEnabled = !_engine.IsEnabled;
        if (!_engine.IsEnabled)
        {
            _engine.ReleaseAllMouseButtons();
            _engine.QuickTarget.Exit();
        }
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        _profileStore.Save(_profile);
        StatusText.Text = $"Saved profile for {_profile.DeviceName}.";
    }

    private void SettingsControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;

        if (TargetRightModeCombo.SelectedValue is QuickTargetRightStickMode trm)
            _profile.TargetRightStickMode = trm;
        if (TargetTriggerModeCombo.SelectedValue is QuickTargetTriggerMode ttm)
            _profile.TargetTriggerMode = ttm;
        if (DefaultRightModeCombo.SelectedValue is RightStickMode drm)
            _profile.DefaultRightStickMode = drm;

        _profile.MaxTargetDepth = (int)Math.Round(MaxDepthSlider.Value);
        MaxDepthValueText.Text = _profile.MaxTargetDepth.ToString();

        _profile.TargetSectorThreshold = (float)SectorThresholdSlider.Value;
        SectorThresholdText.Text = _profile.TargetSectorThreshold.ToString("0.00");

        _profile.ShowGridOverlay = ShowOverlayCheck.IsChecked == true;
        _profile.AutoExitTargetOnClick = AutoExitOnClickCheck.IsChecked == true;

        _profile.CursorSpeedPxPerSec = (float)CursorSpeedSlider.Value;
        CursorSpeedText.Text = ((int)_profile.CursorSpeedPxPerSec).ToString();

        _profile.FineCursorSpeedPxPerSec = (float)FineSpeedSlider.Value;
        FineSpeedText.Text = ((int)_profile.FineCursorSpeedPxPerSec).ToString();

        _profile.ScrollSpeedNotchesPerSec = (float)ScrollSpeedSlider.Value;
        ScrollSpeedText.Text = ((int)_profile.ScrollSpeedNotchesPerSec).ToString();

        _profile.InvertScrollY = InvertScrollCheck.IsChecked == true;

        if (KbAimModeCombo.SelectedValue is KeyboardAimMode kam)
            _profile.KeyboardAimMode = kam;
        if (KbConfirmModeCombo.SelectedValue is KeyboardConfirmMode kcm)
            _profile.KeyboardConfirmMode = kcm;
        _profile.KeyboardSplitDualStick = KbSplitDualStickCheck.IsChecked == true;
    }

    private void ToggleKeyboard_Click(object sender, RoutedEventArgs e)
    {
        var cursor = _mouse.GetCursorPosition();
        var mon = _monitors.GetMonitorContaining(cursor);
        _engine.Keyboard.Toggle(mon, _profile, cursor);
    }

    private void CalibrationSliders_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;

        _profile.PrimaryStick.Deadzone = (float)PrimaryDeadzoneSlider.Value;
        PrimaryDeadzoneText.Text = _profile.PrimaryStick.Deadzone.ToString("0.00");

        _profile.PrimaryStick.ResponseExponent = (float)PrimaryCurveSlider.Value;
        PrimaryCurveText.Text = _profile.PrimaryStick.ResponseExponent.ToString("0.0");

        _profile.PrimaryStick.X.Inverted = PrimaryInvertXCheck.IsChecked == true;
        _profile.PrimaryStick.Y.Inverted = PrimaryInvertYCheck.IsChecked == true;

        _profile.SecondaryStick.Enabled = SecondaryEnabledCheck.IsChecked == true;
        _profile.SecondaryStick.Deadzone = (float)SecondaryDeadzoneSlider.Value;
        SecondaryDeadzoneText.Text = _profile.SecondaryStick.Deadzone.ToString("0.00");
        _profile.SecondaryStick.X.Inverted = SecondaryInvertXCheck.IsChecked == true;
        _profile.SecondaryStick.Y.Inverted = SecondaryInvertYCheck.IsChecked == true;
    }

    private void AxisSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;

        if (PrimaryAxisXCombo.SelectedValue is int px) _profile.PrimaryStick.X.AxisIndex = px;
        if (PrimaryAxisYCombo.SelectedValue is int py) _profile.PrimaryStick.Y.AxisIndex = py;
        if (SecondaryAxisXCombo.SelectedValue is int sx) _profile.SecondaryStick.X.AxisIndex = sx;
        if (SecondaryAxisYCombo.SelectedValue is int sy) _profile.SecondaryStick.Y.AxisIndex = sy;

        UpdateCalibrationSummaryText();
    }

    private void SwapPrimaryAxes_Click(object sender, RoutedEventArgs e)
    {
        (_profile.PrimaryStick.X.AxisIndex, _profile.PrimaryStick.Y.AxisIndex) =
            (_profile.PrimaryStick.Y.AxisIndex, _profile.PrimaryStick.X.AxisIndex);
        SyncUiFromProfile();
    }

    private void SwapSecondaryAxes_Click(object sender, RoutedEventArgs e)
    {
        (_profile.SecondaryStick.X.AxisIndex, _profile.SecondaryStick.Y.AxisIndex) =
            (_profile.SecondaryStick.Y.AxisIndex, _profile.SecondaryStick.X.AxisIndex);
        SyncUiFromProfile();
    }

    private void ForceRawMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        SelectControllerAtIndex(ControllerCombo.SelectedIndex);
    }

    private void StartBindAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ActionId action })
        {
            _capturingAction = action;
            _captureBaseline = _input.Poll();
            BindPromptText.Text = $"Listening for '{action}' — press any button, trigger, or D-pad direction now...";
        }
    }

    private void ClearBindAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ActionId action })
        {
            _profile.SetBinding(action, null);
            RefreshBindingDisplays();
        }
    }

    private void ResetBindings_Click(object sender, RoutedEventArgs e)
    {
        var info = _input.ActiveController;
        _profile = info is not null && !info.IsGameController
            ? ControllerProfile.CreateDefaultForGenericJoystick(info.Guid, info.Name, info.AxisCount)
            : ControllerProfile.CreateDefaultForGameController(info?.Guid ?? "default", info?.Name ?? "Default");
        SyncUiFromProfile();
    }

    private void CalibratePrimary_Click(object sender, RoutedEventArgs e) => StartCalibration(false);
    private void CalibrateSecondary_Click(object sender, RoutedEventArgs e) => StartCalibration(true);

    private void StartCalibration(bool secondary)
    {
        var info = _input.ActiveController;
        if (info is null)
        {
            MessageBox.Show("Connect a controller first.", "Calibration", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _calibratingSecondary = secondary;
        _calSession.Start(info.AxisCount);
        CalibrationStatusText.Text = $"Step 1/2 ({(secondary ? "Secondary" : "Primary")} Stick): Let the stick rest at CENTER, then click 'Next Step'.";
        CalNextBtn.Content = "Next Step";
        CalNextBtn.Visibility = Visibility.Visible;
        CalCancelBtn.Visibility = Visibility.Visible;
    }

    private void CalibrationNext_Click(object sender, RoutedEventArgs e)
    {
        if (_calSession.Phase == CalibrationPhase.SamplingCenter)
        {
            _calSession.AdvanceToRangeSampling();
            CalibrationStatusText.Text = $"Step 2/2 ({(_calibratingSecondary ? "Secondary" : "Primary")} Stick): Rotate the stick in a FULL CIRCLE to its edges, then click 'Finish'.";
            CalNextBtn.Content = "Finish";
        }
        else if (_calSession.Phase == CalibrationPhase.SamplingRange)
        {
            var target = _calibratingSecondary ? _profile.SecondaryStick : _profile.PrimaryStick;
            bool ok = _calSession.TryComplete(target);
            CalibrationStatusText.Text = ok
                ? $"Calibration complete! Detected Axes X={target.X.AxisIndex}, Y={target.Y.AxisIndex}."
                : "Could not detect two axes with enough movement. Try again and rotate the stick fully.";

            CalNextBtn.Visibility = Visibility.Collapsed;
            CalCancelBtn.Visibility = Visibility.Collapsed;
            UpdateCalibrationSummaryText();
            SyncUiFromProfile();
        }
    }

    private void CalibrationCancel_Click(object sender, RoutedEventArgs e)
    {
        _calSession.Cancel();
        CalNextBtn.Visibility = Visibility.Collapsed;
        CalCancelBtn.Visibility = Visibility.Collapsed;
        CalibrationStatusText.Text = "Calibration cancelled.";
    }

    private void OpenWindowsCalibration_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("joy.cpl") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not launch joy.cpl: {ex.Message}";
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _pollTimer.Stop();
        _engine.ReleaseAllMouseButtons();
        _overlay.Close();
        _keyboardWindow.Close();
        _input.Dispose();
    }
}
