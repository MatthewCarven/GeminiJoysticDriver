using JoystickMouse.Core.Calibration;
using JoystickMouse.Core.Input;
using JoystickMouse.Core.Keyboard;
using JoystickMouse.Core.Modes;
using JoystickMouse.Core.Output;
using JoystickMouse.Core.Profiles;
using JoystickMouse.Core.Targeting;
using Xunit;

namespace JoystickMouse.Tests;

public class CoreEngineTests
{
    private static readonly ScreenRect Monitor1080p = new(0, 0, 1920, 1080);

    [Fact]
    public void StickToGridCell_MapsCenterAndAllEightDirections()
    {
        Assert.Equal(new GridCell(1, 1), QuickTargetEngine.StickToGridCell(new Vector2D(0.1, 0.1), 0.35f));
        Assert.Equal(new GridCell(0, 0), QuickTargetEngine.StickToGridCell(new Vector2D(-0.8, -0.8), 0.35f)); // Upper-Left
        Assert.Equal(new GridCell(1, 0), QuickTargetEngine.StickToGridCell(new Vector2D(0.0, -0.9), 0.35f));  // Top
        Assert.Equal(new GridCell(2, 0), QuickTargetEngine.StickToGridCell(new Vector2D(0.8, -0.8), 0.35f));  // Upper-Right
        Assert.Equal(new GridCell(2, 1), QuickTargetEngine.StickToGridCell(new Vector2D(0.9, 0.0), 0.35f));   // Right
        Assert.Equal(new GridCell(2, 2), QuickTargetEngine.StickToGridCell(new Vector2D(0.8, 0.8), 0.35f));   // Lower-Right
        Assert.Equal(new GridCell(1, 2), QuickTargetEngine.StickToGridCell(new Vector2D(0.0, 0.9), 0.35f));   // Bottom
        Assert.Equal(new GridCell(0, 2), QuickTargetEngine.StickToGridCell(new Vector2D(-0.8, 0.8), 0.35f));  // Lower-Left
        Assert.Equal(new GridCell(0, 1), QuickTargetEngine.StickToGridCell(new Vector2D(-0.9, 0.0), 0.35f));  // Left
    }

    [Fact]
    public void QuickTarget_TapToDrill_ThreeLevelsAndUndo()
    {
        var engine = new QuickTargetEngine();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.TargetTriggerMode = QuickTargetTriggerMode.TapToDrill;
        profile.TargetRightStickMode = QuickTargetRightStickMode.MicroNudge;
        profile.MaxTargetDepth = 3;

        // Press QuickTarget -> enters at center of 1920x1080
        var p0 = engine.Update(Vector2D.Zero, Vector2D.Zero, true, true, false, profile, () => Monitor1080p);
        Assert.True(engine.IsActive);
        Assert.Equal(1, engine.CurrentDepth);
        Assert.Equal(new ScreenPoint(960, 540), p0);

        // Push Upper-Left -> cursor previews center of (0..640, 0..360) = (320, 180)
        var p1 = engine.Update(new Vector2D(-0.8, -0.8), Vector2D.Zero, false, false, false, profile, () => Monitor1080p);
        Assert.Equal(new ScreenPoint(320, 180), p1);

        // Tap confirm -> subdivides into Upper-Left (640x360), depth becomes 2
        engine.Update(new Vector2D(-0.8, -0.8), Vector2D.Zero, true, true, false, profile, () => Monitor1080p);
        Assert.Equal(2, engine.CurrentDepth);
        Assert.Equal(new ScreenRect(0, 0, 640, 360), engine.CurrentRegion);

        // StepBack -> returns to depth 1 (full monitor)
        Assert.True(engine.StepBack());
        Assert.Equal(1, engine.CurrentDepth);
        Assert.Equal(Monitor1080p, engine.CurrentRegion);
    }

    [Fact]
    public void QuickTarget_OptionA_MicroNudgeOffsetsInsideCell()
    {
        var engine = new QuickTargetEngine();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.TargetRightStickMode = QuickTargetRightStickMode.MicroNudge;
        profile.MicroNudgeRadiusFactor = 0.5f;

        engine.Enter(Monitor1080p);
        // Primary centered -> cell is (640..1280, 360..720), center = (960, 540), width = 640
        // Secondary pushed half right (+0.5, 0) -> offset = +0.5 * 640 * 0.5 = +160px -> (1120, 540)
        var pt = engine.Update(Vector2D.Zero, new Vector2D(0.5, 0.0), false, false, false, profile, () => Monitor1080p);
        Assert.Equal(new ScreenPoint(1120, 540), pt);
    }

