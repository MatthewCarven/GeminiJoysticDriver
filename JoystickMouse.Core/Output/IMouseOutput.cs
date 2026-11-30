using JoystickMouse.Core.Input;

namespace JoystickMouse.Core.Output;

public enum MouseButtonKind
{
    Left,
    Right,
    Middle
}

public interface IMouseOutput
{
    ScreenPoint GetCursorPosition();
    void SetCursorPosition(int x, int y);
    void MoveRelative(int dx, int dy);
    void ButtonDown(MouseButtonKind button);
    void ButtonUp(MouseButtonKind button);
    void DoubleClickLeft();
    void ScrollVertical(int wheelDelta);
    void ScrollHorizontal(int wheelDelta);
}

public interface IMonitorProvider
{
    IReadOnlyList<ScreenRect> GetMonitors();
    ScreenRect GetMonitorContaining(ScreenPoint point);
    ScreenRect GetNextMonitor(ScreenRect current);
}
