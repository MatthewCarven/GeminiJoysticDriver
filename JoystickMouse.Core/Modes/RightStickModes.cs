using JoystickMouse.Core.Input;
using JoystickMouse.Core.Output;
using JoystickMouse.Core.Profiles;

namespace JoystickMouse.Core.Modes;

public sealed class StickModeContext
{
    public required Vector2D StickCurved { get; init; }
    public required Vector2D StickLinear { get; init; }
    public required double DeltaSeconds { get; init; }
    public required ControllerProfile Profile { get; init; }
    public required IMouseOutput Mouse { get; init; }
}

/// <summary>
/// Extensible strategy interface for Right Stick modes in normal (non-Quick-Target) operation.
/// Add new modes by implementing this interface and registering them in <see cref="RightStickModeManager"/>.
/// </summary>
public interface IRightStickModeHandler
{
    RightStickMode Mode { get; }
    void Update(StickModeContext context);
    void Reset();
}

public sealed class DisabledRightStickHandler : IRightStickModeHandler
{
    public RightStickMode Mode => RightStickMode.Disabled;
    public void Update(StickModeContext context) { }
    public void Reset() { }
}

public sealed class ScrollRightStickHandler : IRightStickModeHandler
{
    private const double WheelDeltaPerNotch = 120.0;
    private double _accumX;
    private double _accumY;

    public RightStickMode Mode => RightStickMode.Scroll;

    public void Update(StickModeContext context)
    {
        if (context.StickCurved.Length <= 0.0001)
            return;

        double speed = context.Profile.ScrollSpeedNotchesPerSec * WheelDeltaPerNotch;
        // Stick up (negative Y) scrolls UP (positive wheel delta) unless inverted.
        double dirY = context.Profile.InvertScrollY ? 1.0 : -1.0;

        _accumY += context.StickCurved.Y * dirY * speed * context.DeltaSeconds;
        _accumX += context.StickCurved.X * speed * context.DeltaSeconds;

        int sendY = (int)Math.Truncate(_accumY);
        if (sendY != 0)
        {
            _accumY -= sendY;
            context.Mouse.ScrollVertical(sendY);
        }

        int sendX = (int)Math.Truncate(_accumX);
        if (sendX != 0)
        {
            _accumX -= sendX;
            context.Mouse.ScrollHorizontal(sendX);
        }
    }

    public void Reset()
    {
        _accumX = 0;
        _accumY = 0;
    }
}

public sealed class FineCursorRightStickHandler : IRightStickModeHandler
{
    private double _accumX;
    private double _accumY;

    public RightStickMode Mode => RightStickMode.FineCursor;

    public void Update(StickModeContext context)
    {
        if (context.StickCurved.Length <= 0.0001)
            return;

        double speed = context.Profile.FineCursorSpeedPxPerSec;
        _accumX += context.StickCurved.X * speed * context.DeltaSeconds;
        _accumY += context.StickCurved.Y * speed * context.DeltaSeconds;

        int dx = (int)Math.Truncate(_accumX);
        int dy = (int)Math.Truncate(_accumY);

        if (dx != 0 || dy != 0)
        {
            _accumX -= dx;
            _accumY -= dy;
            context.Mouse.MoveRelative(dx, dy);
        }
    }

    public void Reset()
    {
        _accumX = 0;
        _accumY = 0;
    }
}

/// <summary>
/// Placeholder handler for future Radial Shortcuts mode (Copy/Paste/Back/Forward/Alt-Tab etc.).
/// Wired into the mode-shift architecture so it can be bound and extended cleanly.
/// </summary>
public sealed class RadialShortcutsRightStickHandler : IRightStickModeHandler
{
    public RightStickMode Mode => RightStickMode.RadialShortcuts;

    public event Action<int>? SectorTriggered;
    private int _lastSector = -1;

    public void Update(StickModeContext context)
    {
        double mag = context.StickLinear.Length;
        if (mag < 0.65)
        {
            _lastSector = -1;
            return;
        }

        double angle = Math.Atan2(context.StickLinear.Y, context.StickLinear.X); // -pi..pi
        double normalized = (angle + Math.PI * 2.0 + Math.PI / 8.0) % (Math.PI * 2.0);
        int sector = (int)(normalized / (Math.PI / 4.0)) % 8;

        if (sector != _lastSector)
        {
            _lastSector = sector;
            SectorTriggered?.Invoke(sector);
        }
    }

    public void Reset() => _lastSector = -1;
}

/// <summary>
/// Resolves the active Right Stick mode every frame, honoring mode-shift hold buttons
/// over the profile's default mode.
/// </summary>
public sealed class RightStickModeManager
{
    private readonly Dictionary<RightStickMode, IRightStickModeHandler> _handlers = new();
    private RightStickMode _activeMode = RightStickMode.Scroll;

    public RightStickMode ActiveMode => _activeMode;

    public RightStickModeManager()
    {
        Register(new DisabledRightStickHandler());
        Register(new ScrollRightStickHandler());
        Register(new FineCursorRightStickHandler());
        Register(new RadialShortcutsRightStickHandler());
    }

    public void Register(IRightStickModeHandler handler) => _handlers[handler.Mode] = handler;

    public RightStickMode ResolveMode(ControllerProfile profile, Func<ActionId, bool> isActionHeld)
    {
        if (isActionHeld(ActionId.HoldRightStickFineAim))
            return RightStickMode.FineCursor;
        if (isActionHeld(ActionId.HoldRightStickScroll))
            return RightStickMode.Scroll;
        if (isActionHeld(ActionId.HoldRightStickRadial))
            return RightStickMode.RadialShortcuts;

        return profile.DefaultRightStickMode;
    }

    public void Update(
        ControllerProfile profile,
        Func<ActionId, bool> isActionHeld,
        Vector2D rightCurved,
        Vector2D rightLinear,
        double deltaSeconds,
        IMouseOutput mouse)
    {
        var resolved = ResolveMode(profile, isActionHeld);
        if (resolved != _activeMode)
        {
            if (_handlers.TryGetValue(_activeMode, out var prev))
                prev.Reset();
            _activeMode = resolved;
        }

        if (_handlers.TryGetValue(_activeMode, out var handler))
        {
            handler.Update(new StickModeContext
            {
                StickCurved = rightCurved,
                StickLinear = rightLinear,
                DeltaSeconds = deltaSeconds,
                Profile = profile,
                Mouse = mouse
            });
        }
    }

    public void ResetAll()
    {
        foreach (var h in _handlers.Values)
            h.Reset();
    }
}
