using Maniac.Core.Geometry;

namespace Maniac.Core.Osu;

public sealed class TabletSpringPhysics
{
    const float MaxSubStepMs = 1.5f;
    const float MaxFrameDtMs = 65.0f;

    readonly HumanHandBiomechanics biomechanics = new();

    Vec2 position = Vec2.PlayfieldCentre;
    Vec2 velocity = new Vec2(0, 0);
    float smoothedBeatMs = 260f;
    int lastBeatSeed = -1;
    bool initialized;

    float beatSensitivity = 1.0f;
    float penMaxSpeed = 3.15f;
    float swingPace = 1.0f;
    float postHitPause = 1.0f;

    public Vec2 Position => position;
    public Vec2 Velocity => velocity;
    public bool IsInitialized => initialized;

    public void Configure(float beatSensitivity, float penMaxSpeed, float swingPace, float postHitPause)
    {
        this.beatSensitivity = Math.Clamp(beatSensitivity, 0f, 2.0f);
        this.penMaxSpeed = Math.Clamp(penMaxSpeed, 2.0f, 4.2f);
        this.swingPace = Math.Clamp(swingPace, 0.65f, 1.45f);
        this.postHitPause = Math.Clamp(postHitPause, 0f, 1.80f);
    }

    public void Reset()
    {
        position = Vec2.PlayfieldCentre;
        velocity = new Vec2(0, 0);
        smoothedBeatMs = 260f;
        lastBeatSeed = -1;
        initialized = false;
        biomechanics.Reset();
    }

    public void SyncFromExternal(Vec2 externalPos, Vec2 externalVel)
    {
        position = externalPos;
        velocity = ClampSpeed(externalVel, Math.Max(3.2f, penMaxSpeed));
        initialized = true;
    }

    public void DecayIdle(double deltaMs)
    {
        if (double.IsFinite(deltaMs) && deltaMs > 0.0)
            biomechanics.DecayIdle((float)Math.Min(deltaMs, MaxFrameDtMs));
    }

    public Vec2 StepToNote(
        Vec2 segmentStart,
        Vec2 targetPos,
        double timeRemainingMs,
        double segmentDurationMs,
        double deltaMs,
        double time,
        int seedIndex,
        float cursorArc,
        float overshootPx,
        float aimSigmaPx) =>
        StepToNote(
            segmentStart,
            targetPos,
            nextTargetPos: null,
            timeRemainingMs,
            segmentDurationMs,
            nextSegmentDurationMs: 300.0,
            deltaMs,
            time,
            seedIndex,
            prevWasMissed: false,
            currentIsPlannedMiss: false,
            cursorArc,
            overshootPx,
            aimSigmaPx);

