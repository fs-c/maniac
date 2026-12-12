using Maniac.Core.Geometry;
using Maniac.Core.Input;

namespace Maniac.Core.Osu;

public interface IMousePositionProvider
{
    bool TryGetMousePosition(out Vec2 pos);
}

public sealed class OsuDriver
{
    public const float SpinRadius = 50;
    public const float SpinRadPerMs = 0.036f;

    public bool HumanizeCursor { get; set; } = true;
    public bool FreeCursorWhenIdle { get; set; } = true;

    readonly TabletSpringPhysics physics = new();

    float cursorArc = 0.056f;
    float overshootPx = 4.1f;
    float aimSigmaPx = 5.3f;
    float spinRadPerMs = SpinRadPerMs;

    OsuPlayPlan? plan;
    bool[] plannedMisses = [];
    int noteCursor;
    int buttonCursor;
    int applied;
    int lastingIndex = -1;
    double lastTime = double.NegativeInfinity;
    double lastCaptureTime = double.NegativeInfinity;
    bool playing;
    readonly int[] holdCount = new int[2];
    readonly bool[] held = new bool[2];
    float lastX = Vec2.PlayfieldCentre.X;
    float lastY = Vec2.PlayfieldCentre.Y;
    Vec2 idleAnchor = Vec2.PlayfieldCentre;
    Vec2 idleVelocity = new Vec2(0, 0);
    bool hasIdleAnchor;
    bool anchorLocked;

    public int Applied => applied;
    public int Total => plan?.Notes.Length ?? 0;

    public void ApplyParams(OsuHumanParams p)
    {
        cursorArc = (float)p.CursorArc;
        overshootPx = (float)p.Overshoot;
        aimSigmaPx = (float)p.AimSigma0;
        spinRadPerMs = p.SpinRadPerMs;

        physics.Configure(
            beatSensitivity: (float)p.BeatSensitivity,
            penMaxSpeed: (float)p.PenMaxSpeed,
            swingPace: (float)p.SwingPace,
            postHitPause: (float)p.PostHitPause);
    }

    public void Load(OsuPlayPlan playPlan)
    {
        plan = playPlan;
        plannedMisses = BuildPlannedMissMap(playPlan);
        noteCursor = 0;
        buttonCursor = 0;
        applied = 0;
        lastingIndex = -1;
        lastTime = double.NegativeInfinity;
        lastCaptureTime = double.NegativeInfinity;
        playing = false;
        Array.Clear(holdCount);
        Array.Clear(held);
        lastX = Vec2.PlayfieldCentre.X;
        lastY = Vec2.PlayfieldCentre.Y;
        idleAnchor = Vec2.PlayfieldCentre;
        idleVelocity = new Vec2(0, 0);
        hasIdleAnchor = false;
        anchorLocked = false;
        physics.Reset();
    }

    public void Unload(IInputSink sink)
    {
        ReleaseButtons(sink);
        plan = null;
        plannedMisses = [];
        noteCursor = 0;
        buttonCursor = 0;
        applied = 0;
        lastingIndex = -1;
        lastTime = double.NegativeInfinity;
        lastCaptureTime = double.NegativeInfinity;
        playing = false;
        idleVelocity = new Vec2(0, 0);
        hasIdleAnchor = false;
        anchorLocked = false;
        physics.Reset();
    }

    static bool[] BuildPlannedMissMap(OsuPlayPlan playPlan)
    {
        var notes = playPlan.Notes;
        var events = playPlan.ButtonEvents;
        if (notes.Length == 0 || events.Length == 0)
            return [];

        var misses = new bool[notes.Length];
        int evIdx = 0;

        for (int i = 0; i < notes.Length; i++)
        {
            ref readonly var note = ref notes[i];
            if (note.Kind == OsuNoteKind.Spinner)
                continue;

            double windowStart = note.Start - 115.0;
            double windowEnd = note.Start + 115.0;

            while (evIdx < events.Length && events[evIdx].Time < windowStart)
                evIdx++;

            bool hasPress = false;
            for (int j = evIdx; j < events.Length && events[j].Time <= windowEnd; j++)
            {
                if (events[j].Down)
                {
                    hasPress = true;
                    break;
                }
            }

            misses[i] = !hasPress;
        }

        return misses;
    }

