using System.Text.Json;
using System.Text.Json.Serialization;
using JoystickMouse.Core.Calibration;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Keyboard;

namespace JoystickMouse.Core.Profiles;

public enum ActionId
{
    QuickTarget,
    QuickTargetBack,
    QuickTargetCancel,
    LeftClick,
    RightClick,
    MiddleClick,
    DoubleClick,
    SwitchMonitor,
    ToggleEnabled,
    ToggleKeyboard,

    // On-Screen Keyboard optional shortcut buttons (active only while OSK is open)
    KeyboardEnter,
    KeyboardBackspace,
    KeyboardSpace,
    KeyboardLayer,

    // Mode-shift hold buttons (hold to temporarily override stick mode)
    HoldPrimaryFineAim,
    HoldRightStickScroll,
    HoldRightStickFineAim,
    HoldRightStickRadial
}

public enum RightStickMode
{
    Disabled,
    Scroll,
    FineCursor,
    RadialShortcuts
}

public enum QuickTargetRightStickMode
{
    MicroNudge,
    DualStick81Zone,
    Disabled
}

public enum QuickTargetTriggerMode
{
    TapToDrill,
    FlickAndRelease
}

public sealed class ControllerProfile
{
    public string DeviceGuid { get; set; } = "default";
    public string DeviceName { get; set; } = "Default Controller";

    public StickCalibration PrimaryStick { get; set; } = new()
    {
        Enabled = true,
        X = new AxisCalibration { AxisIndex = 0 },
        Y = new AxisCalibration { AxisIndex = 1 }
    };

    public StickCalibration SecondaryStick { get; set; } = new()
    {
        Enabled = true,
        X = new AxisCalibration { AxisIndex = 2 },
        Y = new AxisCalibration { AxisIndex = 3 }
    };

    public Dictionary<ActionId, InputBinding?> Bindings { get; set; } = new();

    // Right Stick & Mode-Shift Defaults
    public RightStickMode DefaultRightStickMode { get; set; } = RightStickMode.Scroll;
    public QuickTargetRightStickMode TargetRightStickMode { get; set; } = QuickTargetRightStickMode.MicroNudge;
    public QuickTargetTriggerMode TargetTriggerMode { get; set; } = QuickTargetTriggerMode.TapToDrill;

    // Quick Target tuning
    public int MaxTargetDepth { get; set; } = 3;
    public float TargetSectorThreshold { get; set; } = 0.35f;
    public float MicroNudgeRadiusFactor { get; set; } = 0.5f;
    public bool AutoExitTargetOnClick { get; set; } = true;
    public bool ShowGridOverlay { get; set; } = true;

    // Speed & Feel
    public float CursorSpeedPxPerSec { get; set; } = 1150f;
    public float FineCursorSpeedPxPerSec { get; set; } = 260f;
    public float ScrollSpeedNotchesPerSec { get; set; } = 18f;
    public bool InvertScrollY { get; set; } = false;

    // On-Screen Keyboard settings
    public KeyboardAimMode KeyboardAimMode { get; set; } = KeyboardAimMode.DirectPositional;
    public KeyboardConfirmMode KeyboardConfirmMode { get; set; } = KeyboardConfirmMode.ActiveStickWins;
    public bool KeyboardSplitDualStick { get; set; } = true;

    public InputBinding? GetBinding(ActionId action) =>
        Bindings.TryGetValue(action, out var b) ? b : null;

    public void SetBinding(ActionId action, InputBinding? binding) =>
        Bindings[action] = binding;

