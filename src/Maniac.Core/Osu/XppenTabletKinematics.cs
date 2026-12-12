using Maniac.Core.Geometry;

namespace Maniac.Core.Osu;

public static class XppenTabletKinematics
{
    public static Vec2 ComputeLazyAimOffset(
        Vec2 prevPos,
        Vec2 targetPos,
        double dtMs,
        double aimSigmaPx,
        bool isSlider,
        Random rng)
    {
        float gx = (float)SampleGaussian(rng, 0.0, aimSigmaPx);
        float gy = (float)SampleGaussian(rng, 0.0, aimSigmaPx);

        if (isSlider || dtMs <= 1.0 || dtMs >= 360.0)
            return new Vec2(gx, gy);

        float dx = targetPos.X - prevPos.X;
        float dy = targetPos.Y - prevPos.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist <= 95f)
            return new Vec2(gx, gy);

        float speed = dist / (float)dtMs;
        float distUrgency = Math.Clamp((dist - 95f) / 260f, 0f, 1f);
        float speedUrgency = Math.Clamp((speed - 0.35f) / 1.40f, 0.25f, 1f);
        float urgency = distUrgency * speedUrgency;

        float jitterScale = 0.75f + 0.50f * (float)rng.NextDouble();
        float pullback = Math.Min(15f, dist * (0.06f + 0.08f * urgency) * jitterScale);

        float invDist = 1f / dist;
        float dirX = dx * invDist;
        float dirY = dy * invDist;

