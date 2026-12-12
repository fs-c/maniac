using Maniac.Core.Geometry;

namespace Maniac.Core.Osu;

public static class DanserCursorKinematics
{
    public const float SpinRadius = 52f;
    public const float SpinRadPerMs = 0.042f;
    public const float DefaultCursorArc = 0.12f;
    public const float DefaultOvershootPx = 8.2f;

    public static Vec2 Follow(
        OsuPlayPlan plan,
        in OsuNote note,
        double time,
        float radPerMs = SpinRadPerMs)
    {
        if (note.Kind == OsuNoteKind.Spinner)
        {
            double elapsed = Math.Clamp(time, note.Start, note.End) - note.Start;

            double ramp = Math.Min(elapsed, 145.0);
            double effectiveElapsed = (ramp * ramp) / (2.0 * 145.0) + Math.Max(0.0, elapsed - 145.0);
            float baseAngle = (float)(effectiveElapsed * Math.Max(radPerMs, 0.038f));

            float angle = baseAngle + 0.11f * MathF.Sin(baseAngle - 0.6f);

            float rx = SpinRadius * (1.13f + 0.06f * MathF.Sin((float)(elapsed * 0.0031)));
            float ry = SpinRadius * (0.83f + 0.06f * MathF.Cos((float)(elapsed * 0.0027)));

            const float tilt = -0.45f; 
            float cosT = MathF.Cos(tilt);
            float sinT = MathF.Sin(tilt);

            float lx = MathF.Cos(angle) * rx;
            float ly = MathF.Sin(angle) * ry;
            float rotX = lx * cosT - ly * sinT;
            float rotY = lx * sinT + ly * cosT;

            float driftX = 3.4f * MathF.Sin((float)(elapsed * 0.0024)) + 1.1f * MathF.Cos((float)(elapsed * 0.0053));
            float driftY = 3.0f * MathF.Cos((float)(elapsed * 0.0021)) + 1.1f * MathF.Sin((float)(elapsed * 0.0049));

            return ClampPlayfield(note.StartPos + new Vec2(rotX + driftX, rotY + driftY));
        }

        if (note.Kind == OsuNoteKind.Slider && note.PathLength > 1 && note.End > note.Start)
        {
            double sliderDur = note.End - note.Start;
            double progress = Math.Clamp((time - note.Start) / sliderDur, 0.0, 1.0);
            Vec2 exactPos = SampleSliderPath(plan, in note, progress);

            float sinPi = MathF.Sin((float)(progress * Math.PI));
            float smoothWindow = sinPi * sinPi;

            double aheadProgress = Math.Clamp(progress + 0.15 * smoothWindow, 0.0, 1.0);
            Vec2 aheadPos = SampleSliderPath(plan, in note, aheadProgress);
            Vec2 basePos = Vec2.Lerp(exactPos, aheadPos, 0.52f * smoothWindow);

            float offX = basePos.X - exactPos.X;
            float offY = basePos.Y - exactPos.Y;
            float offDist = MathF.Sqrt(offX * offX + offY * offY);
            if (offDist > 12f && offDist > 1e-4f)
            {
                float scale = 12f / offDist;
                basePos = new Vec2(exactPos.X + offX * scale, exactPos.Y + offY * scale);
            }

            return ClampPlayfield(basePos);
        }

        return note.StartPos;
    }

    public static Vec2 ComputeEntryVelocity(OsuPlayPlan current, int index, float cursorArc = DefaultCursorArc) =>
        ComputeNodeFlowVelocity(current, index, cursorArc, isExit: false);

    public static Vec2 ComputeExitVelocity(OsuPlayPlan current, int index, float cursorArc = DefaultCursorArc) =>
        ComputeNodeFlowVelocity(current, index, cursorArc, isExit: true);

