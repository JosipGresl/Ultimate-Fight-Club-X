using UfcX.Client;

namespace Ultimate_Fight_Club_X.ViewModels;

/// <summary>The colour of a line on the member's screen: green is fine, orange needs attention soon, red is overdue.</summary>
public static class ToneColors
{
    public static Color For(Tone tone) => tone switch
    {
        Tone.Good => Color.FromArgb("#2E7D32"),
        Tone.Warning => Color.FromArgb("#E65100"),
        Tone.Bad => Color.FromArgb("#D61F26"),
        _ => Color.FromArgb("#808080")
    };
}
