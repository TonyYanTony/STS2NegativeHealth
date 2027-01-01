using BaseLib.Config;
using Godot;

namespace NegativeHealth.NegativeHealthCode.Config;

public enum HpBarStyle
{
    ExtendingTrail, // current behavior: unbounded dark trail off the left edge
    LayeredFill,    // mirrored fill inside the bar, color eras doubling in size
    NoTrail,        // red negative label only, empty bar frame
}

internal class NegativeHealthConfig : SimpleModConfig
{
    public static HpBarStyle HealthBarStyle { get; set; } = HpBarStyle.ExtendingTrail;

    [ConfigColorPicker(EditAlpha = false)]
    [ConfigVisibleIf(nameof(HealthBarStyle), HpBarStyle.ExtendingTrail)]
    public static Color TrailColor { get; set; } = new(0.075f, 0.349f, 0.251f); // #135940, current trail

    // The four cycling fill colors of the LayeredFill style: era k is
    // painted with color (k mod 4) — color 1 for the first fill (0 to
    // −1× max HP), color 2 for the second (−1× to −3×), and so on.
    [ConfigColorPicker(EditAlpha = false)]
    [ConfigVisibleIf(nameof(HealthBarStyle), HpBarStyle.LayeredFill)]
    [ConfigHoverTip]
    public static Color LayerColor1 { get; set; } = new("08FF77"); // green   (8, 255, 119)

    [ConfigColorPicker(EditAlpha = false)]
    [ConfigVisibleIf(nameof(HealthBarStyle), HpBarStyle.LayeredFill)]
    [ConfigHoverTip]
    public static Color LayerColor2 { get; set; } = new("07F5F5"); // cyan    (7, 245, 245)

    [ConfigColorPicker(EditAlpha = false)]
    [ConfigVisibleIf(nameof(HealthBarStyle), HpBarStyle.LayeredFill)]
    [ConfigHoverTip]
    public static Color LayerColor3 { get; set; } = new("C907F5"); // magenta (201, 7, 245)

    [ConfigColorPicker(EditAlpha = false)]
    [ConfigVisibleIf(nameof(HealthBarStyle), HpBarStyle.LayeredFill)]
    [ConfigHoverTip]
    public static Color LayerColor4 { get; set; } = new("CF1B1B"); // red     (207, 27, 27)
}