    static Vec2 ComputeNodeFlowVelocity(OsuPlayPlan current, int index, float cursorArc, bool isExit)
    {
        var notes = current.Notes;
        ref readonly var cur = ref notes[index];
        if (cur.Kind == OsuNoteKind.Spinner)
            return new Vec2(0, 0);

        Vec2 vIn = new Vec2(0, 0);
        if (isExit && cur.Kind == OsuNoteKind.Slider && cur.PathLength > 1 && cur.End > cur.Start)
        {
            int last = cur.PathStart + cur.PathLength - 1;
            Vec2 pPrev = current.PathPoints[last - 1];
            Vec2 pEnd = current.PathPoints[last];
            double stepDt = (cur.End - cur.Start) / (cur.PathLength - 1);
            if (stepDt > 0.5)
            {
                float invDt = 1f / (float)stepDt;
                vIn = new Vec2((pEnd.X - pPrev.X) * invDt, (pEnd.Y - pPrev.Y) * invDt);
            }
        }
        else if (index > 0)
        {
            ref readonly var prev = ref notes[index - 1];
            double dtIn = cur.Start - prev.End;
            if (dtIn > 1.0 && dtIn < 650.0)
            {
                float invDt = 1f / (float)dtIn;
                vIn = new Vec2((cur.StartPos.X - prev.EndPos.X) * invDt, (cur.StartPos.Y - prev.EndPos.Y) * invDt);
            }
        }

        Vec2 vOut = new Vec2(0, 0);
        if (!isExit && cur.Kind == OsuNoteKind.Slider && cur.PathLength > 1 && cur.End > cur.Start)
        {
            Vec2 p0 = current.PathPoints[cur.PathStart];
            Vec2 p1 = current.PathPoints[cur.PathStart + 1];
            double stepDt = (cur.End - cur.Start) / (cur.PathLength - 1);
            if (stepDt > 0.5)
            {
                float invDt = 1f / (float)stepDt;
                vOut = new Vec2((p1.X - p0.X) * invDt, (p1.Y - p0.Y) * invDt);
            }
        }
        else if (index + 1 < notes.Length)
        {
            ref readonly var next = ref notes[index + 1];
            double dtOut = next.Start - cur.End;
            if (dtOut > 1.0 && dtOut < 650.0)
            {
                float invDt = 1f / (float)dtOut;
                vOut = new Vec2((next.StartPos.X - cur.EndPos.X) * invDt, (next.StartPos.Y - cur.EndPos.Y) * invDt);
            }
        }

        float inMag = MathF.Sqrt(vIn.X * vIn.X + vIn.Y * vIn.Y);
        float outMag = MathF.Sqrt(vOut.X * vOut.X + vOut.Y * vOut.Y);

        float flowGain = Math.Clamp(0.88f + cursorArc * 1.15f, 0.85f, 1.12f);

        if (inMag > 0.05f && outMag > 0.05f)
        {
            Vec2 dirIn = new Vec2(vIn.X / inMag, vIn.Y / inMag);
            Vec2 dirOut = new Vec2(vOut.X / outMag, vOut.Y / outMag);
            float dot = dirIn.X * dirOut.X + dirIn.Y * dirOut.Y;

            if (dot < -0.62f)
            {
                Vec2 perp = new Vec2(-dirIn.Y, dirIn.X);
                float avgSpeed = (inMag + outMag) * 0.5f * flowGain * 1.04f;
                Vec2 loopVel = new Vec2(
                    (perp.X * 0.76f + dirOut.X * 0.24f) * avgSpeed,
                    (perp.Y * 0.76f + dirOut.Y * 0.24f) * avgSpeed);
                return ClampSpeed(loopVel, 3.15f);
            }
        }

        if (inMag > 0.05f && outMag > 0.05f)
        {
            Vec2 dirIn = new Vec2(vIn.X / inMag, vIn.Y / inMag);
            Vec2 dirOut = new Vec2(vOut.X / outMag, vOut.Y / outMag);
            Vec2 bisector = new Vec2(dirIn.X + dirOut.X, dirIn.Y + dirOut.Y);
            float bLen = MathF.Sqrt(bisector.X * bisector.X + bisector.Y * bisector.Y);

            if (bLen > 1e-4f)
            {
                float targetSpeed = (inMag * 0.48f + outMag * 0.52f) * flowGain;
                Vec2 smoothVel = new Vec2(
                    (bisector.X / bLen) * targetSpeed,
                    (bisector.Y / bLen) * targetSpeed);
                return ClampSpeed(smoothVel, 3.15f);
            }
        }

        Vec2 fallback = new Vec2(
            (vIn.X * 0.5f + vOut.X * 0.5f) * flowGain,
            (vIn.Y * 0.5f + vOut.Y * 0.5f) * flowGain);

        return ClampSpeed(fallback, 3.15f);
    }