    public Vec2 StepToNote(
        Vec2 segmentStart,
        Vec2 targetPos,
        Vec2? nextTargetPos,
        double timeRemainingMs,
        double segmentDurationMs,
        double nextSegmentDurationMs,
        double deltaMs,
        double time,
        int seedIndex,
        bool prevWasMissed,
        bool currentIsPlannedMiss,
        float cursorArc,
        float overshootPx,
        float aimSigmaPx)
    {
        if (!initialized)
        {
            position = segmentStart;
            velocity = new Vec2(0, 0);
            initialized = true;
        }

        float dtTotal = ClampDt(deltaMs);
        if (dtTotal <= 0f)
            return position + XppenTabletKinematics.HoverJitter(time, seedIndex, aimSigmaPx);

        float dur = (float)Math.Max(12.0, segmentDurationMs);
        float nextDur = (float)Math.Max(12.0, nextSegmentDurationMs);
        float rem = (float)Math.Max(0.0, timeRemainingMs);
        float elapsed = Math.Max(0f, dur - rem);

        float segDx = targetPos.X - segmentStart.X;
        float segDy = targetPos.Y - segmentStart.Y;
        float segDist = MathF.Sqrt(segDx * segDx + segDy * segDy);

        if (seedIndex != lastBeatSeed)
        {
            lastBeatSeed = seedIndex;
            if (dur >= 65f && dur <= 700f)
            {
                float sampleBeat = Math.Clamp(dur, 85f, 540f);
                smoothedBeatMs = smoothedBeatMs * 0.72f + sampleBeat * 0.28f;
            }
        }
        float rawTempoBias = Math.Clamp((260f - smoothedBeatMs) / 180f, -1f, 1f);
        float tempoBias = Math.Clamp(rawTempoBias * beatSensitivity, -1.5f, 1.5f);

        uint hSeed = HashSeed(seedIndex);
        float randDelay = (hSeed & 0xFFFF) / 65535f;
        float randSpeed = ((hSeed >> 16) & 0xFFFF) / 65535f;

        float roughMoveMs = Math.Max(18f, dur * 0.85f);
        float roughProgress = Math.Clamp(elapsed / roughMoveMs, 0f, 1f);

        var bio = biomechanics.Evaluate(
            segmentStart,
            targetPos,
            nextTargetPos,
            segDist,
            dur,
            nextDur,
            roughProgress,
            dtTotal,
            time,
            seedIndex,
            prevWasMissed,
            currentIsPlannedMiss,
            aimSigmaPx);

        float speedSq = velocity.X * velocity.X + velocity.Y * velocity.Y;
        bool hasFreehandMomentum = speedSq > 0.08f || bio.FlowFactor > 0.45f;
        float gapWeight = Math.Clamp((dur - 110f) / 135f, 0f, 1f);
        float tempoDelayScale = Math.Clamp(1f - 0.30f * tempoBias, 0.25f, 1.65f);
        float postHitDelayMs = hasFreehandMomentum
            ? 0f
            : (26f + 32f * randDelay) * gapWeight * tempoDelayScale * postHitPause * bio.PauseMultiplier;

        if (elapsed < postHitDelayMs)
            return position + XppenTabletKinematics.HoverJitter(time, seedIndex, aimSigmaPx) + bio.MicroTremor;

        float availableMoveMs = Math.Max(18f, dur - postHitDelayMs);
        float speedVar = 0.88f + 0.24f * randSpeed;
        float tempoMoveScale = Math.Clamp(1f - 0.16f * tempoBias, 0.65f, 1.45f);
        float baseComfortMs = (88f + 8.8f * MathF.Sqrt(segDist)) * speedVar * tempoMoveScale * swingPace * bio.MoveDurationMultiplier;
        float comfortMoveMs = baseComfortMs * (1f - bio.FlowFactor) + availableMoveMs * bio.FlowFactor;
        float moveDurationMs = Math.Min(comfortMoveMs, availableMoveMs * (0.91f + 0.07f * bio.FlowFactor));

        float activeElapsed = elapsed - postHitDelayMs;
        float moveProgress = Math.Clamp(activeElapsed / Math.Max(1f, moveDurationMs), 0f, 1f);
        bool inSettledHold = activeElapsed >= moveDurationMs;
        Vec2 imperfectTarget = ComputeImperfectAimTarget(
            targetPos,
            segDist,
            moveProgress,
            seedIndex,
            aimSigmaPx * (1f - 0.25f * bio.FlowFactor));
        Vec2 aimTarget = imperfectTarget + bio.TargetOffset;

        float effectiveArc = cursorArc * bio.ArcMultiplier;
        float effectiveOvershoot = overshootPx * bio.OvershootMultiplier;

        float tau;
        float zeta;
        float activation;
        Vec2 wristForce;

        if (!inSettledHold)
        {
            float rampMs = Math.Clamp(moveDurationMs * 0.38f, 20f, 58f);
            float r = Math.Clamp(activeElapsed / rampMs, 0f, 1f);
            float smoothRamp = r * r * (3f - 2f * r);
            float baseFloor = Math.Clamp(0.13f + 0.05f * tempoBias + 0.65f * bio.FlowFactor, 0.08f, 0.95f);
            activation = hasFreehandMomentum ? 1.0f : (baseFloor + (1f - baseFloor) * smoothRamp);

            float moveRem = Math.Max(1f, moveDurationMs - activeElapsed);
            float baseTau = Math.Clamp(moveDurationMs * (0.26f - 0.04f * bio.FlowFactor), 15.5f, 46.0f);
            float endTighten = moveRem < 34f ? Math.Clamp((34f - moveRem) / 34f, 0f, 1f) : 0f;
            tau = baseTau * (1f - 0.18f * endTighten);

            if (rem < 24f)
            {
                float remFrac = Math.Clamp((24f - rem) / 24f, 0f, 1f);
                tau = Math.Min(tau, 19.5f - 5.0f * remFrac);
            }

            float jumpWeight = Math.Clamp((moveDurationMs - 85f) / 75f, 0f, 1f);
            float distWeight = Math.Clamp((segDist - 75f) / 165f, 0f, 1f);
            float underdamp = Math.Clamp(effectiveOvershoot / 21f, 0f, 0.24f) * jumpWeight * distWeight;
            zeta = Math.Clamp((0.97f + 0.05f * bio.FlowFactor) - underdamp, 0.74f, 1.04f);

            float omega = (1f / Math.Max(12.0f, tau)) * MathF.Sqrt(activation);
            wristForce = ComputeWristArcForce(
                segDx,
                segDy,
                segDist,
                moveProgress,
                omega,
                effectiveArc,
                seedIndex);
        }
        else
        {
            tau = 20.5f;
            zeta = 1.05f;
            activation = 1.0f;
            wristForce = new Vec2(0, 0);
        }

        float omegaN = (1f / Math.Max(12.0f, tau)) * MathF.Sqrt(activation);
        float k = omegaN * omegaN;
        float c = 2f * zeta * omegaN;
        float maxSpeed = penMaxSpeed * Math.Clamp(1f + 0.12f * tempoBias, 0.70f, 1.35f) * bio.SpeedMultiplier;

        int steps = Math.Max(1, (int)MathF.Ceiling(dtTotal / MaxSubStepMs));
        float h = dtTotal / steps;

        for (int s = 0; s < steps; s++)
        {
            float errX = aimTarget.X - position.X;
            float errY = aimTarget.Y - position.Y;

            float ax = k * errX - c * velocity.X + wristForce.X;
            float ay = k * errY - c * velocity.Y + wristForce.Y;

            velocity = new Vec2(velocity.X + ax * h, velocity.Y + ay * h);
            velocity = ClampSpeed(velocity, maxSpeed);
            position = new Vec2(position.X + velocity.X * h, position.Y + velocity.Y * h);
        }

        Vec2 flightWander = ComputeFlightWander(moveProgress, segDist, time, seedIndex, aimSigmaPx * (1f - 0.30f * bio.FlowFactor));
        float driftScale = inSettledHold ? 1.0f : (0.45f + 0.55f * moveProgress);
        return position
               + flightWander
               + XppenTabletKinematics.HoverJitter(time, seedIndex, aimSigmaPx) * driftScale
               + bio.MicroTremor;
    }

