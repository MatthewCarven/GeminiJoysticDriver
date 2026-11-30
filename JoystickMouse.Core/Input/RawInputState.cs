namespace JoystickMouse.Core.Input;

public readonly record struct Vector2D(double X, double Y)
{
    public static readonly Vector2D Zero = new(0, 0);
    public double Length => Math.Sqrt(X * X + Y * Y);
}

public readonly record struct ScreenPoint(int X, int Y);

public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public ScreenPoint Center => new(Left + Width / 2, Top + Height / 2);

    public bool Contains(ScreenPoint p) =>
        p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
}

[Flags]
public enum HatDirection
{
    Centered = 0,
    Up = 1,
    Right = 2,
    Down = 4,
    Left = 8,
    RightUp = Right | Up,
    RightDown = Right | Down,
    LeftUp = Left | Up,
    LeftDown = Left | Down
}

public sealed record ControllerInfo(
    int InstanceId,
    string Name,
    string Guid,
    bool IsGameController,
    int AxisCount,
    int ButtonCount,
    int HatCount);

public sealed class RawControllerSnapshot
{
    public float[] Axes { get; }
    public bool[] Buttons { get; }
    public HatDirection[] Hats { get; }
    public long TimestampMs { get; }

    public RawControllerSnapshot(float[] axes, bool[] buttons, HatDirection[] hats, long timestampMs)
    {
        Axes = axes;
        Buttons = buttons;
        Hats = hats;
        TimestampMs = timestampMs;
    }

    public static RawControllerSnapshot Empty { get; } = new([], [], [], 0);
}

public enum InputSourceKind
{
    Button,
    AxisPositive,
    AxisNegative,
    Hat
}

public sealed class InputBinding
{
    public InputSourceKind Kind { get; set; }
    public int Index { get; set; }
    public float Threshold { get; set; } = 0.5f;
    public HatDirection HatDirection { get; set; } = HatDirection.Centered;

    public bool IsPressed(RawControllerSnapshot snapshot)
    {
        return Kind switch
        {
            InputSourceKind.Button => Index >= 0 && Index < snapshot.Buttons.Length && snapshot.Buttons[Index],
            InputSourceKind.AxisPositive => Index >= 0 && Index < snapshot.Axes.Length && snapshot.Axes[Index] >= Threshold,
            InputSourceKind.AxisNegative => Index >= 0 && Index < snapshot.Axes.Length && snapshot.Axes[Index] <= -Threshold,
            InputSourceKind.Hat => Index >= 0 && Index < snapshot.Hats.Length && snapshot.Hats[Index].HasFlag(HatDirection) && HatDirection != HatDirection.Centered,
            _ => false
        };
    }

    public string DisplayName => Kind switch
    {
        InputSourceKind.Button => $"Button {Index}",
        InputSourceKind.AxisPositive => $"Axis {Index} (+)",
        InputSourceKind.AxisNegative => $"Axis {Index} (-)",
        InputSourceKind.Hat => $"D-Pad {Index} {HatDirection}",
        _ => "Unbound"
    };

    public static InputBinding Button(int index) => new() { Kind = InputSourceKind.Button, Index = index };
    public static InputBinding AxisPos(int index, float threshold = 0.5f) => new() { Kind = InputSourceKind.AxisPositive, Index = index, Threshold = threshold };
    public static InputBinding AxisNeg(int index, float threshold = 0.5f) => new() { Kind = InputSourceKind.AxisNegative, Index = index, Threshold = threshold };
    public static InputBinding Hat(int index, HatDirection dir) => new() { Kind = InputSourceKind.Hat, Index = index, HatDirection = dir };
}