    public static Vec2 MoveHermiteFlow(
        Vec2 p0,
        Vec2 v0,
        Vec2 p1,
        Vec2 v1,
        float rawT,
        double durationMs,
        double time,
        int seedIndex,
        float arcFactor = DefaultCursorArc,
        float maxOvershoot = DefaultOvershootPx)
    {
        float dt = (float)Math.Max(1.0, durationMs);

        float basePolish = Math.Clamp((dt - 130f) / 140f, 0f, 0.16f);
        float longGapBlend = basePolish + Math.Clamp((dt - 360f) / 240f, 0f, 0.42f);
        float smoothT = rawT * rawT * (3f - 2f * rawT);
        float u = rawT * (1f - longGapBlend) + smoothT * longGapBlend;

        float dx = p1.X - p0.X;
        float dy = p1.Y - p0.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);

        if (dist < 2.0f)
        {
            float swirlAngle = u * MathF.Tau + (seedIndex * 1.1f);
            float env = MathF.Sin(MathF.PI * u);
            float lx = MathF.Cos(swirlAngle) * (10.5f * env);
            float ly = MathF.Sin(swirlAngle) * (7.2f * env);
            const float tilt = -0.45f;
            float rotX = lx * MathF.Cos(tilt) - ly * MathF.Sin(tilt);
            float rotY = lx * MathF.Sin(tilt) + ly * MathF.Cos(tilt);

            return ClampPlayfield(new Vec2(
                p1.X + rotX,
                p1.Y + rotY));
        }

        Vec2 m0 = new Vec2(v0.X * dt, v0.Y * dt);
        Vec2 m1 = new Vec2(v1.X * dt, v1.Y * dt);

        float u2 = u * u;
        float u3 = u2 * u;
        float h00 = 2f * u3 - 3f * u2 + 1f;
        float h10 = u3 - 2f * u2 + u;
        float h01 = -2f * u3 + 3f * u2;
        float h11 = u3 - u2;

        float x = p0.X * h00 + m0.X * h10 + p1.X * h01 + m1.X * h11;
        float y = p0.Y * h00 + m0.Y * h10 + p1.Y * h01 + m1.Y * h11;

        return ClampPlayfield(new Vec2(x, y));
    }

    public static Vec2 MoveSmoothEntry(
        Vec2 p0,
        Vec2 v0,
        Vec2 p1,
        Vec2 v1,
        float t,
        double durationMs)
    {
        float dt = (float)Math.Max(1.0, durationMs);
        float u = Math.Clamp(t, 0f, 1f);

        Vec2 m0 = ClampVector(new Vec2(v0.X * dt, v0.Y * dt), 280f);
        Vec2 m1 = ClampVector(new Vec2(v1.X * dt, v1.Y * dt), 280f);

        float u2 = u * u;
        float u3 = u2 * u;
        float h00 = 2f * u3 - 3f * u2 + 1f;
        float h10 = u3 - 2f * u2 + u;
        float h01 = -2f * u3 + 3f * u2;
        float h11 = u3 - u2;

        float x = p0.X * h00 + m0.X * h10 + p1.X * h01 + m1.X * h11;
        float y = p0.Y * h00 + m0.Y * h10 + p1.Y * h01 + m1.Y * h11;

        return ClampPlayfield(new Vec2(x, y));
    }

    static Vec2 ClampVector(Vec2 v, float maxLen)
    {
        float mag = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (mag <= maxLen || mag < 1e-5f)
            return v;
        float scale = maxLen / mag;
        return new Vec2(v.X * scale, v.Y * scale);
    }

    public static Vec2 MicroTremor(double time, int seed) => new(0f, 0f);

    public static Vec2 ClampSpeed(Vec2 v, float maxPxPerMs)
    {
        float mag = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (mag <= maxPxPerMs || mag < 1e-5f)
            return v;
        float scale = maxPxPerMs / mag;
        return new Vec2(v.X * scale, v.Y * scale);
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

    static Vec2 ClampPlayfield(Vec2 p) =>
        new(Math.Clamp(p.X, 4f, 508f), Math.Clamp(p.Y, 4f, 380f));
}