        return new Vec2(
            gx - dirX * pullback,
            gy - dirY * pullback);
    }

    public static Vec2 ComputeSliderGuidePoint(
        OsuPlayPlan plan,
        int noteIndex,
        double time,
        float cursorArc,
        float aimSigmaPx,
        float overshootPx = 4.1f)
    {
        var notes = plan.Notes;
        ref readonly var note = ref notes[noteIndex];

        if (note.PathLength <= 1 || note.End <= note.Start)
            return note.StartPos;

        double sliderDur = note.End - note.Start;
        double exactProgress = Math.Clamp((time - note.Start) / sliderDur, 0.0, 1.0);
        Vec2 exactPos = SampleSliderPath(plan, in note, exactProgress);

        float pathLenPx = EstimateSliderLength(plan, in note);
        float pxPerMs = pathLenPx / (float)Math.Max(1.0, sliderDur);

        uint hBase = HashSeed(noteIndex ^ 0x51ED);
        float rLag = (hBase & 0xFFFF) / 65535f;
        float rPhase = ((hBase >> 16) & 0xFFFF) / 65535f;

        float speedFactor = Math.Clamp((pxPerMs - 0.22f) / 1.15f, 0.0f, 1.0f);
        float baseLag = speedFactor * (0.045f + 0.085f * rLag);
        float wave = MathF.Sin((float)(time * 0.0043) + rPhase * MathF.Tau);
        float progressShift = -baseLag * (0.85f + 0.45f * wave)
                              + (1f - speedFactor) * 0.032f * wave;

        float endTaper = 1f - MathF.Pow((float)exactProgress, 3f);
        double trackedProgress = Math.Clamp(exactProgress + progressShift * endTaper, 0.0, 1.0);
        Vec2 trackedPos = SampleSliderPath(plan, in note, trackedProgress);

        double halfWindow = Math.Clamp(0.12 + cursorArc * 0.95, 0.11, 0.22);
        double backP = Math.Clamp(trackedProgress - halfWindow, 0.0, 1.0);
        double fwdP = Math.Clamp(trackedProgress + halfWindow, 0.0, 1.0);
        Vec2 backPos = SampleSliderPath(plan, in note, backP);
        Vec2 fwdPos = SampleSliderPath(plan, in note, fwdP);

        float localRatio = fwdP > backP ? (float)((trackedProgress - backP) / (fwdP - backP)) : 0.5f;
        Vec2 localChord = Vec2.Lerp(backPos, fwdPos, localRatio);

        float cutBlend = Math.Clamp(0.32f + cursorArc * 1.6f, 0.28f, 0.52f);
        Vec2 guide = Vec2.Lerp(trackedPos, localChord, cutBlend);

        Vec2 cornerOvershoot = ComputeSliderCornerOvershoot(plan, in note, trackedProgress, pxPerMs, overshootPx);
        guide += cornerOvershoot;

        float driftAngle = rPhase * MathF.Tau + MathF.Sin((float)(time * 0.0029) + noteIndex) * 1.15f;
        float driftMag = Math.Clamp(4.5f + aimSigmaPx * 1.15f, 4.0f, 13.5f)
                         * (0.55f + 0.45f * MathF.Cos((float)(time * 0.0037) + rLag * 5f))
                         * MathF.Sin((float)(exactProgress * Math.PI));
        guide = new Vec2(
            guide.X + MathF.Cos(driftAngle) * driftMag,
            guide.Y + MathF.Sin(driftAngle) * driftMag);

        float releaseStart = 0.78f + 0.08f * rLag;
        if (exactProgress > releaseStart && noteIndex + 1 < notes.Length)
        {
            ref readonly var nextNote = ref notes[noteIndex + 1];
            double gapToNext = nextNote.Start - note.End;
            if (gapToNext >= 0.0 && gapToNext < 600.0)
            {
                float tailT = Math.Clamp((float)((exactProgress - releaseStart) / (1.0 - releaseStart)), 0f, 1f);
                float peel = tailT * tailT * (3f - 2f * tailT);

                Vec2 tailExact = plan.PathPoints[note.PathStart + note.PathLength - 1];
                Vec2 toNext = new Vec2(nextNote.StartPos.X - tailExact.X, nextNote.StartPos.Y - tailExact.Y);
                float toNextDist = MathF.Sqrt(toNext.X * toNext.X + toNext.Y * toNext.Y);
                if (toNextDist > 12f)
                {
                    float maxPeel = Math.Min(26f, toNextDist * 0.25f);
                    float scale = (maxPeel * peel) / toNextDist;
                    guide = new Vec2(guide.X + toNext.X * scale, guide.Y + toNext.Y * scale);
                }
            }
        }

        Vec2 deltaFromBall = new Vec2(guide.X - exactPos.X, guide.Y - exactPos.Y);
        return exactPos + ClampOffset(deltaFromBall, 33f);
    }

    static Vec2 ComputeSliderCornerOvershoot(
        OsuPlayPlan plan,
        in OsuNote note,
        double progress,
        float pxPerMs,
        float overshootPx)
    {
        if (overshootPx <= 0.05f || pxPerMs <= 0.08f)
            return new Vec2(0, 0);

        double p0 = Math.Max(0.0, progress - 0.065);
        double p1 = progress;
        double p2 = Math.Min(1.0, progress + 0.065);
        if (p1 - p0 < 0.01 || p2 - p1 < 0.01)
            return new Vec2(0, 0);

        Vec2 a = SampleSliderPath(plan, in note, p0);
        Vec2 b = SampleSliderPath(plan, in note, p1);
        Vec2 c = SampleSliderPath(plan, in note, p2);

        float inX = b.X - a.X;
        float inY = b.Y - a.Y;
        float outX = c.X - b.X;
        float outY = c.Y - b.Y;

        float inLen = MathF.Sqrt(inX * inX + inY * inY);
        float outLen = MathF.Sqrt(outX * outX + outY * outY);
        if (inLen < 1.5f || outLen < 1.5f)
            return new Vec2(0, 0);

        float dot = (inX * outX + inY * outY) / (inLen * outLen);
        float turnSharpness = Math.Clamp((1f - dot) * 0.5f, 0f, 1f);
        if (turnSharpness < 0.08f)
            return new Vec2(0, 0);

        float speedScale = Math.Clamp(pxPerMs / 0.85f, 0.35f, 1.45f);
        float mag = Math.Min(18f, turnSharpness * overshootPx * 2.4f * speedScale);

        return new Vec2((inX / inLen) * mag, (inY / inLen) * mag);
    }

    static float EstimateSliderLength(OsuPlayPlan plan, in OsuNote note)
    {
        int count = note.PathLength;
        if (count <= 1)
            return 0f;

        int step = Math.Max(1, count / 16);
        float total = 0f;
        Vec2 prev = plan.PathPoints[note.PathStart];
        for (int i = step; i < count; i += step)
        {
            Vec2 cur = plan.PathPoints[note.PathStart + i];
            float dx = cur.X - prev.X;
            float dy = cur.Y - prev.Y;
            total += MathF.Sqrt(dx * dx + dy * dy);
            prev = cur;
        }

        Vec2 last = plan.PathPoints[note.PathStart + count - 1];
        float ldx = last.X - prev.X;
        float ldy = last.Y - prev.Y;
        total += MathF.Sqrt(ldx * ldx + ldy * ldy);
        return total;
    }

    public static Vec2 SampleSliderExact(OsuPlayPlan plan, in OsuNote note, double time)
    {
        if (note.PathLength <= 1 || note.End <= note.Start)
            return note.StartPos;

        double progress = Math.Clamp((time - note.Start) / (note.End - note.Start), 0.0, 1.0);
        return SampleSliderPath(plan, in note, progress);
    }

    public static Vec2 EvaluateSlider(
        OsuPlayPlan plan,
        int noteIndex,
        double time,
        float cursorArc,
        float aimSigmaPx)
    {
        return ComputeSliderGuidePoint(plan, noteIndex, time, cursorArc, aimSigmaPx)
               + HoverJitter(time, noteIndex, aimSigmaPx);
    }

    public static Vec2 EvaluateSpinner(in OsuNote note, double time, bool humanize, float radPerMs)
    {
        double elapsed = Math.Clamp(time, note.Start, note.End) - note.Start;

        if (!humanize)
        {
            float rawAngle = (float)(elapsed * radPerMs);
            return note.StartPos + new Vec2(MathF.Cos(rawAngle), MathF.Sin(rawAngle)) * OsuDriver.SpinRadius;
        }

        double ramp = Math.Min(elapsed, 180.0);
        double effectiveElapsed = (ramp * ramp) / (2.0 * 180.0) + Math.Max(0.0, elapsed - 180.0);
        double fatigue = elapsed > 2000.0 ? 1.0 - Math.Min(0.14, (elapsed - 2000.0) * 0.00003) : 1.0;
        float angle = (float)(effectiveElapsed * radPerMs * fatigue);

        float radX = OsuDriver.SpinRadius * (1.06f + 0.12f * MathF.Sin((float)(elapsed * 0.0043)));
        float radY = OsuDriver.SpinRadius * (0.92f + 0.12f * MathF.Cos((float)(elapsed * 0.0037)));
        float driftX = 3.5f * MathF.Sin((float)(elapsed * 0.0029)) + 1.2f * MathF.Cos((float)(elapsed * 0.0071));
        float driftY = 3.5f * MathF.Cos((float)(elapsed * 0.0031)) + 1.2f * MathF.Sin((float)(elapsed * 0.0067));

        return note.StartPos + new Vec2(
            MathF.Cos(angle) * radX + driftX,
            MathF.Sin(angle) * radY + driftY);
    }

    public static Vec2 HoverJitter(double time, int seed, float aimSigmaPx)
    {
        float amp = Math.Clamp(0.95f + aimSigmaPx * 0.09f, 0.90f, 1.85f);
        float phase = seed * 1.91f;
        float t = (float)time;

        float x = amp * (0.50f * MathF.Sin(t * 0.0026f + phase)
                       + 0.32f * MathF.Sin(t * 0.0061f + phase * 1.6f)
                       + 0.18f * MathF.Cos(t * 0.0115f + phase * 0.7f));
        float y = amp * (0.50f * MathF.Cos(t * 0.0022f + phase * 1.3f)
                       + 0.32f * MathF.Sin(t * 0.0054f + phase * 0.9f)
                       + 0.18f * MathF.Cos(t * 0.0103f + phase * 2.1f));
        return new Vec2(x, y);
    }

    static Vec2 SampleSliderPath(OsuPlayPlan plan, in OsuNote note, double progress)
    {
        float f = (float)Math.Clamp(progress, 0.0, 1.0) * (note.PathLength - 1);
        int i = (int)f;
        if (i >= note.PathLength - 1)
            return plan.PathPoints[note.PathStart + note.PathLength - 1];

        return Vec2.Lerp(
            plan.PathPoints[note.PathStart + i],
            plan.PathPoints[note.PathStart + i + 1],
            f - i);
    }

    static Vec2 ClampOffset(Vec2 delta, float maxRadius)
    {
        float mag = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
        if (mag <= maxRadius || mag < 1e-5f)
            return delta;

        float scale = maxRadius / mag;
        return new Vec2(delta.X * scale, delta.Y * scale);
    }

    static uint HashSeed(int seed)
    {
        uint h = (uint)(seed * 747796405 + 2891336453);
        return ((h >> 16) ^ h) * 0x45d9f3b;
    }

    static double SampleGaussian(Random rng, double mean, double std)
    {
        if (std <= 0)
            return mean;

        double u1 = Math.Max(1e-12, 1.0 - rng.NextDouble());
        double u2 = rng.NextDouble();
        return mean + std * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