    bool IsPlannedMiss(int index) =>
        index >= 0 && index < plannedMisses.Length && plannedMisses[index];

    public void Tick(double time, IInputSink sink, bool play)
    {
        var current = plan;
        if (current == null)
            return;

        bool seeked = time + 1 < lastTime;
        double deltaMs = double.IsFinite(lastTime) && !seeked ? Math.Max(0.0, time - lastTime) : 0.0;
        lastTime = time;

        if (!play)
        {
            playing = false;
            anchorLocked = false;
            ReleaseButtons(sink);
            CaptureLiveMouse(sink, time);
            if (hasIdleAnchor)
                physics.SyncFromExternal(idleAnchor, idleVelocity);
            return;
        }

        if (!playing || seeked)
            Seek(current, time, sink, clearIdleAnchor: seeked);

        playing = true;
        AdvanceNotes(current, time);
        applied = noteCursor;
        if (TryGetPosition(current, time, deltaMs, sink, out Vec2 pos))
        {
            if (!anchorLocked)
            {
                hasIdleAnchor = false;
                idleVelocity = new Vec2(0, 0);
            }
            lastX = pos.X;
            lastY = pos.Y;
            sink.MoveMouse(pos.X, pos.Y);
        }
        AdvanceButtons(current, time, sink);
    }

    public void SnapTo(double time, IInputSink sink, bool play)
    {
        var current = plan;
        if (current == null)
            return;

        lastTime = time;
        playing = play;
        Seek(current, time, sink);
        AdvanceNotes(current, time);
        applied = noteCursor;
        if (!play)
        {
            CaptureLiveMouse(sink, time);
            if (hasIdleAnchor)
                physics.SyncFromExternal(idleAnchor, idleVelocity);
            return;
        }

        if (TryGetPosition(current, time, 0.0, sink, out Vec2 pos))
        {
            if (!anchorLocked)
            {
                hasIdleAnchor = false;
                idleVelocity = new Vec2(0, 0);
            }
            lastX = pos.X;
            lastY = pos.Y;
            sink.MoveMouse(pos.X, pos.Y);
        }
        SyncButton(sink, 0);
        SyncButton(sink, 1);
    }

    void CaptureLiveMouse(IInputSink sink, double time)
    {
        if (sink is not IMousePositionProvider provider || !provider.TryGetMousePosition(out Vec2 live))
            return;

        double dt = time - lastCaptureTime;
        if (hasIdleAnchor && dt > 0.1 && dt < 100.0)
        {
            float invDt = 1f / (float)dt;
            Vec2 rawVel = new Vec2((live.X - idleAnchor.X) * invDt, (live.Y - idleAnchor.Y) * invDt);
            rawVel = ClampSpeed(rawVel, 3.4f);
            idleVelocity = new Vec2(
                idleVelocity.X * 0.45f + rawVel.X * 0.55f,
                idleVelocity.Y * 0.45f + rawVel.Y * 0.55f);
        }
        else if (!hasIdleAnchor || dt >= 100.0)
        {
            idleVelocity = new Vec2(0, 0);
        }

        idleAnchor = live;
        lastCaptureTime = time;
        hasIdleAnchor = true;
    }

    void Seek(OsuPlayPlan current, double time, IInputSink sink, bool clearIdleAnchor = true)
    {
        ReleaseButtons(sink);
        noteCursor = 0;
        buttonCursor = 0;
        lastingIndex = -1;
        anchorLocked = false;
        physics.Reset();
        if (clearIdleAnchor)
        {
            hasIdleAnchor = false;
            idleVelocity = new Vec2(0, 0);
            lastCaptureTime = double.NegativeInfinity;
        }
        AdvanceNotes(current, time);
        while (buttonCursor < current.ButtonEvents.Length && current.ButtonEvents[buttonCursor].Time <= time)
        {
            ref readonly var e = ref current.ButtonEvents[buttonCursor];
            if (e.Down)
                holdCount[e.Button]++;
            else if (holdCount[e.Button] > 0)
                holdCount[e.Button]--;
            buttonCursor++;
        }
    }

