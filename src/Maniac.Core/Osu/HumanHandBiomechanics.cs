using Maniac.Core.Geometry;

namespace Maniac.Core.Osu;

public readonly record struct BiomechanicalStepOutput(
    float FlowFactor,
    float Strain,
    float Panic,
    float PauseMultiplier,
    float MoveDurationMultiplier,
    float SpeedMultiplier,
    float ArcMultiplier,
    float OvershootMultiplier,
    Vec2 TargetOffset,
    Vec2 MicroTremor);

public sealed class HumanHandBiomechanics
{
    float strain;
    float panic;
    int lastEvaluatedNote = -1;
    Vec2 activeMissSlip = new Vec2(0, 0);
    Vec2 panicJerkImpulse = new Vec2(0, 0);

    public float Strain => strain;
    public float Panic => panic;

    public void Reset()
    {
        strain = 0f;
        panic = 0f;
        lastEvaluatedNote = -1;
        activeMissSlip = new Vec2(0, 0);
        panicJerkImpulse = new Vec2(0, 0);
    }

    public void DecayIdle(float deltaMs)
    {
        if (deltaMs <= 0f)
            return;

        float relaxAlpha = 1f - MathF.Exp(-deltaMs / 1800f);
        strain *= (1f - relaxAlpha);

        float panicDecay = 1f - MathF.Exp(-deltaMs / 260f);
        panic *= (1f - panicDecay);
    }

    public BiomechanicalStepOutput Evaluate(
        Vec2 segmentStart,
        Vec2 targetPos,
        Vec2? nextTargetPos,
        float segDist,
        float segDurMs,
        float nextSegDurMs,
        float moveProgress,
        float deltaMs,
        double time,
        int noteIndex,
        bool prevWasMissed,
        bool currentIsPlannedMiss,
        float aimSigmaPx)
    {

        if (noteIndex != lastEvaluatedNote)
        {
            lastEvaluatedNote = noteIndex;
            OnNoteTransition(
                segmentStart,
                targetPos,
                segDist,
                noteIndex,
                prevWasMissed,
                currentIsPlannedMiss,
                aimSigmaPx);
        }

        if (deltaMs > 0f)
        {
            float clampedDt = Math.Min(deltaMs, 65f);
            float instantNps = 1000f / Math.Clamp(segDurMs, 45f, 650f);
            float reqSpeed = segDist / Math.Max(22f, segDurMs);

            float densityLoad = Math.Clamp((instantNps - 5.2f) / 6.5f, 0f, 1.25f);
            float speedLoad = Math.Clamp((reqSpeed - 1.15f) / 1.85f, 0f, 1.25f);
            float targetStrain = Math.Clamp(MathF.Max(densityLoad, speedLoad * 0.9f), 0f, 1f);

            float tauStrain = targetStrain > strain ? 1350f : 2200f;
            float alphaStrain = 1f - MathF.Exp(-clampedDt / tauStrain);
            strain += (targetStrain - strain) * alphaStrain;

            float alphaPanic = 1f - MathF.Exp(-clampedDt / 310f);
            panic *= (1f - alphaPanic);
            if (panic < 0.005f)
                panic = 0f;
        }


        float flowFactor = ComputeFlowFactor(
            segmentStart,
            targetPos,
            nextTargetPos,
            segDist,
            segDurMs,
            nextSegDurMs);

        float dx = targetPos.X - segmentStart.X;
        float dy = targetPos.Y - segmentStart.Y;
        float angle = segDist > 5f ? MathF.Atan2(dy, dx) : -0.58f;
        float wristAxisAlignment = MathF.Cos(2f * (angle - (-0.58f)));
        float pivotWeight = Math.Clamp((segDist - 35f) / 150f, 0f, 1f);

        float pauseMult = (1f - 0.88f * flowFactor)
                          * (1f - 0.18f * strain)
                          * (panic > 0.05f ? (1f - 0.35f * panic) : 1f);

        float moveDurMult = (1f + 0.10f * flowFactor)
                            * (1f - 0.05f * wristAxisAlignment * pivotWeight);

        float speedMult = (1f + 0.06f * wristAxisAlignment * pivotWeight)
                          * (1f + 0.05f * strain)
                          * (1f + 0.08f * panic);

        float arcMult = (1f - 0.42f * strain)
                        * (1f + 0.14f * wristAxisAlignment * pivotWeight)
                        * (1f - 0.25f * flowFactor);

        float overshootMult = (1f - 0.72f * flowFactor)
                              * (1f - 0.28f * strain)
                              * (1f + 0.35f * panic);

        Vec2 targetOffset = new Vec2(0, 0);

        if (flowFactor > 0.02f && nextTargetPos is Vec2 nextPos)
        {
            Vec2 chordVec = new Vec2(nextPos.X - segmentStart.X, nextPos.Y - segmentStart.Y);
            float chordLen = MathF.Sqrt(chordVec.X * chordVec.X + chordVec.Y * chordVec.Y);
            if (chordLen > 8f)
            {

                float leadScale = Math.Min(12.0f, chordLen * 0.08f) * flowFactor * (1f - 0.55f * moveProgress);
                targetOffset = new Vec2(
                    targetOffset.X + (chordVec.X / chordLen) * leadScale,
                    targetOffset.Y + (chordVec.Y / chordLen) * leadScale);
            }
        }

        if (currentIsPlannedMiss)
        {
            float slipRamp = Math.Clamp(0.35f + 0.65f * moveProgress, 0f, 1f);
            targetOffset = new Vec2(
                targetOffset.X + activeMissSlip.X * slipRamp,
                targetOffset.Y + activeMissSlip.Y * slipRamp);
        }

        if (panic > 0.02f)
        {
            float panicEnv = MathF.Sin(MathF.PI * Math.Clamp(moveProgress, 0f, 1f)) * panic;
            targetOffset = new Vec2(
                targetOffset.X + panicJerkImpulse.X * panicEnv,
                targetOffset.Y + panicJerkImpulse.Y * panicEnv);
        }

        Vec2 microTremor = ComputeGripTremor(time, noteIndex, strain, panic, aimSigmaPx);

        return new BiomechanicalStepOutput(
            FlowFactor: flowFactor,
            Strain: strain,
            Panic: panic,
            PauseMultiplier: Math.Clamp(pauseMult, 0.05f, 1.5f),
            MoveDurationMultiplier: Math.Clamp(moveDurMult, 0.78f, 1.25f),
            SpeedMultiplier: Math.Clamp(speedMult, 0.82f, 1.25f),
            ArcMultiplier: Math.Clamp(arcMult, 0.35f, 1.35f),
            OvershootMultiplier: Math.Clamp(overshootMult, 0.15f, 1.65f),
            TargetOffset: targetOffset,
            MicroTremor: microTremor);
    }

