namespace JoystickMouse.Core.Output;

public enum SpecialKey
{
    Backspace,
    Enter,
    Space,
    Tab,
    Escape,
    Left,
    Right,
    Up,
    Down
}

public interface IKeyboardOutput
{
    void SendText(string text);
    void SendSpecialKey(SpecialKey key);
}
