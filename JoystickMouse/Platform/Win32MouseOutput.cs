using System.Runtime.InteropServices;
using System.Windows.Forms;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Output;

namespace JoystickMouse.Platform;

public sealed class Win32MouseOutput : IMouseOutput
{
    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x01000;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public ScreenPoint GetCursorPosition()
    {
        return GetCursorPos(out var pt) ? new ScreenPoint(pt.X, pt.Y) : new ScreenPoint(0, 0);
    }

    public void SetCursorPosition(int x, int y) => SetCursorPos(x, y);

    public void MoveRelative(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        SendMouse(dx, dy, 0, MOUSEEVENTF_MOVE);
    }

    public void ButtonDown(MouseButtonKind button)
    {
        uint flag = button switch
        {
            MouseButtonKind.Left => MOUSEEVENTF_LEFTDOWN,
            MouseButtonKind.Right => MOUSEEVENTF_RIGHTDOWN,
            MouseButtonKind.Middle => MOUSEEVENTF_MIDDLEDOWN,
            _ => 0
        };
        if (flag != 0) SendMouse(0, 0, 0, flag);
    }

    public void ButtonUp(MouseButtonKind button)
    {
        uint flag = button switch
        {
            MouseButtonKind.Left => MOUSEEVENTF_LEFTUP,
            MouseButtonKind.Right => MOUSEEVENTF_RIGHTUP,
            MouseButtonKind.Middle => MOUSEEVENTF_MIDDLEUP,
            _ => 0
        };
        if (flag != 0) SendMouse(0, 0, 0, flag);
    }

    public void DoubleClickLeft()
    {
        var inputs = new INPUT[]
        {
            MakeMouse(0, 0, 0, MOUSEEVENTF_LEFTDOWN),
            MakeMouse(0, 0, 0, MOUSEEVENTF_LEFTUP),
            MakeMouse(0, 0, 0, MOUSEEVENTF_LEFTDOWN),
            MakeMouse(0, 0, 0, MOUSEEVENTF_LEFTUP)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public void ScrollVertical(int wheelDelta)
    {
        if (wheelDelta == 0) return;
        SendMouse(0, 0, unchecked((uint)wheelDelta), MOUSEEVENTF_WHEEL);
    }

    public void ScrollHorizontal(int wheelDelta)
    {
        if (wheelDelta == 0) return;
        SendMouse(0, 0, unchecked((uint)wheelDelta), MOUSEEVENTF_HWHEEL);
    }

    private static void SendMouse(int dx, int dy, uint mouseData, uint flags)
    {
        var inputs = new[] { MakeMouse(dx, dy, mouseData, flags) };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT MakeMouse(int dx, int dy, uint mouseData, uint flags) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = dx,
                dy = dy,
                mouseData = mouseData,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = 0
            }
        }
    };
}

public sealed class WindowsMonitorProvider : IMonitorProvider
{
    public IReadOnlyList<ScreenRect> GetMonitors()
    {
        return Screen.AllScreens
            .Select(s => new ScreenRect(s.Bounds.Left, s.Bounds.Top, s.Bounds.Width, s.Bounds.Height))
            .ToList();
    }

    public ScreenRect GetMonitorContaining(ScreenPoint point)
    {
        var screen = Screen.FromPoint(new System.Drawing.Point(point.X, point.Y));
        return new ScreenRect(screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Width, screen.Bounds.Height);
    }

    public ScreenRect GetNextMonitor(ScreenRect current)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0) return current;

        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i] == current)
                return monitors[(i + 1) % monitors.Count];
        }
        return monitors[0];
    }
}
