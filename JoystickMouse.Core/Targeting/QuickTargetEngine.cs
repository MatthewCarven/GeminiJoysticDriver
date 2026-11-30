using JoystickMouse.Core.Input;
using JoystickMouse.Core.Profiles;

namespace JoystickMouse.Core.Targeting;

public readonly record struct GridCell(int Col, int Row)
{
    public static readonly GridCell Center = new(1, 1);
    public bool IsCenter => Col == 1 && Row == 1;
}

public sealed record QuickTargetOverlayState(
    bool IsActive,
    ScreenRect MonitorBounds,
    ScreenRect ActiveRegion,
    ScreenRect HighlightedPrimaryCell,
    ScreenRect? HighlightedSecondaryCell,
    GridCell PrimaryCell,
    GridCell? SecondaryCell,
    ScreenPoint TargetPoint,
    int Depth,
    int MaxDepth,
    QuickTargetRightStickMode RightStickMode);

/// <summary>
/// Recursive 3x3 grid targeting engine ("Central Target Mode").
/// Supports Option A (3x3 Grid + Right-Stick Micro-Nudge) and Option B (Dual-Stick 81-Zone),
/// plus both Tap-to-Drill and Flick-and-Release trigger styles.
/// </summary>
public sealed class QuickTargetEngine
{
    private readonly Stack<ScreenRect> _regionStack = new();
    private ScreenRect _monitorBounds;
    private GridCell? _flickArmedPrimary;
    private GridCell? _flickArmedSecondary;

    public bool IsActive { get; private set; }
    public int CurrentDepth => _regionStack.Count;
    public ScreenRect CurrentRegion => _regionStack.Count > 0 ? _regionStack.Peek() : _monitorBounds;
    public GridCell PrimaryCell { get; private set; } = GridCell.Center;
    public GridCell? SecondaryCell { get; private set; }
    public ScreenPoint TargetPoint { get; private set; }

    public static GridCell StickToGridCell(Vector2D stick, float threshold)
    {
        if (stick.Length < threshold)
            return GridCell.Center;

        // Screen-space Y grows downward: +X=Right(0), +Y=Down(+pi/2), -X=Left(pi), -Y=Up(-pi/2)
        double angle = Math.Atan2(stick.Y, stick.X);
        double shifted = (angle + Math.PI * 2.0 + Math.PI / 8.0) % (Math.PI * 2.0);
        int octant = (int)(shifted / (Math.PI / 4.0)) % 8;

        return octant switch
        {
            0 => new GridCell(2, 1), // E
            1 => new GridCell(2, 2), // SE
            2 => new GridCell(1, 2), // S
            3 => new GridCell(0, 2), // SW
            4 => new GridCell(0, 1), // W
            5 => new GridCell(0, 0), // NW
            6 => new GridCell(1, 0), // N
            7 => new GridCell(2, 0), // NE
            _ => GridCell.Center
        };
    }

    public static ScreenRect GetCellRect(ScreenRect parent, GridCell cell)
    {
        int x0 = parent.Left + (int)Math.Round(parent.Width * cell.Col / 3.0);
        int x1 = parent.Left + (int)Math.Round(parent.Width * (cell.Col + 1) / 3.0);
        int y0 = parent.Top + (int)Math.Round(parent.Height * cell.Row / 3.0);
        int y1 = parent.Top + (int)Math.Round(parent.Height * (cell.Row + 1) / 3.0);
        return new ScreenRect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
    }

    public ScreenPoint Enter(ScreenRect monitorBounds)
    {
        _monitorBounds = monitorBounds;
        _regionStack.Clear();
        _regionStack.Push(monitorBounds);
        IsActive = true;
        PrimaryCell = GridCell.Center;
        SecondaryCell = null;
        _flickArmedPrimary = null;
        _flickArmedSecondary = null;
        TargetPoint = monitorBounds.Center;
        return TargetPoint;
    }

    public void SwitchMonitor(ScreenRect newMonitorBounds)
    {
        if (!IsActive) return;
        Enter(newMonitorBounds);
    }

    public bool StepBack()
    {
        if (!IsActive || _regionStack.Count <= 1)
            return false;

        _regionStack.Pop();
        _flickArmedPrimary = null;
        _flickArmedSecondary = null;
        TargetPoint = CurrentRegion.Center;
        return true;
    }

    public void Exit()
    {
        IsActive = false;
        _regionStack.Clear();
        _flickArmedPrimary = null;
        _flickArmedSecondary = null;
        SecondaryCell = null;
    }

