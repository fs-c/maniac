using Maniac.Core.Settings;

namespace Maniac.Core.Osu;

public readonly record struct OsuHumanField(
    string Group,
    string Title,
    double Min,
    double Max,
    double Step,
    Func<OsuHumanParams, double> Read,
    Func<OsuHumanOverrides, double?> OverrideOf,
    Action<OsuHumanOverrides, double?> Assign,
    Func<double, string> Format,
    string Tooltip);

public static class OsuHumanFields
{
    public static readonly OsuHumanField[] Advanced =
    [
        Field("Timing", "Timing variation", OsuHumanLimits.TimingSigmaMin, OsuHumanLimits.TimingSigmaMax, 0.1,
            p => p.Sigma0, h => h.TimingSigmaMs, (h, v) => h.TimingSigmaMs = v, v => $"{v:0.0} ms",
            "Base press-time spread. Higher means less consistent tapping."),
        Field("Timing", "Button variation", OsuHumanLimits.ButtonSigmaMin, OsuHumanLimits.ButtonSigmaMax, 0.1,
            p => p.ButtonBiasSigma, h => h.ButtonSigmaMs, (h, v) => h.ButtonSigmaMs = v, v => $"{v:0.0} ms",
            "Per-button bias so K1 and K2 are consistently a bit early or late."),
        Field("Timing", "Timing correlation", OsuHumanLimits.CorrelationMin, OsuHumanLimits.CorrelationMax, 0.01,
            p => p.Phi, h => h.TimingCorrelation, (h, v) => h.TimingCorrelation = v, v => $"{v:0.00}",
            "How much nearby notes share the same early/late drift. 0 is independent errors."),
        Field("Timing", "Early/late", OsuHumanLimits.EarlyLateMin, OsuHumanLimits.EarlyLateMax, 0.5,
            p => p.EarlyLate, h => h.GlobalTimingOffsetMs, (h, v) => h.GlobalTimingOffsetMs = v, v => $"{v:+0.0;-0.0;0} ms",
            "Constant shift applied to every press. Negative is early, positive is late."),
        Field("Aim & Cursor", "Aim variation", OsuHumanLimits.AimSigmaMin, OsuHumanLimits.AimSigmaMax, 0.1,
            p => p.AimSigma0, h => h.AimSigmaPx, (h, v) => h.AimSigmaPx = v, v => $"{v:0.0} px",
            "Random aim offset spread from circle center in playfield units."),
        Field("Aim & Cursor", "Cursor arc", OsuHumanLimits.CursorArcMin, OsuHumanLimits.CursorArcMax, 0.01,
            p => p.CursorArc, h => h.CursorArc, (h, v) => h.CursorArc = v, v => $"{v * 100:0}%",
            "How much cursor paths curve between notes instead of moving in straight lines."),
        Field("Aim & Cursor", "Overshoot", OsuHumanLimits.OvershootMin, OsuHumanLimits.OvershootMax, 0.5,
            p => p.Overshoot, h => h.OvershootPx, (h, v) => h.OvershootPx = v, v => $"{v:0.0} px",
            "Maximum cursor overshoot on wide jumps before settling onto the circle."),
        Field("Aim & Cursor", "Spinner speed", OsuHumanLimits.SpinnerRpmMin, OsuHumanLimits.SpinnerRpmMax, 5,
            p => p.SpinnerRpm, h => h.SpinnerRpm, (h, v) => h.SpinnerRpm = v, v => $"{v:0} rpm",
            "Average revolutions per minute during spinners."),
        Field("Density", "Density sensitivity", OsuHumanLimits.DensitySensitivityMin, OsuHumanLimits.DensitySensitivityMax, 0.01,
            p => p.PressureK, h => h.DensitySensitivity, (h, v) => h.DensitySensitivity = v, v => $"{v:0.00}/nps",
            "Extra timing and aim spread added for each NPS above the density threshold."),
        Field("Density", "Density threshold", OsuHumanLimits.DensityThresholdMin, OsuHumanLimits.DensityThresholdMax, 0.5,
            p => p.DensityThresholdNps, h => h.DensityThresholdNps, (h, v) => h.DensityThresholdNps = v, v => $"{v:0.0} nps",
            "Notes-per-second at which density starts widening timing and aim."),
        Field("Density", "Density lookaround", OsuHumanLimits.DensityWindowMin, OsuHumanLimits.DensityWindowMax, 10,
            p => p.DensityWindowMs, h => h.DensityWindowMs, (h, v) => h.DensityWindowMs = v, v => $"{v:0} ms",
            "How far before and after each note is counted when measuring density."),
        Field("Misses", "Miss chance", OsuHumanLimits.MissChanceMin, OsuHumanLimits.MissChanceMax, 0.0005,
            p => p.MissRate, h => h.MissChanceAt8Nps, (h, v) => h.MissChanceAt8Nps = v, v => $"{v * 100:0.00}%",
            "Chance of skipping a note at 8 NPS. Denser patterns miss more often."),
        Field("Misses", "Miss-burst window", OsuHumanLimits.MissBurstDurationMin, OsuHumanLimits.MissBurstDurationMax, 10,
            p => p.MissBurstDurationMs, h => h.MissBurstDurationMs, (h, v) => h.MissBurstDurationMs = v, v => $"{v:0} ms",
            "After a miss, later notes in this window are more likely to miss too."),
        Field("Misses", "Miss-burst multiplier", OsuHumanLimits.MissBurstMultiplierMin, OsuHumanLimits.MissBurstMultiplierMax, 0.05,
            p => p.MissBurstMultiplier, h => h.MissBurstMultiplier, (h, v) => h.MissBurstMultiplier = v, v => $"{v:0.00}×",
            "How much the miss chance increases during a burst window."),
        Field("Releases", "Tap duration", OsuHumanLimits.TapDurationMin, OsuHumanLimits.TapDurationMax, 1,
            p => p.TapLength, h => h.TapDurationMs, (h, v) => h.TapDurationMs = v, v => $"{v:0} ms",
            "Average how long a circle key is held."),
        Field("Releases", "Slider-release offset", OsuHumanLimits.HoldReleaseMin, OsuHumanLimits.HoldReleaseMax, 0.5,
            p => p.HoldTailBias, h => h.HoldReleaseOffsetMs, (h, v) => h.HoldReleaseOffsetMs = v, v => $"{v:+0.0;-0.0;0} ms",
            "Bias on slider releases. Negative means releasing early."),
    ];