    void AdvanceNotes(OsuPlayPlan current, double time)
    {
        var notes = current.Notes;
        while (noteCursor < notes.Length && notes[noteCursor].Start <= time)
        {
            if (notes[noteCursor].IsLasting)
                lastingIndex = noteCursor;
            noteCursor++;
        }

        if (lastingIndex >= 0 && time > notes[lastingIndex].End)
            lastingIndex = -1;
    }

    void AdvanceButtons(OsuPlayPlan current, double time, IInputSink sink)
    {
        var events = current.ButtonEvents;
        while (buttonCursor < events.Length && events[buttonCursor].Time <= time)
        {
            ref readonly var e = ref events[buttonCursor];
            if (e.Down)
                holdCount[e.Button]++;
            else if (holdCount[e.Button] > 0)
                holdCount[e.Button]--;
            buttonCursor++;
        }

        SyncButton(sink, 0);
        SyncButton(sink, 1);
    }

    void SyncButton(IInputSink sink, int button)
    {
        bool want = holdCount[button] > 0;
        if (held[button] == want)
            return;
        held[button] = want;
        if (want)
            sink.Press(button);
        else
            sink.Release(button);
    }

    void ReleaseButtons(IInputSink sink)
    {
        holdCount[0] = 0;
        holdCount[1] = 0;
        if (held[0])
        {
            held[0] = false;
            sink.Release(0);
        }

        if (held[1])
        {
            held[1] = false;
            sink.Release(1);
        }
    }

