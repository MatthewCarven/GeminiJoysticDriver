using JoystickMouse.Core.Input;
using JoystickMouse.Core.Output;
using JoystickMouse.Core.Profiles;

namespace JoystickMouse.Core.Keyboard;

public sealed record KeyboardOverlayState(
    bool IsOpen,
    bool IsSplitDualStick,
    KeyboardLayer Layer,
    KeyboardAimMode AimMode,
    KeyboardConfirmMode ConfirmMode,
    KeyboardSide ActiveSide,
    KeyCoord LeftCursor,
    KeyCoord RightCursor,
    ScreenRect MonitorBounds,
    bool DockAtTop);

public sealed record KeyboardFrameButtons(
    bool LeftClickJustPressed,
    bool RightClickJustPressed,
    bool BackspaceJustPressed,
    bool SpaceJustPressed,
    bool EnterJustPressed,
    bool CycleLayerJustPressed,
    bool CloseJustPressed);

/// <summary>
/// Pure, deterministic On-Screen Keyboard state machine.
/// Supports Single-Stick (starts centered) and Split Dual-Stick (Left Half + Right Half),
/// both Direct Positional Aim and Cursor Stepping, and both Active-Stick-Wins and Two-Thumb Split confirm modes.
/// </summary>
public sealed class OnScreenKeyboardEngine
{
    private const double StepThreshold = 0.42;
    private const double InitialRepeatDelay = 0.30;
    private const double RepeatInterval = 0.14;
    private const double ActiveStickThreshold = 0.22;

    private double _leftStepCooldown;
    private bool _leftWasDeflected;
    private double _rightStepCooldown;
    private bool _rightWasDeflected;

    public bool IsOpen { get; private set; }
    public KeyboardLayer Layer { get; private set; } = KeyboardLayer.Lower;
    public KeyboardSide ActiveSide { get; private set; } = KeyboardSide.Left;
    public KeyCoord LeftCursor { get; private set; } = new(2, 1);
    public KeyCoord RightCursor { get; private set; } = new(7, 1);
    public ScreenRect MonitorBounds { get; private set; }
    public bool DockAtTop { get; private set; }

    public void Open(ScreenRect monitorBounds, ControllerProfile profile, ScreenPoint? cursorPosition = null)
    {
        MonitorBounds = monitorBounds;
        DockAtTop = cursorPosition.HasValue && cursorPosition.Value.Y >= monitorBounds.Top + monitorBounds.Height / 2;
        IsOpen = true;
        Layer = KeyboardLayer.Lower;
        ActiveSide = KeyboardSide.Left;
        ResetCursors(profile);
    }

    public void Close()
    {
        IsOpen = false;
        _leftStepCooldown = 0;
        _rightStepCooldown = 0;
        _leftWasDeflected = false;
        _rightWasDeflected = false;
    }

    public void Toggle(ScreenRect monitorBounds, ControllerProfile profile, ScreenPoint? cursorPosition = null)
    {
        if (IsOpen) Close();
        else Open(monitorBounds, profile, cursorPosition);
    }

    public void ResetCursors(ControllerProfile profile)
    {
        bool split = IsSplitMode(profile);
        LeftCursor = split ? new KeyCoord(2, 1) : new KeyCoord(4, 1);
        RightCursor = new KeyCoord(7, 1);
    }

    public void CycleLayer()
    {
        Layer = Layer switch
        {
            KeyboardLayer.Lower => KeyboardLayer.Upper,
            KeyboardLayer.Upper => KeyboardLayer.Symbols,
            _ => KeyboardLayer.Lower
        };
    }

    public void TypeKeyAt(KeyCoord coord, IKeyboardOutput keyboard)
    {
        var key = KeyboardLayout.GetKey(Layer, coord.Col, coord.Row);
        if (key.Meta == KeyboardMetaAction.CycleLayer)
        {
            CycleLayer();
        }
        else if (key.Meta == KeyboardMetaAction.CloseKeyboard)
        {
            Close();
        }
        else if (key.Special.HasValue)
        {
            keyboard.SendSpecialKey(key.Special.Value);
        }
        else if (!string.IsNullOrEmpty(key.Text))
        {
            keyboard.SendText(key.Text);
        }
    }

