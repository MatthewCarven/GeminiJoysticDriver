using JoystickMouse.Core.Input;
using JoystickMouse.Core.Modes;
using JoystickMouse.Core.Output;
using JoystickMouse.Core.Profiles;
using JoystickMouse.Core.Targeting;

namespace JoystickMouse.Core.Engine;

public sealed record EngineStatusSnapshot(
    bool DriverEnabled,
    Vector2D PrimaryStick,
    Vector2D SecondaryStick,
    RightStickMode ActiveRightStickMode,
    bool PrimaryFineAimHeld,
    QuickTargetOverlayState OverlayState);

/// <summary>
/// Core frame-by-frame engine that converts raw controller state into Windows mouse actions,
/// Quick Target 3x3 navigation, and mode-shifted right-stick behaviors.
/// </summary>
public sealed class JoystickMouseEngine
{
    private readonly IMouseOutput _mouse;
    private readonly IMonitorProvider _monitors;
    private readonly RightStickModeManager _rightStickModes = new();
    private readonly QuickTargetEngine _quickTarget = new();

    private readonly Dictionary<ActionId, bool> _prevHeld = new();
    private readonly Dictionary<ActionId, bool> _currHeld = new();

    private double _cursorAccumX;
    private double _cursorAccumY;

    public bool IsEnabled { get; set; } = true;
    public QuickTargetEngine QuickTarget => _quickTarget;
    public RightStickModeManager RightStickModes => _rightStickModes;

    public JoystickMouseEngine(IMouseOutput mouse, IMonitorProvider monitors)
    {
        _mouse = mouse;
        _monitors = monitors;
    }

    public EngineStatusSnapshot Tick(RawControllerSnapshot snapshot, ControllerProfile profile, double deltaSeconds)
    {
        // Clamp dt to avoid huge cursor jumps after sleep/debugger pause.
        deltaSeconds = Math.Clamp(deltaSeconds, 0.0, 0.1);

        // Evaluate all action states
        foreach (ActionId action in Enum.GetValues<ActionId>())
        {
            _prevHeld[action] = _currHeld.TryGetValue(action, out bool prev) && prev;
            var binding = profile.GetBinding(action);
            _currHeld[action] = binding is not null && binding.IsPressed(snapshot);
        }

        // Toggle pause/resume always works
        if (JustPressed(ActionId.ToggleEnabled))
        {
            IsEnabled = !IsEnabled;
            if (!IsEnabled)
            {
                ReleaseAllMouseButtons();
                _quickTarget.Exit();
            }
        }

        var primaryLinear = profile.PrimaryStick.EvaluateLinear(snapshot);
        var primaryCurved = profile.PrimaryStick.EvaluateCurved(snapshot);
        var secondaryLinear = profile.SecondaryStick.EvaluateLinear(snapshot);
        var secondaryCurved = profile.SecondaryStick.EvaluateCurved(snapshot);

        if (!IsEnabled)
        {
            return new EngineStatusSnapshot(
                false, primaryLinear, secondaryLinear, _rightStickModes.ActiveMode, false,
                _quickTarget.GetOverlayState(profile));
        }

        // Handle Quick Target Back / Cancel / Monitor Switch
        if (_quickTarget.IsActive)
        {
            if (JustPressed(ActionId.QuickTargetCancel))
                _quickTarget.Exit();
            else if (JustPressed(ActionId.QuickTargetBack))
                _quickTarget.StepBack();
        }

        if (JustPressed(ActionId.SwitchMonitor))
        {
            var currentPos = _mouse.GetCursorPosition();
            var currMon = _monitors.GetMonitorContaining(currentPos);
            var nextMon = _monitors.GetNextMonitor(currMon);
            _mouse.SetCursorPosition(nextMon.Center.X, nextMon.Center.Y);
            if (_quickTarget.IsActive)
                _quickTarget.SwitchMonitor(nextMon);
        }

        // Quick Target Update
        var targetPoint = _quickTarget.Update(
            primaryLinear,
            secondaryLinear,
            IsHeld(ActionId.QuickTarget),
            JustPressed(ActionId.QuickTarget),
            JustReleased(ActionId.QuickTarget),
            profile,
            () => _monitors.GetMonitorContaining(_mouse.GetCursorPosition()));

        bool primaryFineHeld = IsHeld(ActionId.HoldPrimaryFineAim);

        if (targetPoint.HasValue)
        {
            _mouse.SetCursorPosition(targetPoint.Value.X, targetPoint.Value.Y);
            _cursorAccumX = 0;
            _cursorAccumY = 0;
        }
        else
        {
            // Normal analog mouse mode on Primary Stick
            if (primaryCurved.Length > 0.0001)
            {
                double speed = primaryFineHeld ? profile.FineCursorSpeedPxPerSec : profile.CursorSpeedPxPerSec;
                _cursorAccumX += primaryCurved.X * speed * deltaSeconds;
                _cursorAccumY += primaryCurved.Y * speed * deltaSeconds;

                int dx = (int)Math.Truncate(_cursorAccumX);
                int dy = (int)Math.Truncate(_cursorAccumY);
                if (dx != 0 || dy != 0)
                {
                    _cursorAccumX -= dx;
                    _cursorAccumY -= dy;
                    _mouse.MoveRelative(dx, dy);
                }
            }

            // Right Stick mode-shifted behavior (Scroll by default, or FineCursor / Radial when shifted)
            if (profile.SecondaryStick.Enabled)
            {
                _rightStickModes.Update(profile, IsHeld, secondaryCurved, secondaryLinear, deltaSeconds, _mouse);
            }
        }

        // Mouse Clicks (supports hold-to-drag!)
        HandleMouseButton(ActionId.LeftClick, MouseButtonKind.Left, profile);
        HandleMouseButton(ActionId.RightClick, MouseButtonKind.Right, profile);
        HandleMouseButton(ActionId.MiddleClick, MouseButtonKind.Middle, profile);

        if (JustPressed(ActionId.DoubleClick))
        {
            _mouse.DoubleClickLeft();
            if (_quickTarget.IsActive && profile.AutoExitTargetOnClick)
                _quickTarget.Exit();
        }

        return new EngineStatusSnapshot(
            true,
            primaryLinear,
            secondaryLinear,
            _rightStickModes.ActiveMode,
            primaryFineHeld,
            _quickTarget.GetOverlayState(profile));
    }

    private void HandleMouseButton(ActionId action, MouseButtonKind button, ControllerProfile profile)
    {
        if (JustPressed(action))
        {
            _mouse.ButtonDown(button);
            if (_quickTarget.IsActive && profile.AutoExitTargetOnClick)
                _quickTarget.Exit();
        }
        else if (JustReleased(action))
        {
            _mouse.ButtonUp(button);
        }
    }

    public void ReleaseAllMouseButtons()
    {
        if (IsHeld(ActionId.LeftClick)) _mouse.ButtonUp(MouseButtonKind.Left);
        if (IsHeld(ActionId.RightClick)) _mouse.ButtonUp(MouseButtonKind.Right);
        if (IsHeld(ActionId.MiddleClick)) _mouse.ButtonUp(MouseButtonKind.Middle);
    }

    private bool IsHeld(ActionId action) => _currHeld.TryGetValue(action, out bool v) && v;
    private bool JustPressed(ActionId action) => IsHeld(action) && !(_prevHeld.TryGetValue(action, out bool p) && p);
    private bool JustReleased(ActionId action) => !IsHeld(action) && (_prevHeld.TryGetValue(action, out bool p) && p);
}