    bool TryGetPosition(OsuPlayPlan current, double time, double deltaMs, IInputSink sink, out Vec2 pos)
    {
        var notes = current.Notes;
        if (notes.Length == 0)
        {
            pos = Vec2.PlayfieldCentre;
            return false;
        }

        if (lastingIndex >= 0)
        {
            anchorLocked = false;
            ref readonly var lasting = ref notes[lastingIndex];
            if (time <= lasting.End)
            {
                if (!HumanizeCursor)
                {
                    pos = FollowInternal(current, lastingIndex, time, humanize: false, spinRadPerMs, cursorArc, aimSigmaPx);
                    return true;
                }

                if (lasting.Kind == OsuNoteKind.Spinner)
                {
                    Vec2 spinTarget = XppenTabletKinematics.EvaluateSpinner(in lasting, time, humanize: true, spinRadPerMs);
                    pos = physics.StepTarget(spinTarget, deltaMs, responseTauMs: 8.5f, dampingRatio: 0.96f);
                    return true;
                }

                if (lasting.Kind == OsuNoteKind.Slider)
                {
                    pos = physics.StepSlider(current, lastingIndex, time, deltaMs, cursorArc, aimSigmaPx);
                    return true;
                }

                pos = lasting.StartPos;
                return true;
            }
        }

        if (!HumanizeCursor)
            return TryGetLinearPosition(notes, time, sink, out pos);

        int prev = noteCursor - 1;

        if (noteCursor >= notes.Length)
        {
            anchorLocked = false;
            physics.DecayIdle(deltaMs);
            if (prev >= 0)
            {
                ref readonly var lastNote = ref notes[prev];
                double sinceEnd = time - lastNote.End;
                if (sinceEnd >= 0 && sinceEnd <= 85.0)
                {
                    pos = physics.StepTarget(lastNote.EndPos, deltaMs, responseTauMs: 28.0f, dampingRatio: 1.05f)
                          + XppenTabletKinematics.HoverJitter(time, prev, aimSigmaPx);
                    return true;
                }
            }

            if (FreeCursorWhenIdle)
            {
                CaptureLiveMouse(sink, time);
                if (hasIdleAnchor)
                    physics.SyncFromExternal(idleAnchor, idleVelocity);
                pos = hasIdleAnchor ? idleAnchor : (prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre);
                return false;
            }

            pos = prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre;
            return true;
        }

        ref readonly var next = ref notes[noteCursor];
        Vec2? afterNextPos = noteCursor + 1 < notes.Length ? notes[noteCursor + 1].StartPos : null;
        double afterNextDur = noteCursor + 1 < notes.Length
            ? Math.Max(1.0, notes[noteCursor + 1].Start - next.End)
            : 300.0;

        double prevEndTime = prev >= 0 ? notes[prev].End : double.NegativeInfinity;
        Vec2 prevEndPos = prev >= 0 ? notes[prev].EndPos : (hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre);

        if (prev < 0)
        {
            double introStart = next.Start - 500.0;
            if (time < introStart)
            {
                anchorLocked = false;
                if (FreeCursorWhenIdle)
                {
                    CaptureLiveMouse(sink, time);
                    if (hasIdleAnchor)
                        physics.SyncFromExternal(idleAnchor, idleVelocity);
                    pos = hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre;
                    return false;
                }

                pos = Vec2.PlayfieldCentre;
                return true;
            }

            if (!hasIdleAnchor)
                CaptureLiveMouse(sink, time);

            Vec2 startFrom = hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre;
            Vec2 startVel = hasIdleAnchor ? idleVelocity : new Vec2(0, 0);
            if (!anchorLocked)
            {
                physics.SyncFromExternal(startFrom, startVel);
                if (hasIdleAnchor)
                    anchorLocked = true;
            }

            double introDur = Math.Max(1.0, next.Start - introStart);
            double introRem = Math.Max(0.0, next.Start - time);
            pos = physics.StepToNote(
                startFrom,
                next.StartPos,
                afterNextPos,
                introRem,
                introDur,
                afterNextDur,
                deltaMs,
                time,
                noteCursor,
                prevWasMissed: false,
                currentIsPlannedMiss: IsPlannedMiss(noteCursor),
                cursorArc * 0.70f,
                overshootPx * 0.45f,
                aimSigmaPx);
            return true;
        }

        double gap = next.Start - prevEndTime;
        bool isBreak = gap > 650.0 && next.MoveStart > prevEndTime + 110.0;

        if (isBreak)
        {
            physics.DecayIdle(deltaMs);
            const double settleMs = 85.0;
            double sincePrev = time - prevEndTime;

            if (sincePrev >= 0 && sincePrev <= settleMs)
            {
                anchorLocked = false;
                pos = physics.StepTarget(prevEndPos, deltaMs, responseTauMs: 26.0f, dampingRatio: 1.05f)
                      + XppenTabletKinematics.HoverJitter(time, prev, aimSigmaPx);
                return true;
            }

            double resumeStart = Math.Max(next.MoveStart, next.Start - 500.0);

            if (time < resumeStart)
            {
                anchorLocked = false;
                if (FreeCursorWhenIdle)
                {
                    CaptureLiveMouse(sink, time);
                    if (hasIdleAnchor)
                        physics.SyncFromExternal(idleAnchor, idleVelocity);
                    pos = hasIdleAnchor ? idleAnchor : prevEndPos;
                    return false;
                }

                pos = prevEndPos + XppenTabletKinematics.HoverJitter(time, prev, aimSigmaPx);
                return true;
            }

            if (!hasIdleAnchor)
                CaptureLiveMouse(sink, time);

            Vec2 breakFrom = hasIdleAnchor ? idleAnchor : prevEndPos;
            Vec2 breakVel = hasIdleAnchor ? idleVelocity : new Vec2(0, 0);
            if (!anchorLocked)
            {
                physics.SyncFromExternal(breakFrom, breakVel);
                if (hasIdleAnchor)
                    anchorLocked = true;
            }

            double resumeDur = Math.Max(1.0, next.Start - resumeStart);
            double resumeRem = Math.Max(0.0, next.Start - time);
            pos = physics.StepToNote(
                breakFrom,
                next.StartPos,
                afterNextPos,
                resumeRem,
                resumeDur,
                afterNextDur,
                deltaMs,
                time,
                noteCursor,
                prevWasMissed: false,
                currentIsPlannedMiss: IsPlannedMiss(noteCursor),
                cursorArc * 0.70f,
                overshootPx * 0.45f,
                aimSigmaPx);
            return true;
        }

        anchorLocked = false;
        hasIdleAnchor = false;
        idleVelocity = new Vec2(0, 0);

        double segDur = Math.Max(1.0, next.Start - prevEndTime);
        double remMs = Math.Max(0.0, next.Start - time);
        pos = physics.StepToNote(
            prevEndPos,
            next.StartPos,
            afterNextPos,
            remMs,
            segDur,
            afterNextDur,
            deltaMs,
            time,
            noteCursor,
            prevWasMissed: IsPlannedMiss(prev),
            currentIsPlannedMiss: IsPlannedMiss(noteCursor),
            cursorArc,
            overshootPx,
            aimSigmaPx);
        return true;
    }

