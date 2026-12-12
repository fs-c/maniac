using Maniac.Core.Settings;

namespace Maniac.Core.Osu;

public static class OsuHumanProfile
{
    public static double SkillT(double skill)
    {
        skill = Math.Clamp(skill, OsuHumanLimits.SkillMin, OsuHumanLimits.SkillMax);
        return 1.5 - skill / 50.0;
    }

    public static OsuHumanParams Auto(double skill)
    {
        double t = SkillT(skill);
        double clampedSkill = Math.Clamp(skill, OsuHumanLimits.SkillMin, OsuHumanLimits.SkillMax);
        return new OsuHumanParams(
            Sigma0: 11.5 * Math.Pow(1.75, t),
            AimSigma0: 4.5 * Math.Pow(2.2, t),
            CursorArc: Math.Clamp(0.052 + 0.022 * t, OsuHumanLimits.CursorArcMin, OsuHumanLimits.CursorArcMax),
            Overshoot: Math.Clamp(3.6 + 2.4 * t, OsuHumanLimits.OvershootMin, OsuHumanLimits.OvershootMax),
            SpinnerRpm: Math.Clamp(260.0 + 1.5 * clampedSkill, OsuHumanLimits.SpinnerRpmMin, OsuHumanLimits.SpinnerRpmMax),
            MissRate: 0.0012 * Math.Pow(0.018 / 0.0012, t),
            ButtonBiasSigma: 3.8 * Math.Pow(2.2, t),
            HoldTailBias: -5.0 - 8.0 * t,
            Phi: Math.Clamp(0.58 - 0.14 * t, OsuHumanLimits.CorrelationMin, OsuHumanLimits.CorrelationMax),
            PressureK: OsuHumanParams.BasePressureK,
            TapLength: Math.Clamp(82.0 + 14.0 * t, OsuHumanLimits.TapDurationMin, OsuHumanLimits.TapDurationMax),
            EarlyLate: 0,
            DensityWindowMs: OsuHumanParams.DefaultDensityWindowMs,
            DensityThresholdNps: OsuHumanParams.DefaultIdleNps,
            MissBurstDurationMs: OsuHumanParams.DefaultMissBurstDurationMs,
            MissBurstMultiplier: OsuHumanParams.DefaultMissBurstMultiplier,
            BeatSensitivity: 1.0,
            PenMaxSpeed: Math.Clamp(3.22 - 0.30 * t, OsuHumanLimits.PenMaxSpeedMin, OsuHumanLimits.PenMaxSpeedMax),
            SwingPace: Math.Clamp(0.97 + 0.12 * t, OsuHumanLimits.SwingPaceMin, OsuHumanLimits.SwingPaceMax),
            PostHitPause: Math.Clamp(0.95 + 0.20 * t, OsuHumanLimits.PostHitPauseMin, OsuHumanLimits.PostHitPauseMax));
    }

    public static OsuHumanParams Resolve(OsuSettings settings)
    {
        var auto = Auto(settings.Skill);
        var o = settings.Human ?? new OsuHumanOverrides();
        return auto with
        {
            Sigma0 = Override(o.TimingSigmaMs, auto.Sigma0, OsuHumanLimits.TimingSigmaMin, OsuHumanLimits.TimingSigmaMax),
            ButtonBiasSigma = Override(o.ButtonSigmaMs, auto.ButtonBiasSigma, OsuHumanLimits.ButtonSigmaMin, OsuHumanLimits.ButtonSigmaMax),
            Phi = Override(o.TimingCorrelation, auto.Phi, OsuHumanLimits.CorrelationMin, OsuHumanLimits.CorrelationMax),
            EarlyLate = Override(o.GlobalTimingOffsetMs, auto.EarlyLate, OsuHumanLimits.EarlyLateMin, OsuHumanLimits.EarlyLateMax),
            AimSigma0 = Override(o.AimSigmaPx, auto.AimSigma0, OsuHumanLimits.AimSigmaMin, OsuHumanLimits.AimSigmaMax),
            CursorArc = Override(o.CursorArc, auto.CursorArc, OsuHumanLimits.CursorArcMin, OsuHumanLimits.CursorArcMax),
            Overshoot = Override(o.OvershootPx, auto.Overshoot, OsuHumanLimits.OvershootMin, OsuHumanLimits.OvershootMax),
            SpinnerRpm = Override(o.SpinnerRpm, auto.SpinnerRpm, OsuHumanLimits.SpinnerRpmMin, OsuHumanLimits.SpinnerRpmMax),
            PressureK = Override(o.DensitySensitivity, auto.PressureK, OsuHumanLimits.DensitySensitivityMin, OsuHumanLimits.DensitySensitivityMax),
            DensityThresholdNps = Override(o.DensityThresholdNps, auto.DensityThresholdNps, OsuHumanLimits.DensityThresholdMin, OsuHumanLimits.DensityThresholdMax),
            DensityWindowMs = Override(o.DensityWindowMs, auto.DensityWindowMs, OsuHumanLimits.DensityWindowMin, OsuHumanLimits.DensityWindowMax),
            MissRate = Override(o.MissChanceAt8Nps, auto.MissRate, OsuHumanLimits.MissChanceMin, OsuHumanLimits.MissChanceMax),
            MissBurstDurationMs = Override(o.MissBurstDurationMs, auto.MissBurstDurationMs, OsuHumanLimits.MissBurstDurationMin, OsuHumanLimits.MissBurstDurationMax),
            MissBurstMultiplier = Override(o.MissBurstMultiplier, auto.MissBurstMultiplier, OsuHumanLimits.MissBurstMultiplierMin, OsuHumanLimits.MissBurstMultiplierMax),
            TapLength = Override(o.TapDurationMs, auto.TapLength, OsuHumanLimits.TapDurationMin, OsuHumanLimits.TapDurationMax),
            HoldTailBias = Override(o.HoldReleaseOffsetMs, auto.HoldTailBias, OsuHumanLimits.HoldReleaseMin, OsuHumanLimits.HoldReleaseMax),
            BeatSensitivity = Override(o.BeatSensitivity, auto.BeatSensitivity, OsuHumanLimits.BeatSensitivityMin, OsuHumanLimits.BeatSensitivityMax),
            PenMaxSpeed = Override(o.PenMaxSpeed, auto.PenMaxSpeed, OsuHumanLimits.PenMaxSpeedMin, OsuHumanLimits.PenMaxSpeedMax),
            SwingPace = Override(o.SwingPace, auto.SwingPace, OsuHumanLimits.SwingPaceMin, OsuHumanLimits.SwingPaceMax),
            PostHitPause = Override(o.PostHitPause, auto.PostHitPause, OsuHumanLimits.PostHitPauseMin, OsuHumanLimits.PostHitPauseMax),
        };
    }

    static double Override(double? value, double auto, double min, double max)
    {
        if (value is not double v || double.IsNaN(v) || double.IsInfinity(v))
            return auto;
        return Math.Clamp(v, min, max);
    }
}
