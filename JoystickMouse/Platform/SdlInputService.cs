using System.Diagnostics;
using JoystickMouse.Core.Input;
using SDL2;

namespace JoystickMouse.Platform;

/// <summary>
/// Unified SDL2 input service supporting Xbox (XInput), PlayStation (DualShock/DualSense via HIDAPI),
/// Switch Pro, and generic DirectInput/HID USB joysticks — including background polling when unfocused.
/// </summary>
public sealed class SdlInputService : IDisposable
{
    private bool _initialized;
    private nint _gameController;
    private nint _joystick;
    private int _activeInstanceId = -1;
    private bool _activeIsGameController;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public ControllerInfo? ActiveController { get; private set; }
    public event Action? DevicesChanged;

    public bool Initialize(out string? error)
    {
        error = null;
        try
        {
            // Critical: allow polling joysticks even when this WPF window is unfocused or in the tray.
            SDL.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            SDL.SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS4", "1");
            SDL.SDL_SetHint("SDL_JOYSTICK_HIDAPI_PS5", "1");

            if (SDL.SDL_Init(SDL.SDL_INIT_JOYSTICK | SDL.SDL_INIT_GAMECONTROLLER) < 0)
            {
                error = $"SDL_Init failed: {SDL.SDL_GetError()}";
                return false;
            }

            _initialized = true;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public IReadOnlyList<ControllerInfo> GetConnectedControllers()
    {
        var list = new List<ControllerInfo>();
        if (!_initialized) return list;

        SDL.SDL_JoystickUpdate();
        int count = SDL.SDL_NumJoysticks();

        for (int i = 0; i < count; i++)
        {
            bool isGc = SDL.SDL_IsGameController(i) == SDL.SDL_bool.SDL_TRUE;
            string name = (isGc ? SDL.SDL_GameControllerNameForIndex(i) : SDL.SDL_JoystickNameForIndex(i))
                          ?? $"USB Joystick #{i + 1}";

            var guidStruct = SDL.SDL_JoystickGetDeviceGUID(i);
            var guidBytes = new byte[64];
            SDL.SDL_JoystickGetGUIDString(guidStruct, guidBytes, guidBytes.Length);
            int nul = Array.IndexOf(guidBytes, (byte)0);
            string guid = System.Text.Encoding.ASCII.GetString(guidBytes, 0, nul >= 0 ? nul : guidBytes.Length);

            int instanceId = SDL.SDL_JoystickGetDeviceInstanceID(i);

            // Standard GameController exposes 6 normalized axes & 15 buttons; generic joystick exposes raw counts.
            int axes = isGc ? 6 : 6;
            int buttons = isGc ? 15 : 16;
            int hats = isGc ? 1 : 1;

            list.Add(new ControllerInfo(instanceId, name, guid, isGc, axes, buttons, hats));
        }

        return list;
    }

    public bool SelectController(int deviceIndex, bool forceRaw = false)
    {
        if (!_initialized) return false;

        CloseActive();

        int count = SDL.SDL_NumJoysticks();
        if (deviceIndex < 0 || deviceIndex >= count) return false;

        bool isGc = !forceRaw && SDL.SDL_IsGameController(deviceIndex) == SDL.SDL_bool.SDL_TRUE;
        if (isGc)
        {
            _gameController = SDL.SDL_GameControllerOpen(deviceIndex);
            if (_gameController == 0) return false;
            _joystick = SDL.SDL_GameControllerGetJoystick(_gameController);
            _activeIsGameController = true;
        }
        else
        {
            _joystick = SDL.SDL_JoystickOpen(deviceIndex);
            if (_joystick == 0) return false;
            _activeIsGameController = false;
        }

        _activeInstanceId = SDL.SDL_JoystickInstanceID(_joystick);
        string name = (_activeIsGameController
            ? SDL.SDL_GameControllerName(_gameController)
            : SDL.SDL_JoystickName(_joystick)) ?? $"USB Joystick #{deviceIndex + 1}";

        var guidStruct = SDL.SDL_JoystickGetGUID(_joystick);
        var guidBytes = new byte[64];
        SDL.SDL_JoystickGetGUIDString(guidStruct, guidBytes, guidBytes.Length);
        int nul = Array.IndexOf(guidBytes, (byte)0);
        string guid = System.Text.Encoding.ASCII.GetString(guidBytes, 0, nul >= 0 ? nul : guidBytes.Length);

        int axes = _activeIsGameController ? 6 : Math.Max(0, SDL.SDL_JoystickNumAxes(_joystick));
        int buttons = _activeIsGameController ? 15 : Math.Max(0, SDL.SDL_JoystickNumButtons(_joystick));
        int hats = _activeIsGameController ? 1 : Math.Max(0, SDL.SDL_JoystickNumHats(_joystick));

        ActiveController = new ControllerInfo(_activeInstanceId, name, guid, _activeIsGameController, axes, buttons, hats);
        return true;
    }

    public bool SelectByInstanceId(int instanceId)
    {
        if (!_initialized) return false;
        int count = SDL.SDL_NumJoysticks();
        for (int i = 0; i < count; i++)
        {
            if (SDL.SDL_JoystickGetDeviceInstanceID(i) == instanceId)
                return SelectController(i);
        }
        return false;
    }

    public RawControllerSnapshot Poll()
    {
        if (!_initialized) return RawControllerSnapshot.Empty;

        bool deviceEvent = false;
        while (SDL.SDL_PollEvent(out var ev) != 0)
        {
            if (ev.type is SDL.SDL_EventType.SDL_JOYDEVICEADDED or SDL.SDL_EventType.SDL_JOYDEVICEREMOVED)
            {
                deviceEvent = true;
                if (ev.type == SDL.SDL_EventType.SDL_JOYDEVICEREMOVED && ev.jdevice.which == _activeInstanceId)
                {
                    CloseActive();
                }
            }
        }

        if (deviceEvent)
            DevicesChanged?.Invoke();

        if (_joystick == 0)
            return RawControllerSnapshot.Empty;

        SDL.SDL_JoystickUpdate();
        if (_activeIsGameController)
        {
            SDL.SDL_GameControllerUpdate();
            return PollGameController();
        }

        return PollRawJoystick();
    }

    private RawControllerSnapshot PollGameController()
    {
        // Standard normalized order: 0=LX, 1=LY, 2=RX, 3=RY, 4=LT, 5=RT
        var axes = new float[6];
        axes[0] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_LEFTX));
        axes[1] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_LEFTY));
        axes[2] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_RIGHTX));
        axes[3] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_RIGHTY));
        axes[4] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_TRIGGERLEFT));
        axes[5] = NormalizeAxis(SDL.SDL_GameControllerGetAxis(_gameController, SDL.SDL_GameControllerAxis.SDL_CONTROLLER_AXIS_TRIGGERRIGHT));

        // Standard SDL_GameControllerButton indices 0..14
        var buttons = new bool[15];
        for (int i = 0; i < 15; i++)
        {
            buttons[i] = SDL.SDL_GameControllerGetButton(_gameController, (SDL.SDL_GameControllerButton)i) == 1;
        }

        // Synthesize D-Pad hat from GameController DPAD buttons so Hat bindings work identically.
        HatDirection dpad = HatDirection.Centered;
        if (buttons[(int)SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_UP]) dpad |= HatDirection.Up;
        if (buttons[(int)SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_DOWN]) dpad |= HatDirection.Down;
        if (buttons[(int)SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_LEFT]) dpad |= HatDirection.Left;
        if (buttons[(int)SDL.SDL_GameControllerButton.SDL_CONTROLLER_BUTTON_DPAD_RIGHT]) dpad |= HatDirection.Right;

        return new RawControllerSnapshot(axes, buttons, [dpad], _clock.ElapsedMilliseconds);
    }

    private RawControllerSnapshot PollRawJoystick()
    {
        int numAxes = Math.Max(0, SDL.SDL_JoystickNumAxes(_joystick));
        int numButtons = Math.Max(0, SDL.SDL_JoystickNumButtons(_joystick));
        int numHats = Math.Max(0, SDL.SDL_JoystickNumHats(_joystick));

        var axes = new float[numAxes];
        for (int i = 0; i < numAxes; i++)
            axes[i] = NormalizeAxis(SDL.SDL_JoystickGetAxis(_joystick, i));

        var buttons = new bool[numButtons];
        for (int i = 0; i < numButtons; i++)
            buttons[i] = SDL.SDL_JoystickGetButton(_joystick, i) == 1;

        var hats = new HatDirection[numHats];
        for (int i = 0; i < numHats; i++)
        {
            byte h = SDL.SDL_JoystickGetHat(_joystick, i);
            HatDirection dir = HatDirection.Centered;
            if ((h & SDL.SDL_HAT_UP) != 0) dir |= HatDirection.Up;
            if ((h & SDL.SDL_HAT_RIGHT) != 0) dir |= HatDirection.Right;
            if ((h & SDL.SDL_HAT_DOWN) != 0) dir |= HatDirection.Down;
            if ((h & SDL.SDL_HAT_LEFT) != 0) dir |= HatDirection.Left;
            hats[i] = dir;
        }

        return new RawControllerSnapshot(axes, buttons, hats, _clock.ElapsedMilliseconds);
    }

    private static float NormalizeAxis(short raw) =>
        raw < 0 ? raw / 32768f : raw / 32767f;

    public void CloseActive()
    {
        if (_gameController != 0)
        {
            SDL.SDL_GameControllerClose(_gameController);
            _gameController = 0;
            _joystick = 0;
        }
        else if (_joystick != 0)
        {
            SDL.SDL_JoystickClose(_joystick);
            _joystick = 0;
        }

        _activeInstanceId = -1;
        ActiveController = null;
    }

    public void Dispose()
    {
        CloseActive();
        if (_initialized)
        {
            SDL.SDL_Quit();
            _initialized = false;
        }
    }
}