    /// <summary>
    /// Sensible defaults for standard SDL2 GameController layout (Xbox / PlayStation).
    /// SDL2 GameController buttons: 0=A/Cross, 1=B/Circle, 2=X/Square, 3=Y/Triangle,
    /// 4=Back/Share, 6=Start/Options, 7=L3, 8=R3, 9=LB/L1, 10=RB/R1.
    /// Axes: 0=LX, 1=LY, 2=RX, 3=RY, 4=LT, 5=RT.
    /// </summary>
    public static ControllerProfile CreateDefaultForGameController(string guid, string name)
    {
        var profile = new ControllerProfile
        {
            DeviceGuid = guid,
            DeviceName = name,
            PrimaryStick = new StickCalibration
            {
                Enabled = true,
                X = new AxisCalibration { AxisIndex = 0 },
                Y = new AxisCalibration { AxisIndex = 1 },
                Deadzone = 0.14f,
                ResponseExponent = 2.0f
            },
            SecondaryStick = new StickCalibration
            {
                Enabled = true,
                X = new AxisCalibration { AxisIndex = 2 },
                Y = new AxisCalibration { AxisIndex = 3 },
                Deadzone = 0.16f,
                ResponseExponent = 1.8f
            },
            DefaultRightStickMode = RightStickMode.Scroll,
            TargetRightStickMode = QuickTargetRightStickMode.MicroNudge,
            TargetTriggerMode = QuickTargetTriggerMode.TapToDrill
        };

        profile.Bindings[ActionId.QuickTarget] = InputBinding.Button(7);         // L3 (Left Stick Click)
        profile.Bindings[ActionId.QuickTargetBack] = InputBinding.Button(1);     // B / Circle
        profile.Bindings[ActionId.QuickTargetCancel] = InputBinding.Button(2);   // X / Square
        profile.Bindings[ActionId.LeftClick] = InputBinding.Button(10);          // RB / R1
        profile.Bindings[ActionId.RightClick] = InputBinding.Button(9);          // LB / L1
        profile.Bindings[ActionId.MiddleClick] = InputBinding.Button(8);         // R3 (Right Stick Click)
        profile.Bindings[ActionId.DoubleClick] = InputBinding.Button(0);         // A / Cross
        profile.Bindings[ActionId.SwitchMonitor] = InputBinding.Button(3);       // Y / Triangle
        profile.Bindings[ActionId.ToggleEnabled] = InputBinding.Button(6);       // Start / Options
        profile.Bindings[ActionId.ToggleKeyboard] = InputBinding.Button(4);      // Back / Share / Select
        profile.Bindings[ActionId.KeyboardEnter] = InputBinding.Button(0);       // A / Cross (while OSK open)
        profile.Bindings[ActionId.KeyboardBackspace] = InputBinding.Button(2);   // X / Square (while OSK open)
        profile.Bindings[ActionId.KeyboardSpace] = InputBinding.Button(3);       // Y / Triangle (while OSK open)
        profile.Bindings[ActionId.KeyboardLayer] = InputBinding.Button(7);       // L3 (while OSK open)
        profile.Bindings[ActionId.HoldPrimaryFineAim] = InputBinding.AxisPos(4, 0.4f); // LT / L2
        profile.Bindings[ActionId.HoldRightStickFineAim] = InputBinding.AxisPos(5, 0.4f); // RT / R2
        profile.Bindings[ActionId.HoldRightStickScroll] = null;
        profile.Bindings[ActionId.HoldRightStickRadial] = null;

        return profile;
    }

    public static ControllerProfile CreateDefaultForGenericJoystick(string guid, string name, int axisCount)
    {
        var profile = new ControllerProfile
        {
            DeviceGuid = guid,
            DeviceName = name,
            PrimaryStick = new StickCalibration
            {
                Enabled = axisCount >= 2,
                X = new AxisCalibration { AxisIndex = 0 },
                Y = new AxisCalibration { AxisIndex = 1 },
                Deadzone = 0.15f,
                ResponseExponent = 2.0f
            },
            SecondaryStick = new StickCalibration
            {
                Enabled = axisCount >= 4,
                X = new AxisCalibration { AxisIndex = 2 },
                Y = new AxisCalibration { AxisIndex = 3 },
                Deadzone = 0.16f,
                ResponseExponent = 1.8f
            },
            DefaultRightStickMode = RightStickMode.Scroll,
            TargetRightStickMode = QuickTargetRightStickMode.MicroNudge,
            TargetTriggerMode = QuickTargetTriggerMode.TapToDrill
        };

        profile.Bindings[ActionId.LeftClick] = InputBinding.Button(0);
        profile.Bindings[ActionId.RightClick] = InputBinding.Button(1);
        profile.Bindings[ActionId.QuickTarget] = InputBinding.Button(2);
        profile.Bindings[ActionId.QuickTargetBack] = InputBinding.Button(3);
        profile.Bindings[ActionId.QuickTargetCancel] = InputBinding.Button(4);
        profile.Bindings[ActionId.MiddleClick] = InputBinding.Button(5);
        profile.Bindings[ActionId.ToggleKeyboard] = InputBinding.Button(6);

        return profile;
    }
}

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _directory;

    public ProfileStore(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "JoystickMouse",
            "profiles");
    }

    public ControllerProfile LoadOrCreate(ControllerInfo info)
    {
        string path = GetProfilePath(info.Guid);
        if (File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<ControllerProfile>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.DeviceGuid = info.Guid;
                    loaded.DeviceName = info.Name;
                    return loaded;
                }
            }
            catch
            {
                // Fall back to fresh default profile if file is corrupt.
            }
        }

        return info.IsGameController
            ? ControllerProfile.CreateDefaultForGameController(info.Guid, info.Name)
            : ControllerProfile.CreateDefaultForGenericJoystick(info.Guid, info.Name, info.AxisCount);
    }

    public void Save(ControllerProfile profile)
    {
        Directory.CreateDirectory(_directory);
        string path = GetProfilePath(profile.DeviceGuid);
        string json = JsonSerializer.Serialize(profile, JsonOptions);
        File.WriteAllText(path, json);
    }

    private string GetProfilePath(string guid)
    {
        string safe = string.Concat(guid.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
        return Path.Combine(_directory, $"{safe}.json");
    }
}