    [Fact]
    public void QuickTarget_OptionB_DualStick81ZoneDrillsStraightToSubCell()
    {
        var engine = new QuickTargetEngine();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.TargetRightStickMode = QuickTargetRightStickMode.DualStick81Zone;
        profile.TargetTriggerMode = QuickTargetTriggerMode.TapToDrill;

        engine.Enter(Monitor1080p);
        // Primary Upper-Left (0..640, 0..360), Secondary Lower-Right inside it (~427..640, 240..360)
        var pt = engine.Update(new Vector2D(-0.8, -0.8), new Vector2D(0.8, 0.8), false, false, false, profile, () => Monitor1080p);
        Assert.NotNull(pt);
        Assert.InRange(pt!.Value.X, 530, 536);
        Assert.InRange(pt!.Value.Y, 298, 302);

        // Confirm drills straight into the 213x120 sub-cell in one tap!
        engine.Update(new Vector2D(-0.8, -0.8), new Vector2D(0.8, 0.8), true, true, false, profile, () => Monitor1080p);
        Assert.InRange(engine.CurrentRegion.Width, 212, 214);
        Assert.InRange(engine.CurrentRegion.Height, 119, 121);
    }

    [Fact]
    public void RightStickModeManager_ModeShiftOverridesDefault()
    {
        var manager = new RightStickModeManager();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.DefaultRightStickMode = RightStickMode.Scroll;

        Assert.Equal(RightStickMode.Scroll, manager.ResolveMode(profile, _ => false));
        Assert.Equal(RightStickMode.FineCursor, manager.ResolveMode(profile, a => a == ActionId.HoldRightStickFineAim));
        Assert.Equal(RightStickMode.RadialShortcuts, manager.ResolveMode(profile, a => a == ActionId.HoldRightStickRadial));
    }

    [Fact]
    public void StickCalibrationSession_DetectsAxesAndNormalizes()
    {
        var session = new StickCalibrationSession();
        session.Start(4);

        // Rest center with slight drift on axis 2 & 3
        session.FeedSample(new RawControllerSnapshot([0f, 0f, 0.08f, -0.05f], [], [], 0));
        session.AdvanceToRangeSampling();

        // Rotate stick on axes 2 and 3
        session.FeedSample(new RawControllerSnapshot([0f, 0f, -0.92f, -0.95f], [], [], 10));
        session.FeedSample(new RawControllerSnapshot([0f, 0f, 0.96f, 0.90f], [], [], 20));

        var stick = new StickCalibration();
        Assert.True(session.TryComplete(stick));
        Assert.Equal(2, stick.X.AxisIndex);
        Assert.Equal(3, stick.Y.AxisIndex);

        // Resting sample should evaluate to zero after center offset + deadzone
        var rest = stick.EvaluateLinear(new RawControllerSnapshot([0f, 0f, 0.08f, -0.05f], [], [], 30));
        Assert.Equal(Vector2D.Zero, rest);
    }

    private sealed class FakeKeyboardOutput : IKeyboardOutput
    {
        public List<string> Typed { get; } = [];
        public List<SpecialKey> Specials { get; } = [];
        public void SendText(string text) => Typed.Add(text);
        public void SendSpecialKey(SpecialKey key) => Specials.Add(key);
    }