    public static readonly OsuHumanField[] Physics =
    [
        Field("Physics", "Beat sensitivity", OsuHumanLimits.BeatSensitivityMin, OsuHumanLimits.BeatSensitivityMax, 0.05,
            p => p.BeatSensitivity, h => h.BeatSensitivity, (h, v) => h.BeatSensitivity = v, v => $"{v:0.00}×",
            "How strongly cursor swing and pauses adapt between slow beats and fast maps."),
        Field("Physics", "Pen max speed", OsuHumanLimits.PenMaxSpeedMin, OsuHumanLimits.PenMaxSpeedMax, 0.05,
            p => p.PenMaxSpeed, h => h.PenMaxSpeed, (h, v) => h.PenMaxSpeed = v, v => $"{v:0.00} px/ms",
            "Maximum pen travel speed cap during jumps and fast transitions."),
        Field("Physics", "Swing pace", OsuHumanLimits.SwingPaceMin, OsuHumanLimits.SwingPaceMax, 0.02,
            p => p.SwingPace, h => h.SwingPace, (h, v) => h.SwingPace = v, v => $"{v:0.00}×",
            "Scales swing duration between notes. Lower is snappier, higher is smoother."),
        Field("Physics", "Post-hit pause", OsuHumanLimits.PostHitPauseMin, OsuHumanLimits.PostHitPauseMax, 0.05,
            p => p.PostHitPause, h => h.PostHitPause, (h, v) => h.PostHitPause = v, v => $"{v:0.00}×",
            "Rest pause duration after clicking before swinging to the next note."),
    ];

    public static readonly OsuHumanField[] All = [.. Advanced, .. Physics];

    static OsuHumanField Field(
        string group,
        string title,
        double min,
        double max,
        double step,
        Func<OsuHumanParams, double> read,
        Func<OsuHumanOverrides, double?> overrideOf,
        Action<OsuHumanOverrides, double?> assign,
        Func<double, string> format,
        string tooltip) =>
        new(group, title, min, max, step, read, overrideOf, assign, format, tooltip);
}
