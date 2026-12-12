using Maniac.Core.Settings;

namespace Maniac.Core.Osu;

public readonly record struct OsuHumanParams(
    double Sigma0,
    double AimSigma0,
    double CursorArc,
    double Overshoot,
    double SpinnerRpm,
    double MissRate,
    double ButtonBiasSigma,
    double HoldTailBias,
    double Phi,
    double PressureK,
    double TapLength,
    double EarlyLate,
    double DensityWindowMs,
    double DensityThresholdNps,
    double MissBurstDurationMs,
    double MissBurstMultiplier,
    double BeatSensitivity = 1.0,
    double PenMaxSpeed = 3.15,
    double SwingPace = 1.0,
    double PostHitPause = 1.0)
{
    public const double BasePressureK = 0.15;
    public const double TapDurationStd = 18;
    public const double DefaultDensityWindowMs = 300;
    public const double DefaultIdleNps = 4;
    public const double MissNpsRef = 8;
    public const double MinTapMs = 15;
    public const double MaxTapMs = 160;
    public const double DefaultTapDurationMs = 65;
    public const double DefaultMissBurstDurationMs = 160;
    public const double DefaultMissBurstMultiplier = 2.2;

    public float SpinRadPerMs => (float)(SpinnerRpm * 2.0 * Math.PI / 60000.0);

    public static OsuHumanParams From(OsuSettings settings) =>
        OsuHumanProfile.Resolve(settings);

    public double ScaleAt(double baseVal, double nps) =>
        baseVal * (1.0 + PressureK * Math.Max(0, nps - DensityThresholdNps));
}