    bool TryGetLinearPosition(OsuNote[] notes, double time, IInputSink sink, out Vec2 pos)
    {
        int prev = noteCursor - 1;
        double prevDoneTime = double.NegativeInfinity;

        if (prev >= 0)
        {
            anchorLocked = false;
            ref readonly var prevNote = ref notes[prev];
            if (prevNote.IsLasting)
            {
                prevDoneTime = prevNote.End;
            }
            else
            {
                double gapToNext = noteCursor < notes.Length
                    ? Math.Max(0, notes[noteCursor].Start - prevNote.Start)
                    : OsuPlanBuilder.KeyUpDelay;
                double pause = Math.Min(OsuPlanBuilder.KeyUpDelay, gapToNext * 0.35);
                prevDoneTime = prevNote.Start + pause;

                if (time <= prevDoneTime)
                {
                    pos = prevNote.StartPos;
                    return true;
                }
            }
        }

        if (noteCursor >= notes.Length)
        {
            anchorLocked = false;
            pos = prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre;
            return !FreeCursorWhenIdle;
        }

        ref readonly var next = ref notes[noteCursor];
        double departTime = Math.Max(next.MoveStart, prevDoneTime);
        if (departTime >= next.Start - 1.0)
            departTime = prevDoneTime < next.Start ? prevDoneTime : next.Start - 1.0;

        if (time < departTime || next.Start <= departTime)
        {
            anchorLocked = false;
            if (FreeCursorWhenIdle)
            {
                CaptureLiveMouse(sink, time);
                pos = hasIdleAnchor ? idleAnchor : (prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre);
                return false;
            }

            pos = prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre;
            return true;
        }

        if (prev < 0)
        {
            if (!hasIdleAnchor)
                CaptureLiveMouse(sink, time);
            if (hasIdleAnchor)
                anchorLocked = true;
        }

        Vec2 from = hasIdleAnchor ? idleAnchor : (prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre);
        float rawT = Math.Clamp((float)((time - departTime) / (next.Start - departTime)), 0f, 1f);
        float tLinear = 1f - (1f - rawT) * (1f - rawT);
        pos = Vec2.Lerp(from, next.StartPos, tLinear);
        return true;
    }

    static Vec2 ClampSpeed(Vec2 v, float maxPxPerMs)
    {
        float mag = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        if (mag <= maxPxPerMs || mag < 1e-5f)
            return v;
        float scale = maxPxPerMs / mag;
        return new Vec2(v.X * scale, v.Y * scale);
    }

    public static Vec2 Follow(OsuPlayPlan plan, in OsuNote note, double time) =>
        Follow(plan, in note, time, humanize: false, SpinRadPerMs);

    public static Vec2 Follow(OsuPlayPlan plan, in OsuNote note, double time, bool humanize, float radPerMs = SpinRadPerMs)
    {
        int idx = FindNoteIndex(plan.Notes, in note);
        return FollowInternal(plan, idx, time, humanize, radPerMs, 0.056f, 5.3f);
    }

    static int FindNoteIndex(OsuNote[] notes, in OsuNote target)
    {
        for (int i = 0; i < notes.Length; i++)
        {
            if (notes[i].Start == target.Start && notes[i].PathStart == target.PathStart)
                return i;
        }
        return 0;
    }

    static Vec2 FollowInternal(
        OsuPlayPlan plan,
        int noteIndex,
        double time,
        bool humanize,
        float radPerMs,
        float cursorArc,
        float aimSigmaPx)
    {
        ref readonly var note = ref plan.Notes[noteIndex];

        if (note.Kind == OsuNoteKind.Spinner)
            return XppenTabletKinematics.EvaluateSpinner(in note, time, humanize, radPerMs);

        if (note.Kind == OsuNoteKind.Slider)
        {
            if (!humanize)
                return XppenTabletKinematics.SampleSliderExact(plan, in note, time);

            return XppenTabletKinematics.EvaluateSlider(plan, noteIndex, time, cursorArc, aimSigmaPx);
        }

        return note.StartPos;
    }
}