    public KeyboardOverlayState Update(
        Vector2D primaryLinear,
        Vector2D secondaryLinear,
        KeyboardFrameButtons buttons,
        ControllerProfile profile,
        IKeyboardOutput keyboard,
        double deltaSeconds)
    {
        if (!IsOpen)
            return GetState(profile);

        if (buttons.CloseJustPressed)
        {
            Close();
            return GetState(profile);
        }

        if (buttons.CycleLayerJustPressed)
            CycleLayer();

        bool split = IsSplitMode(profile);

        if (!split)
        {
            ActiveSide = KeyboardSide.Left;
            if (profile.KeyboardAimMode == KeyboardAimMode.DirectPositional)
            {
                LeftCursor = MapDirect(primaryLinear, 0, KeyboardLayout.TotalCols - 1);
            }
            else
            {
                LeftCursor = StepCursor(LeftCursor, primaryLinear, 0, KeyboardLayout.TotalCols - 1,
                    ref _leftWasDeflected, ref _leftStepCooldown, deltaSeconds);
            }
        }
        else
        {
            bool leftDeflected = primaryLinear.Length >= ActiveStickThreshold;
            bool rightDeflected = secondaryLinear.Length >= ActiveStickThreshold;

            if (leftDeflected && !rightDeflected)
                ActiveSide = KeyboardSide.Left;
            else if (rightDeflected && !leftDeflected)
                ActiveSide = KeyboardSide.Right;
            else if (rightDeflected && !_rightWasDeflected)
                ActiveSide = KeyboardSide.Right;
            else if (leftDeflected && !_leftWasDeflected)
                ActiveSide = KeyboardSide.Left;

            if (profile.KeyboardAimMode == KeyboardAimMode.DirectPositional)
            {
                LeftCursor = MapDirect(primaryLinear, 0, KeyboardLayout.HalfCols - 1);
                RightCursor = MapDirect(secondaryLinear, KeyboardLayout.HalfCols, KeyboardLayout.TotalCols - 1);
                _leftWasDeflected = leftDeflected;
                _rightWasDeflected = rightDeflected;
            }
            else
            {
                LeftCursor = StepCursor(LeftCursor, primaryLinear, 0, KeyboardLayout.HalfCols - 1,
                    ref _leftWasDeflected, ref _leftStepCooldown, deltaSeconds);
                RightCursor = StepCursor(RightCursor, secondaryLinear, KeyboardLayout.HalfCols, KeyboardLayout.TotalCols - 1,
                    ref _rightWasDeflected, ref _rightStepCooldown, deltaSeconds);
            }
        }

        // Confirm / Type logic
        if (split && profile.KeyboardConfirmMode == KeyboardConfirmMode.TwoThumbSplit)
        {
            // Left-hand click (RightClick / LB) types Left Half; Right-hand click (LeftClick / RB) types Right Half
            if (buttons.RightClickJustPressed)
            {
                ActiveSide = KeyboardSide.Left;
                TypeKeyAt(LeftCursor, keyboard);
            }
            if (buttons.LeftClickJustPressed)
            {
                ActiveSide = KeyboardSide.Right;
                TypeKeyAt(RightCursor, keyboard);
            }
        }
        else
        {
            // Active-Stick-Wins (or Single-Stick): existing LeftClick types the active highlighted key!
            if (buttons.LeftClickJustPressed)
            {
                var target = (split && ActiveSide == KeyboardSide.Right) ? RightCursor : LeftCursor;
                TypeKeyAt(target, keyboard);
            }
            if (buttons.RightClickJustPressed)
            {
                keyboard.SendSpecialKey(SpecialKey.Backspace);
            }
        }

        // Ergonomic utility shortcuts
        if (buttons.BackspaceJustPressed)
            keyboard.SendSpecialKey(SpecialKey.Backspace);
        if (buttons.SpaceJustPressed)
            keyboard.SendSpecialKey(SpecialKey.Space);
        if (buttons.EnterJustPressed)
            keyboard.SendSpecialKey(SpecialKey.Enter);

        return GetState(profile);
    }

    public KeyboardOverlayState GetState(ControllerProfile profile) => new(
        IsOpen,
        IsSplitMode(profile),
        Layer,
        profile.KeyboardAimMode,
        profile.KeyboardConfirmMode,
        ActiveSide,
        LeftCursor,
        RightCursor,
        MonitorBounds,
        DockAtTop);

    private static bool IsSplitMode(ControllerProfile profile) =>
        profile.KeyboardSplitDualStick && profile.SecondaryStick.Enabled;

    private static KeyCoord MapDirect(Vector2D stick, int minCol, int maxCol)
    {
        int spanCols = maxCol - minCol;
        double centerCol = minCol + spanCols / 2.0;

        // Slight outer boost (1.15x) makes corners easy to reach on circular thumbstick gates.
        int col = (int)Math.Round(centerCol + stick.X * (spanCols / 2.0) * 1.15);

        // Rest (Y=0) sits on Home Row (row 1); push up -> row 0; mid-down -> row 2; full-down -> row 3 (utility bar).
        int row = stick.Y switch
        {
            < -0.35 => 0,
            < 0.30 => 1,
            < 0.72 => 2,
            _ => 3
        };

        return new KeyCoord(
            Math.Clamp(col, minCol, maxCol),
            Math.Clamp(row, 0, KeyboardLayout.Rows - 1));
    }

    private static KeyCoord StepCursor(
        KeyCoord current,
        Vector2D stick,
        int minCol,
        int maxCol,
        ref bool wasDeflected,
        ref double cooldown,
        double dt)
    {
        int dx = Math.Abs(stick.X) >= StepThreshold ? Math.Sign(stick.X) : 0;
        int dy = Math.Abs(stick.Y) >= StepThreshold ? Math.Sign(stick.Y) : 0;

        if (dx == 0 && dy == 0)
        {
            wasDeflected = false;
            cooldown = 0;
            return current;
        }

        if (!wasDeflected)
        {
            wasDeflected = true;
            cooldown = InitialRepeatDelay;
            return new KeyCoord(
                Math.Clamp(current.Col + dx, minCol, maxCol),
                Math.Clamp(current.Row + dy, 0, KeyboardLayout.Rows - 1));
        }

        cooldown -= dt;
        if (cooldown <= 0)
        {
            cooldown = RepeatInterval;
            return new KeyCoord(
                Math.Clamp(current.Col + dx, minCol, maxCol),
                Math.Clamp(current.Row + dy, 0, KeyboardLayout.Rows - 1));
        }

        return current;
    }
}
