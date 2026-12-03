namespace JoystickMouse.Core.Keyboard;

public enum KeyboardLayer
{
    Lower,
    Upper,
    Symbols
}

public enum KeyboardAimMode
{
    DirectPositional,
    CursorStepping
}

public enum KeyboardConfirmMode
{
    /// <summary>Whichever stick moved most recently is active; LeftClick types its key.</summary>
    ActiveStickWins,

    /// <summary>Left-hand button (RightClick/LB) types Left Half; Right-hand button (LeftClick/RB) types Right Half.</summary>
    TwoThumbSplit
}

public enum KeyboardSide
{
    Left,
    Right
}

public enum KeyboardMetaAction
{
    None,
    CycleLayer,
    CloseKeyboard
}

public readonly record struct KeyCoord(int Col, int Row);

public sealed record KeyDefinition(
    string Label,
    string? Text = null,
    Output.SpecialKey? Special = null,
    KeyboardMetaAction Meta = KeyboardMetaAction.None);

/// <summary>
/// 10-column × 4-row split keyboard layout:
/// Left Half = columns 0..4 (5×4), Right Half = columns 5..9 (5×4).
/// Rows 0..2 are letters/symbols; Row 3 is the stick-selectable utility row
/// (Layer, Space, Backspace, Enter, Close).
/// </summary>
public static class KeyboardLayout
{
    public const int TotalCols = 10;
    public const int HalfCols = 5;
    public const int Rows = 4;
    public const int UtilityRow = 3;

    private static readonly KeyDefinition LayerKeyLower = new("abc ↻", Meta: KeyboardMetaAction.CycleLayer);
    private static readonly KeyDefinition LayerKeyUpper = new("ABC ↻", Meta: KeyboardMetaAction.CycleLayer);
    private static readonly KeyDefinition LayerKeySymbols = new("123 ↻", Meta: KeyboardMetaAction.CycleLayer);
    private static readonly KeyDefinition SpaceKey = new("Space", Special: Output.SpecialKey.Space);
    private static readonly KeyDefinition BackspaceKey = new("⌫ Back", Special: Output.SpecialKey.Backspace);
    private static readonly KeyDefinition EnterKey = new("↵ Enter", Special: Output.SpecialKey.Enter);
    private static readonly KeyDefinition CloseKey = new("✕", Meta: KeyboardMetaAction.CloseKeyboard);

    private static readonly KeyDefinition[,] LowerKeys = BuildGrid(
        ["q", "w", "e", "r", "t", "y", "u", "i", "o", "p"],
        ["a", "s", "d", "f", "g", "h", "j", "k", "l", ";"],
        ["z", "x", "c", "v", "b", "n", "m", ",", ".", "/"],
        LayerKeyLower);

    private static readonly KeyDefinition[,] UpperKeys = BuildGrid(
        ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"],
        ["A", "S", "D", "F", "G", "H", "J", "K", "L", ":"],
        ["Z", "X", "C", "V", "B", "N", "M", "<", ">", "?"],
        LayerKeyUpper);

    private static readonly KeyDefinition[,] SymbolKeys = BuildGrid(
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"],
        ["!", "@", "#", "$", "%", "^", "&", "*", "(", ")"],
        ["-", "_", "=", "+", "[", "]", "{", "}", "'", "\""],
        LayerKeySymbols);

    public static KeyDefinition GetKey(KeyboardLayer layer, int col, int row)
    {
        col = Math.Clamp(col, 0, TotalCols - 1);
        row = Math.Clamp(row, 0, Rows - 1);
        return layer switch
        {
            KeyboardLayer.Upper => UpperKeys[row, col],
            KeyboardLayer.Symbols => SymbolKeys[row, col],
            _ => LowerKeys[row, col]
        };
    }

    private static KeyDefinition[,] BuildGrid(string[] r0, string[] r1, string[] r2, KeyDefinition layerKey)
    {
        var grid = new KeyDefinition[Rows, TotalCols];
        string[][] rows = [r0, r1, r2];
        for (int r = 0; r < 3; r++)
        {
            for (int c = 0; c < TotalCols; c++)
            {
                string ch = rows[r][c];
                grid[r, c] = new KeyDefinition(ch, ch);
            }
        }

        // Row 3: wide merged utility targets (Left Half: Layer [0..1], Space [2..4]; Right Half: Backspace [5..6], Enter [7..8], Close [9])
        grid[3, 0] = layerKey;
        grid[3, 1] = layerKey;
        grid[3, 2] = SpaceKey;
        grid[3, 3] = SpaceKey;
        grid[3, 4] = SpaceKey;
        grid[3, 5] = BackspaceKey;
        grid[3, 6] = BackspaceKey;
        grid[3, 7] = EnterKey;
        grid[3, 8] = EnterKey;
        grid[3, 9] = CloseKey;

        return grid;
    }
}