    public Vec2 StepSlider(
        OsuPlayPlan plan,
        int noteIndex,
        double time,
        double deltaMs,
        float cursorArc,
        float aimSigmaPx)
    {
        ref readonly var note = ref plan.Notes[noteIndex];
        float effectiveArc = cursorArc * (1f - 0.35f * biomechanics.Strain);
        Vec2 guideTarget = XppenTabletKinematics.ComputeSliderGuidePoint(
            plan,
            noteIndex,
            time,
            effectiveArc,
            aimSigmaPx);

        if (!initialized)
        {
            position = guideTarget;
            velocity = new Vec2(0, 0);
            initialized = true;
        }

        float dtTotal = ClampDt(deltaMs);
        if (dtTotal <= 0f)
            return position + XppenTabletKinematics.HoverJitter(time, noteIndex, aimSigmaPx);

        biomechanics.DecayIdle(dtTotal * 0.45f);

        float sliderTau = Math.Clamp(21.5f * swingPace, 16.0f, 29.0f);
        float omega = 1f / sliderTau;
        const float zeta = 0.97f;
        float k = omega * omega;
        float c = 2f * zeta * omega;

        int steps = Math.Max(1, (int)MathF.Ceiling(dtTotal / MaxSubStepMs));
        float h = dtTotal / steps;

        for (int s = 0; s < steps; s++)
        {
            float errX = guideTarget.X - position.X;
            float errY = guideTarget.Y - position.Y;

            float ax = k * errX - c * velocity.X;
            float ay = k * errY - c * velocity.Y;

            velocity = new Vec2(velocity.X + ax * h, velocity.Y + ay * h);
            velocity = ClampSpeed(velocity, penMaxSpeed);
            position = new Vec2(position.X + velocity.X * h, position.Y + velocity.Y * h);
        }

        Vec2 exactBall = XppenTabletKinematics.SampleSliderExact(plan, in note, time);
        Vec2 offsetFromBall = new Vec2(position.X - exactBall.X, position.Y - exactBall.Y);
        Vec2 safeOffset = ClampRadius(offsetFromBall, 33f);
        position = exactBall + safeOffset;

        return position + XppenTabletKinematics.HoverJitter(time, noteIndex, aimSigmaPx);
    }

    public Vec2 StepTarget(
        Vec2 targetPos,
        double deltaMs,
        float responseTauMs,
        float dampingRatio)
    {
        if (!initialized)
        {
            position = targetPos;
            velocity = new Vec2(0, 0);
            initialized = true;
            return position;
        }

        float dtTotal = ClampDt(deltaMs);
        if (dtTotal <= 0f)
            return position;

        float omega = 1f / Math.Max(8.0f, responseTauMs);
        float k = omega * omega;
        float c = 2f * Math.Clamp(dampingRatio, 0.5f, 1.3f) * omega;

        int steps = Math.Max(1, (int)MathF.Ceiling(dtTotal / MaxSubStepMs));
        float h = dtTotal / steps;

        for (int s = 0; s < steps; s++)
        {
            float errX = targetPos.X - position.X;
            float errY = targetPos.Y - position.Y;

            float ax = k * errX - c * velocity.X;
            float ay = k * errY - c * velocity.Y;

            velocity = new Vec2(velocity.X + ax * h, velocity.Y + ay * h);
            velocity = ClampSpeed(velocity, penMaxSpeed);
            position = new Vec2(position.X + velocity.X * h, position.Y + velocity.Y * h);
        }

        return position;
    }