    /// <summary>
    /// Updates target selection and handles Tap-to-Drill or Flick-and-Release commits.
    /// Returns the cursor point to move to if targeting is active, or null if inactive.
    /// </summary>
    public ScreenPoint? Update(
        Vector2D primaryLinear,
        Vector2D secondaryLinear,
        bool triggerHeld,
        bool triggerJustPressed,
        bool triggerJustReleased,
        ControllerProfile profile,
        Func<ScreenRect> getActiveMonitor)
    {
        float threshold = Math.Clamp(profile.TargetSectorThreshold, 0.15f, 0.85f);

        // Activation check
        if (!IsActive)
        {
            if (triggerJustPressed)
            {
                return Enter(getActiveMonitor());
            }
            return null;
        }

        // Compute current cells
        PrimaryCell = StickToGridCell(primaryLinear, threshold);
        ScreenRect primaryRect = GetCellRect(CurrentRegion, PrimaryCell);
        ScreenRect? secondaryRect = null;
        SecondaryCell = null;

        bool useSecondary = profile.SecondaryStick.Enabled;

        if (useSecondary && profile.TargetRightStickMode == QuickTargetRightStickMode.DualStick81Zone)
        {
            var secCell = StickToGridCell(secondaryLinear, threshold);
            SecondaryCell = secCell;
            secondaryRect = GetCellRect(primaryRect, secCell);
            TargetPoint = secondaryRect.Value.Center;
        }
        else if (useSecondary && profile.TargetRightStickMode == QuickTargetRightStickMode.MicroNudge)
        {
            int nudgeX = (int)Math.Round(secondaryLinear.X * primaryRect.Width * profile.MicroNudgeRadiusFactor);
            int nudgeY = (int)Math.Round(secondaryLinear.Y * primaryRect.Height * profile.MicroNudgeRadiusFactor);
            int tx = Math.Clamp(primaryRect.Center.X + nudgeX, _monitorBounds.Left, _monitorBounds.Right - 1);
            int ty = Math.Clamp(primaryRect.Center.Y + nudgeY, _monitorBounds.Top, _monitorBounds.Bottom - 1);
            TargetPoint = new ScreenPoint(tx, ty);
        }
        else
        {
            TargetPoint = primaryRect.Center;
        }

        // Handle commit logic depending on trigger mode
        if (profile.TargetTriggerMode == QuickTargetTriggerMode.TapToDrill)
        {
            if (triggerJustPressed)
            {
                CommitSubdivision(primaryRect, secondaryRect, secondaryLinear.Length >= threshold, profile);
            }
        }
        else // FlickAndRelease
        {
            if (triggerJustReleased)
            {
                Exit();
                return null;
            }

            if (triggerHeld)
            {
                if (!PrimaryCell.IsCenter)
                {
                    _flickArmedPrimary = PrimaryCell;
                    _flickArmedSecondary = SecondaryCell;
                }
                else if (_flickArmedPrimary.HasValue)
                {
                    var armedPrimaryRect = GetCellRect(CurrentRegion, _flickArmedPrimary.Value);
                    ScreenRect? armedSecondaryRect = _flickArmedSecondary.HasValue
                        ? GetCellRect(armedPrimaryRect, _flickArmedSecondary.Value)
                        : null;
                    bool secActive = _flickArmedSecondary.HasValue && !_flickArmedSecondary.Value.IsCenter;

                    _flickArmedPrimary = null;
                    _flickArmedSecondary = null;
                    CommitSubdivision(armedPrimaryRect, armedSecondaryRect, secActive, profile);
                }
            }
        }

        return IsActive ? TargetPoint : null;
    }

    private void CommitSubdivision(
        ScreenRect primaryRect,
        ScreenRect? secondaryRect,
        bool secondaryWasDeflected,
        ControllerProfile profile)
    {
        // In Dual-Stick 81-zone mode, if the user aimed with the right stick too, drill straight into the 9x9 sub-cell.
        ScreenRect nextRegion = (secondaryRect.HasValue && secondaryWasDeflected)
            ? secondaryRect.Value
            : primaryRect;

        int maxDepth = Math.Clamp(profile.MaxTargetDepth, 1, 5);
        if (_regionStack.Count >= maxDepth)
        {
            // Reached final depth: place cursor on target and exit cleanly into normal analog mode.
            TargetPoint = nextRegion.Center;
            Exit();
            return;
        }

        _regionStack.Push(nextRegion);
        TargetPoint = nextRegion.Center;
    }

    public QuickTargetOverlayState GetOverlayState(ControllerProfile profile)
    {
        if (!IsActive)
        {
            return new QuickTargetOverlayState(
                false, _monitorBounds, _monitorBounds, _monitorBounds, null,
                GridCell.Center, null, TargetPoint, 0, profile.MaxTargetDepth, profile.TargetRightStickMode);
        }

        var primaryRect = GetCellRect(CurrentRegion, PrimaryCell);
        ScreenRect? secondaryRect = SecondaryCell.HasValue
            ? GetCellRect(primaryRect, SecondaryCell.Value)
            : null;

        return new QuickTargetOverlayState(
            true,
            _monitorBounds,
            CurrentRegion,
            primaryRect,
            secondaryRect,
            PrimaryCell,
            SecondaryCell,
            TargetPoint,
            CurrentDepth,
            profile.MaxTargetDepth,
            profile.TargetRightStickMode);
    }
}
