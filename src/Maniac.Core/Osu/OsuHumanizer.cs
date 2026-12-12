using Maniac.Core.Geometry;
using Maniac.Core.Planning;
using Maniac.Core.Settings;

namespace Maniac.Core.Osu;

public sealed class OsuHumanizer : IPlayPlanTransform<OsuPlayPlan>
{
    readonly OsuHumanParams p;
    readonly Random rng;

    public OsuHumanizer(OsuSettings settings, int seed)
        : this(OsuHumanParams.From(settings), seed)
    {
    }

    public OsuHumanizer(OsuHumanParams parameters, int seed)
    {
        p = parameters;
        rng = new Random(seed);
    }

    public OsuPlayPlan Apply(OsuPlayPlan plan)
    {
        var srcNotes = plan.Notes;
        if (srcNotes.Length == 0)
            return plan;

        int n = srcNotes.Length;
        var nps = new double[n];
        FillNps(srcNotes, nps, p.DensityWindowMs);

        double[] buttonBias = [Gaussian(0, p.ButtonBiasSigma), Gaussian(0, p.ButtonBiasSigma)];

        var newNotes = new OsuNote[n];
        var newPath = (Vec2[])plan.PathPoints.Clone();
        var buttons = new byte[n];
        var press = new double[n];
        var release = new double[n];
        var miss = new bool[n];

        byte curBtn = rng.NextDouble() < 0.15 ? (byte)1 : (byte)0;
        double prevNoteStart = double.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            double gap = srcNotes[i].Start - prevNoteStart;
            if (gap < 0)
            {
                curBtn = srcNotes[i].Button;
            }
            else if (gap < 200.0)
            {
                curBtn = (byte)(1 - curBtn);
            }
            else if (gap <= 320.0)
            {
                double altProb = 1.0 - (gap - 200.0) / 120.0;
                curBtn = rng.NextDouble() < altProb ? (byte)(1 - curBtn) : (byte)0;
            }
            else
            {
                curBtn = rng.NextDouble() < 0.08 ? (byte)(1 - curBtn) : (byte)0;
            }

            buttons[i] = curBtn;
            prevNoteStart = srcNotes[i].Start;
        }

        double residual = 0;
        double phi = Math.Clamp(p.Phi, 0, 0.95);
        double innovScale = Math.Sqrt(Math.Max(1e-8, 1.0 - phi * phi));
        double burstUntil = double.NegativeInfinity;

        for (int i = 0; i < n; i++)
        {
            var note = srcNotes[i];
            byte btn = buttons[i];
            double sigmaTime = p.ScaleAt(p.Sigma0, nps[i]);
            double sigmaAim = p.ScaleAt(p.AimSigma0, nps[i]);

            residual = phi * residual + Gaussian(0, sigmaTime * innovScale);
            press[i] = note.Start + buttonBias[btn] + residual + p.EarlyLate;

            if (note.IsLasting)
            {
                double tail = note.End + Gaussian(0, sigmaTime) + p.HoldTailBias;
                release[i] = Math.Max(press[i] + 1, tail);
            }
            else
            {
                double dur = Math.Clamp(Gaussian(p.TapLength, OsuHumanParams.TapDurationStd), OsuHumanParams.MinTapMs, OsuHumanParams.MaxTapMs);
                release[i] = press[i] + dur;
            }

            if (note.Kind != OsuNoteKind.Spinner)
            {
                double rate = Math.Clamp(p.MissRate * Math.Pow(Math.Max(nps[i], 1) / OsuHumanParams.MissNpsRef, 1.2), 0, 0.35);
                if (note.Start <= burstUntil)
                    rate = Math.Min(0.35, rate * p.MissBurstMultiplier);

                if (rng.NextDouble() < rate)
                {
                    miss[i] = true;
                    burstUntil = note.Start + p.MissBurstDurationMs;
                }
            }

            Vec2 aimOffset;
            if (note.Kind == OsuNoteKind.Spinner)
            {
                aimOffset = new Vec2(0, 0);
            }
            else
            {
                Vec2 prevPos = i > 0 ? srcNotes[i - 1].EndPos : Vec2.PlayfieldCentre;
                double dtFromPrev = i > 0 ? note.Start - srcNotes[i - 1].End : double.PositiveInfinity;
                aimOffset = XppenTabletKinematics.ComputeLazyAimOffset(
                    prevPos,
                    note.StartPos,
                    dtFromPrev,
                    sigmaAim,
                    note.Kind == OsuNoteKind.Slider,
                    rng);
            }

            if (note.Kind == OsuNoteKind.Slider && note.PathLength > 0)
            {
                for (int k = 0; k < note.PathLength; k++)
                    newPath[note.PathStart + k] += aimOffset;
            }

            double targetStart = miss[i] ? note.Start : press[i];
            double targetEnd = note.IsLasting
                ? (miss[i] ? note.End : Math.Max(targetStart + 1, release[i]))
                : targetStart;
            double lead = note.Start - note.MoveStart;
            double targetMoveStart = targetStart - Math.Max(0, lead);

            newNotes[i] = new OsuNote(
                targetStart,
                targetEnd,
                note.Preempt,
                targetMoveStart,
                note.StartPos + aimOffset,
                note.EndPos + aimOffset,
                note.Kind,
                btn,
                note.PathStart,
                note.PathLength);
        }