    static Vec2 ComputeImperfectAimTarget(
        Vec2 exactTarget,
        float segDist,
        float moveProgress,
        int seedIndex,
        float aimSigmaPx)
    {
        if (segDist < 35f || aimSigmaPx <= 0.1f)
            return exactTarget;

        uint h = HashSeed(seedIndex ^ 0x6B41);
        float angle = ((h & 0xFFFF) / 65535f) * MathF.Tau;
        float magFrac = 0.45f + 0.55f * (((h >> 16) & 0xFFFF) / 65535f);

        float distScale = Math.Clamp((segDist - 35f) / 180f, 0.25f, 1.0f);
        float errorRadius = Math.Clamp(aimSigmaPx * 1.15f * magFrac * distScale, 1.5f, 11.5f);

        float fadeOut = moveProgress <= 0.58f
            ? 1.0f
            : 1.0f - Math.Clamp((moveProgress - 0.58f) / 0.42f, 0f, 1f);
        float smoothFade = fadeOut * fadeOut * (3f - 2f * fadeOut);

        return new Vec2(
            exactTarget.X + MathF.Cos(angle) * errorRadius * smoothFade,
            exactTarget.Y + MathF.Sin(angle) * errorRadius * smoothFade);
    }

    static Vec2 ComputeFlightWander(
        float moveProgress,
        float segDist,
        double time,
        int seedIndex,
        float aimSigmaPx)
    {
        if (segDist < 30f || moveProgress <= 0f || moveProgress >= 1f)
            return new Vec2(0, 0);

        float envelope = MathF.Sin(MathF.PI * moveProgress);
        float distScale = Math.Clamp(segDist / 220f, 0.3f, 1.15f);
        float amp = Math.Clamp(1.4f + aimSigmaPx * 0.42f, 1.2f, 4.8f) * distScale * envelope;

        float phase = seedIndex * 2.17f;
        float t = (float)time;
        float wx = amp * (0.62f * MathF.Sin(t * 0.0085f + phase) + 0.38f * MathF.Cos(t * 0.017f + phase * 1.4f));
        float wy = amp * (0.62f * MathF.Cos(t * 0.0078f + phase * 1.2f) + 0.38f * MathF.Sin(t * 0.015f + phase * 0.8f));

        return new Vec2(wx, wy);
    }

    static Vec2 ComputeWristArcForce(
        float segDx,
        float segDy,
        float segDist,
        float moveProgress,
        float omega,
        float cursorArc,
        int seedIndex)
    {
        if (segDist < 40f || cursorArc <= 1e-4f)
            return new Vec2(0, 0);

        uint h = HashSeed(seedIndex ^ 0x2F91);
        float r1 = ((h & 0xFFFF) / 32768f) - 1f;

        float arcSign = (seedIndex & 1) == 0 ? 1f : -1f;
        if (MathF.Abs(r1) > 0.68f)
            arcSign = -arcSign;

        float invDist = 1f / segDist;
        float perpX = -segDy * invDist;
        float perpY = segDx * invDist;

        float accelWindow = moveProgress < 0.70f
            ? MathF.Sin(MathF.PI * (moveProgress / 0.70f))
            : 0f;

        float distScale = Math.Clamp((segDist - 40f) / 160f, 0.2f, 1.0f);
        float forceMag = segDist * cursorArc * 2.3f * omega * omega * distScale * (0.65f + 0.70f * MathF.Abs(r1)) * arcSign * accelWindow;

        return new Vec2(perpX * forceMag, perpY * forceMag);
    }

    static uint HashSeed(int seed)
    {
        uint h = (uint)(seed * 747796405 + 2891336453);
        return ((h >> 16) ^ h) * 0x45d9f3b;
    }

    static float ClampDt(double deltaMs)
    {
        if (double.IsNaN(deltaMs) || double.IsInfinity(deltaMs) || deltaMs <= 0.0)
            return 0f;
        return (float)Math.Min(deltaMs, MaxFrameDtMs);
    }

    static Vec2 ClampSpeed(Vec2 v, float maxSpeed)
    {
        float mag = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (mag <= maxSpeed || mag < 1e-5f)
            return v;
        float scale = maxSpeed / mag;
        return new Vec2(v.X * scale, v.Y * scale);
    }

    static Vec2 ClampRadius(Vec2 delta, float maxRadius)
    {
        float mag = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
        if (mag <= maxRadius || mag < 1e-5f)
            return delta;
        float scale = maxRadius / mag;
        return new Vec2(delta.X * scale, delta.Y * scale);
    }
}