    [Fact]
    public void OnScreenKeyboard_DualStickDirectPositional_SwitchesHalvesAndTypesOnLeftClick()
    {
        var osk = new OnScreenKeyboardEngine();
        var kb = new FakeKeyboardOutput();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.KeyboardSplitDualStick = true;
        profile.KeyboardAimMode = KeyboardAimMode.DirectPositional;
        profile.KeyboardConfirmMode = KeyboardConfirmMode.ActiveStickWins;

        osk.Open(Monitor1080p, profile);
        Assert.True(osk.IsOpen);
        Assert.Equal(new KeyCoord(2, 1), osk.LeftCursor);  // 'd'
        Assert.Equal(new KeyCoord(7, 1), osk.RightCursor); // 'j'

        // Push Left Stick upper-left -> 'q' (0, 0), LeftClick types 'q'
        osk.Update(new Vector2D(-0.9, -0.9), Vector2D.Zero,
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal(KeyboardSide.Left, osk.ActiveSide);
        Assert.Equal(["q"], kb.Typed);

        // Now move Right Stick upper-right -> 'p' (9, 0), ActiveSide switches to Right, LeftClick types 'p'
        osk.Update(Vector2D.Zero, new Vector2D(0.9, -0.9),
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal(KeyboardSide.Right, osk.ActiveSide);
        Assert.Equal(["q", "p"], kb.Typed);
    }

    [Fact]
    public void OnScreenKeyboard_TwoThumbSplit_TypesIndependentlyFromBothHalves()
    {
        var osk = new OnScreenKeyboardEngine();
        var kb = new FakeKeyboardOutput();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.KeyboardSplitDualStick = true;
        profile.KeyboardAimMode = KeyboardAimMode.DirectPositional;
        profile.KeyboardConfirmMode = KeyboardConfirmMode.TwoThumbSplit;

        osk.Open(Monitor1080p, profile);
        // Left stick center = 'd' (col 2), Right stick center = 'k' (col 7)
        // RightClick (LB/Left-hand) types Left Half ('d'), LeftClick (RB/Right-hand) types Right Half ('k')
        osk.Update(Vector2D.Zero, Vector2D.Zero,
            new KeyboardFrameButtons(false, true, false, false, false, false, false), profile, kb, 0.016);
        osk.Update(Vector2D.Zero, Vector2D.Zero,
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);

        Assert.Equal(["d", "k"], kb.Typed);
    }

    [Fact]
    public void OnScreenKeyboard_SingleStickStepping_StartsCenteredAndSteps()
    {
        var osk = new OnScreenKeyboardEngine();
        var kb = new FakeKeyboardOutput();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.SecondaryStick.Enabled = false;
        profile.KeyboardAimMode = KeyboardAimMode.CursorStepping;

        osk.Open(Monitor1080p, profile);
        Assert.Equal(new KeyCoord(4, 1), osk.LeftCursor); // 'g'

        // Tilt right -> steps to (5, 1) 'h'
        osk.Update(new Vector2D(0.8, 0), Vector2D.Zero,
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal(new KeyCoord(5, 1), osk.LeftCursor);
        Assert.Equal(["h"], kb.Typed);
    }

    [Fact]
    public void OnScreenKeyboard_Row4UtilityKeys_WorkDirectlyByStickSelection()
    {
        var osk = new OnScreenKeyboardEngine();
        var kb = new FakeKeyboardOutput();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");
        profile.KeyboardSplitDualStick = true;
        profile.KeyboardAimMode = KeyboardAimMode.DirectPositional;
        profile.KeyboardConfirmMode = KeyboardConfirmMode.ActiveStickWins;

        osk.Open(Monitor1080p, profile);

        // Push Left Stick full down (0, +0.95) -> Row 3, Col 2 (Space)
        osk.Update(new Vector2D(0.0, 0.95), Vector2D.Zero,
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal(new KeyCoord(2, 3), osk.LeftCursor);
        Assert.Equal([SpecialKey.Space], kb.Specials);

        // Push Right Stick full down-left (-0.8, +0.95) -> Row 3, Col 5 (Backspace)
        osk.Update(Vector2D.Zero, new Vector2D(-0.8, 0.95),
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal([SpecialKey.Space, SpecialKey.Backspace], kb.Specials);

        // Push Right Stick full down (0.1, +0.95) -> Row 3, Col 7 (Enter)
        osk.Update(Vector2D.Zero, new Vector2D(0.1, 0.95),
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal([SpecialKey.Space, SpecialKey.Backspace, SpecialKey.Enter], kb.Specials);

        // Push Left Stick full down-left (-0.9, +0.95) -> Row 3, Col 0 (Cycle Layer -> Upper)
        osk.Update(new Vector2D(-0.9, 0.95), Vector2D.Zero,
            new KeyboardFrameButtons(true, false, false, false, false, false, false), profile, kb, 0.016);
        Assert.Equal(KeyboardLayer.Upper, osk.Layer);
    }

    [Fact]
    public void OnScreenKeyboard_DocksOppositeCursorHalf()
    {
        var osk = new OnScreenKeyboardEngine();
        var profile = ControllerProfile.CreateDefaultForGameController("test", "Test");

        // Cursor in top half -> docks at bottom
        osk.Open(Monitor1080p, profile, new ScreenPoint(500, 200));
        Assert.False(osk.DockAtTop);

        // Cursor in bottom half -> docks at top
        osk.Open(Monitor1080p, profile, new ScreenPoint(500, 900));
        Assert.True(osk.DockAtTop);
    }
}