    void OnNoteTransition(
        Vec2 segmentStart,
        Vec2 targetPos,
        float segDist,
        int noteIndex,
        bool prevWasMissed,
        bool currentIsPlannedMiss,
        float aimSigmaPx)
    {
        uint h = HashSeed(noteIndex ^ 0x4A73);
        float r1 = (h & 0xFFFF) / 65535f;
        float r2 = ((h >> 16) & 0xFFFF) / 65535f;

        if (prevWasMissed)
        {
            panic = 1.0f;
            float angle = r1 * MathF.Tau;
            float jerkMag = Math.Clamp(8.0f + aimSigmaPx * 1.4f, 8.0f, 20.0f) * (0.7f + 0.6f * r2);
            panicJerkImpulse = new Vec2(MathF.Cos(angle) * jerkMag, MathF.Sin(angle) * jerkMag);
        }

        if (currentIsPlannedMiss)
        {
            float dx = targetPos.X - segmentStart.X;
            float dy = targetPos.Y - segmentStart.Y;
            float slipAngle = segDist > 10f
                ? MathF.Atan2(dy, dx) + (r1 - 0.5f) * 1.6f
                : r1 * MathF.Tau;
            float slipDist = Math.Clamp(11.0f + aimSigmaPx * 1.35f, 11.0f, 22.0f) * (0.8f + 0.4f * r2);
            activeMissSlip = new Vec2(MathF.Cos(slipAngle) * slipDist, MathF.Sin(slipAngle) * slipDist);
        }
        else
        {
            activeMissSlip = new Vec2(0, 0);
        }
    }

    static float ComputeFlowFactor(
        Vec2 segmentStart,
        Vec2 targetPos,
        Vec2? nextTargetPos,
        float segDist,
        float segDurMs,
        float nextSegDurMs)
    {

        if (segDurMs > 155f || segDist > 145f)
            return 0f;

        float timeTightness = Math.Clamp((155f - segDurMs) / 75f, 0f, 1f);
        float distTightness = Math.Clamp((145f - segDist) / 95f, 0f, 1f);
        float currentFlow = timeTightness * (0.45f + 0.55f * distTightness);
        float nextFlow = 0f;
        if (nextTargetPos is Vec2 nextPos && nextSegDurMs <= 165f)
        {
            float ndx = nextPos.X - targetPos.X;
            float ndy = nextPos.Y - targetPos.Y;
            float nextDist = MathF.Sqrt(ndx * ndx + ndy * ndy);
            if (nextDist <= 150f)
            {
                float nTime = Math.Clamp((165f - nextSegDurMs) / 80f, 0f, 1f);
                float nDist = Math.Clamp((150f - nextDist) / 95f, 0f, 1f);
                nextFlow = nTime * (0.45f + 0.55f * nDist);
            }
        }

        return Math.Clamp(currentFlow * (0.40f + 0.60f * nextFlow), 0f, 1f);
    }

    static Vec2 ComputeGripTremor(
        double time,
        int seed,
        float strain,
        float panic,
        float aimSigmaPx)
    {
        float intensity = Math.Clamp(strain * 0.85f + panic * 0.65f, 0f, 1.2f);
        if (intensity <= 0.05f)
            return new Vec2(0, 0);

        float amp = Math.Clamp(0.45f + aimSigmaPx * 0.14f, 0.4f, 1.65f) * intensity;
        float t = (float)time;
        float phase = seed * 3.13f;
        float tx = amp * (0.60f * MathF.Sin(t * 0.095f + phase) + 0.40f * MathF.Cos(t * 0.148f + phase * 1.3f));
        float ty = amp * (0.60f * MathF.Cos(t * 0.088f + phase * 1.1f) + 0.40f * MathF.Sin(t * 0.137f + phase * 0.8f));
        return new Vec2(tx, ty);
    }

    static uint HashSeed(int seed)
    {
        uint h = (uint)(seed * 747796405 + 2891336453);
        return ((h >> 16) ^ h) * 0x45d9f3b;
    }
}
