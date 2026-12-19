using VintageSurfers.Run;

namespace VintageSurfers.Layout;

/// <summary> Booster durations and shared numbers. Durations grow with the shop upgrade level (0–5). </summary>
public static class BoosterTuning
{
    public const int MaxLevel = 5;

    /// <summary> Glider flight altitude above the deck surface: clear of every obstacle. </summary>
    public const double FlightAltitude = 9;
    /// <summary> The glider starts sinking this long before the flight ends. </summary>
    public const float DescentSeconds = 1.3f;
    public const double MagnetRadius = 7;

    /// <summary> Obstacles are removed around the landing point so a glider never lands in front of a wall. </summary>
    public const double LandingClearBefore = 14;
    public const double LandingClearAfter = 40;

    public static float Duration(BoosterKind kind, int level) => kind switch
    {
        BoosterKind.Glider => 7f + 1.5f * level,
        BoosterKind.Magnet => 10f + 2f * level,
        BoosterKind.Boots => 10f + 2f * level,
        BoosterKind.Multiplier => 12f + 3f * level,
        _ => 0
    };

    /// <summary> Profile key of a booster's upgrade level. The score multiplier upgrade uses "score". </summary>
    public static string UpgradeKey(BoosterKind kind) => kind.ToString().ToLowerInvariant();

    public const string ScoreUpgradeKey = "score";

    /// <summary> Where a glider that takes off at <paramref name="s"/> comes down. </summary>
    public static double LandingS(double s, float duration) => s + RunnerTuning.SpeedAt(s) * duration;
}