        RepairButtons(newNotes, press, release, miss);

        for (int i = 0; i < n; i++)
        {
            if (miss[i])
                continue;
            var cur = newNotes[i];
            double targetStart = press[i];
            double targetEnd = cur.IsLasting ? Math.Max(targetStart + 1, release[i]) : targetStart;
            double lead = cur.Start - cur.MoveStart;
            newNotes[i] = new OsuNote(
                targetStart,
                targetEnd,
                cur.Preempt,
                targetStart - Math.Max(0, lead),
                cur.StartPos,
                cur.EndPos,
                cur.Kind,
                cur.Button,
                cur.PathStart,
                cur.PathLength);
        }

        Array.Sort(newNotes, static (a, b) => a.Start.CompareTo(b.Start));

        var events = new List<OsuButtonEvent>(n * 2);
        for (int i = 0; i < n; i++)
        {
            if (miss[i])
                continue;
            events.Add(new OsuButtonEvent(press[i], buttons[i], true));
            events.Add(new OsuButtonEvent(release[i], buttons[i], false));
        }

        events.Sort((a, b) =>
        {
            int cmp = a.Time.CompareTo(b.Time);
            return cmp != 0 ? cmp : a.Down.CompareTo(b.Down) * -1;
        });

        return new OsuPlayPlan(newNotes, newPath, [.. events]);
    }

    static void FillNps(OsuNote[] notes, double[] nps, double windowMs)
    {
        int n = notes.Length;
        int lo = 0, hi = 0;
        double window = Math.Max(1, windowMs);
        for (int k = 0; k < n; k++)
        {
            double t = notes[k].Start;
            while (t - notes[lo].Start > window) lo++;
            while (hi + 1 < n && notes[hi + 1].Start - t <= window) hi++;
            nps[k] = (hi - lo + 1) / (window * 2.0 / 1000.0);
        }
    }

    static void RepairButtons(OsuNote[] notes, double[] press, double[] release, bool[] miss)
    {
        for (byte btn = 0; btn <= 1; btn++)
        {
            int prev = -1;
            for (int i = 0; i < notes.Length; i++)
            {
                if (miss[i] || notes[i].Button != btn)
                    continue;

                if (prev >= 0 && press[i] <= release[prev] + 1)
                {
                    release[prev] = Math.Max(press[prev] + 1, press[i] - 2);
                    if (press[i] <= release[prev])
                        press[i] = release[prev] + 1;
                }
                if (release[i] <= press[i])
                    release[i] = press[i] + 1;

                prev = i;
            }
        }
    }

    double Gaussian(double mean, double std)
    {
        if (std <= 0) return mean;
        double u1 = Math.Max(1e-12, 1.0 - rng.NextDouble());
        double u2 = rng.NextDouble();
        return mean + std * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
