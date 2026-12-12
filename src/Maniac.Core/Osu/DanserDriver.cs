using Maniac.Core.Geometry;
using Maniac.Core.Input;

namespace Maniac.Core.Osu;

public sealed class DanserDriver
{
    public bool FreeCursorWhenIdle { get; set; } = true;

    float cursorArc = DanserCursorKinematics.DefaultCursorArc;
    float overshootPx = DanserCursorKinematics.DefaultOvershootPx;
    float spinRadPerMs = DanserCursorKinematics.SpinRadPerMs;

    OsuPlayPlan? plan;
    int noteCursor;
    int buttonCursor;
    int applied;
    int lastingIndex = -1;
    double lastTime = double.NegativeInfinity;
    double lastCaptureTime = double.NegativeInfinity;
    bool playing;
    readonly int[] holdCount = new int[2];
    readonly bool[] held = new bool[2];

    Vec2 idleAnchor = Vec2.PlayfieldCentre;
    Vec2 idleVelocity = new Vec2(0, 0);
    bool hasIdleAnchor;
    bool anchorLocked;
    double lockedEntryTime = double.NegativeInfinity;
    Vec2 lockedEntryPos = Vec2.PlayfieldCentre;
    Vec2 lockedEntryVel = new Vec2(0, 0);
    Vec2 lastSentPos = Vec2.PlayfieldCentre;
    Vec2 prevSentPos = Vec2.PlayfieldCentre;
    int sentHistoryCount;
    bool handoffActive;
    double handoffStartTime = double.NegativeInfinity;
    double handoffDuration = 160.0;
    Vec2 handoffStartPos = Vec2.PlayfieldCentre;
    Vec2 handoffStartVel = new Vec2(0, 0);

    public int Applied => applied;
    public int Total => plan?.Notes.Length ?? 0;

    public void ApplyParams(OsuHumanParams p)
    {
        cursorArc = (float)p.CursorArc;
        overshootPx = (float)p.Overshoot;
        spinRadPerMs = p.SpinRadPerMs;
    }

    public void Load(OsuPlayPlan playPlan)
    {
        plan = playPlan;
        noteCursor = 0;
        buttonCursor = 0;
        applied = 0;
        lastingIndex = -1;
        lastTime = double.NegativeInfinity;
        lastCaptureTime = double.NegativeInfinity;
        playing = false;
        Array.Clear(holdCount);
        Array.Clear(held);
        idleAnchor = Vec2.PlayfieldCentre;
        idleVelocity = new Vec2(0, 0);
        hasIdleAnchor = false;
        anchorLocked = false;
        lockedEntryTime = double.NegativeInfinity;
        sentHistoryCount = 0;
        handoffActive = false;
    }

    public void Unload(IInputSink sink)
    {
        ReleaseButtons(sink);
        plan = null;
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
        lockedEntryTime = double.NegativeInfinity;
        sentHistoryCount = 0;
        handoffActive = false;
    }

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
            lockedEntryTime = double.NegativeInfinity;
            handoffActive = false;
            sentHistoryCount = 0;
            ReleaseButtons(sink);
            CaptureLiveMouse(sink, time);
            return;
        }

        bool justStarted = !playing || seeked;
        if (justStarted)
            Seek(current, time, sink, clearIdleAnchor: seeked);

        playing = true;
        AdvanceNotes(current, time);
        applied = noteCursor;

        if (TryGetPosition(current, time, deltaMs, justStarted, sink, out Vec2 pos))
        {
            if (!anchorLocked)
            {
                hasIdleAnchor = false;
                idleVelocity = new Vec2(0, 0);
            }

            prevSentPos = sentHistoryCount > 0 ? lastSentPos : pos;
            lastSentPos = pos;
            sentHistoryCount = Math.Min(2, sentHistoryCount + 1);
            sink.MoveMouse(pos.X, pos.Y);
        }
        else
        {
            sentHistoryCount = 0;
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
        Seek(current, time, sink, clearIdleAnchor: false);
        AdvanceNotes(current, time);
        applied = noteCursor;

        if (!play)
        {
            sentHistoryCount = 0;
            CaptureLiveMouse(sink, time);
            return;
        }

        if (TryGetPosition(current, time, 0.0, justStarted: true, sink, out Vec2 pos))
        {
            if (!anchorLocked)
            {
                hasIdleAnchor = false;
                idleVelocity = new Vec2(0, 0);
            }

            prevSentPos = pos;
            lastSentPos = pos;
            sentHistoryCount = 1;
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
        if (hasIdleAnchor && dt > 0.1 && dt < 110.0)
        {
            float invDt = 1f / (float)dt;
            Vec2 rawVel = new Vec2((live.X - idleAnchor.X) * invDt, (live.Y - idleAnchor.Y) * invDt);
            rawVel = DanserCursorKinematics.ClampSpeed(rawVel, 3.4f);

            float alpha = 1f - MathF.Exp(-(float)dt / 14f);
            idleVelocity = new Vec2(
                idleVelocity.X + (rawVel.X - idleVelocity.X) * alpha,
                idleVelocity.Y + (rawVel.Y - idleVelocity.Y) * alpha);
        }
        else if (!hasIdleAnchor || dt >= 110.0)
        {
            idleVelocity = new Vec2(0, 0);
        }

        idleAnchor = live;
        lastCaptureTime = time;
        hasIdleAnchor = true;
    }

    void Seek(OsuPlayPlan current, double time, IInputSink sink, bool clearIdleAnchor)
    {
        ReleaseButtons(sink);
        noteCursor = 0;
        buttonCursor = 0;
        lastingIndex = -1;
        anchorLocked = false;
        lockedEntryTime = double.NegativeInfinity;
        handoffActive = false;
        sentHistoryCount = 0;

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

    bool TryGetPosition(
        OsuPlayPlan current,
        double time,
        double deltaMs,
        bool justStarted,
        IInputSink sink,
        out Vec2 pos)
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
            lockedEntryTime = double.NegativeInfinity;
            handoffActive = false;
            ref readonly var lasting = ref notes[lastingIndex];
            if (time <= lasting.End)
            {
                pos = DanserCursorKinematics.Follow(current, in lasting, time, spinRadPerMs);
                return true;
            }
        }

        int prev = noteCursor - 1;

        if (noteCursor >= notes.Length)
        {
            anchorLocked = false;
            lockedEntryTime = double.NegativeInfinity;
            handoffActive = false;
            if (prev >= 0)
            {
                ref readonly var lastNote = ref notes[prev];
                double sinceEnd = time - lastNote.End;
                const double outroFollowMs = 95.0;
                if (sinceEnd >= 0 && sinceEnd <= outroFollowMs)
                {
                    Vec2 exitVel = DanserCursorKinematics.ComputeExitVelocity(current, prev, cursorArc);
                    float u = (float)(sinceEnd / outroFollowMs);
                    float ease = u - 0.5f * u * u;
                    pos = lastNote.EndPos + exitVel * ((float)outroFollowMs * ease);
                    return true;
                }
            }

            if (FreeCursorWhenIdle)
            {
                CaptureLiveMouse(sink, time);
                pos = hasIdleAnchor ? idleAnchor : (prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre);
                return false;
            }

            pos = prev >= 0 ? notes[prev].EndPos : Vec2.PlayfieldCentre;
            return true;
        }

        ref readonly var next = ref notes[noteCursor];
        double prevEndTime = prev >= 0 ? notes[prev].End : double.NegativeInfinity;
        Vec2 prevEndPos = prev >= 0 ? notes[prev].EndPos : (hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre);

        if (prev < 0)
        {
            double dynamicLead = ComputeDynamicLeadIn(next.StartPos, baseMs: 560.0);
            double introStart = Math.Max(0.0, Math.Min(next.MoveStart, next.Start - dynamicLead));

            if (!anchorLocked && time < introStart)
            {
                handoffActive = false;
                if (FreeCursorWhenIdle)
                {
                    CaptureLiveMouse(sink, time);
                    pos = hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre;
                    return false;
                }

                pos = Vec2.PlayfieldCentre;
                return true;
            }

            if (!anchorLocked)
            {
                CaptureLiveMouse(sink, time);
                lockedEntryPos = hasIdleAnchor ? idleAnchor : Vec2.PlayfieldCentre;
                lockedEntryVel = hasIdleAnchor ? idleVelocity : new Vec2(0, 0);
                lockedEntryTime = time;
                anchorLocked = true;
            }

            double introDur = Math.Max(1.0, next.Start - lockedEntryTime);
            float introT = Math.Clamp((float)((time - lockedEntryTime) / introDur), 0f, 1f);
            Vec2 nextEntryVel = DanserCursorKinematics.ComputeEntryVelocity(current, noteCursor, cursorArc);
            pos = DanserCursorKinematics.MoveSmoothEntry(
                lockedEntryPos,
                lockedEntryVel,
                next.StartPos,
                nextEntryVel,
                introT,
                introDur);
            return true;
        }

        double gap = next.Start - prevEndTime;
        bool isBreak = gap > 650.0 && next.MoveStart > prevEndTime + 110.0;

        if (isBreak)
        {
            const double followMs = 95.0;
            double sincePrev = time - prevEndTime;
            Vec2 exitVel = DanserCursorKinematics.ComputeExitVelocity(current, prev, cursorArc);
            Vec2 settlePos = prevEndPos + exitVel * ((float)followMs * 0.5f);

            if (sincePrev >= 0 && sincePrev <= followMs)
            {
                anchorLocked = false;
                lockedEntryTime = double.NegativeInfinity;
                handoffActive = false;
                float u = (float)(sincePrev / followMs);
                float ease = u - 0.5f * u * u;
                pos = prevEndPos + exitVel * ((float)followMs * ease);
                return true;
            }

            double dynamicLead = ComputeDynamicLeadIn(next.StartPos, baseMs: 560.0);
            double resumeStart = Math.Max(next.MoveStart, next.Start - dynamicLead);

            if (!anchorLocked && time < resumeStart)
            {
                handoffActive = false;
                if (FreeCursorWhenIdle)
                {
                    CaptureLiveMouse(sink, time);
                    pos = hasIdleAnchor ? idleAnchor : settlePos;
                    return false;
                }

                pos = settlePos;
                return true;
            }

            if (!anchorLocked)
            {
                CaptureLiveMouse(sink, time);
                lockedEntryPos = hasIdleAnchor ? idleAnchor : settlePos;
                lockedEntryVel = hasIdleAnchor ? idleVelocity : new Vec2(0, 0);
                lockedEntryTime = time;
                anchorLocked = true;
            }

            double resumeDur = Math.Max(1.0, next.Start - lockedEntryTime);
            float resumeT = Math.Clamp((float)((time - lockedEntryTime) / resumeDur), 0f, 1f);
            Vec2 nextEntryVel = DanserCursorKinematics.ComputeEntryVelocity(current, noteCursor, cursorArc);
            pos = DanserCursorKinematics.MoveSmoothEntry(
                lockedEntryPos,
                lockedEntryVel,
                next.StartPos,
                nextEntryVel,
                resumeT,
                resumeDur);
            return true;
        }

        anchorLocked = false;
        lockedEntryTime = double.NegativeInfinity;
        double segDur = Math.Max(1.0, next.Start - prevEndTime);
        float rawT = Math.Clamp((float)((time - prevEndTime) / segDur), 0f, 1f);

        Vec2 v0 = DanserCursorKinematics.ComputeExitVelocity(current, prev, cursorArc);
        Vec2 v1 = DanserCursorKinematics.ComputeEntryVelocity(current, noteCursor, cursorArc);
        Vec2 danserPos = DanserCursorKinematics.MoveHermiteFlow(prevEndPos, v0, next.StartPos, v1, rawT, segDur, time, noteCursor, cursorArc, overshootPx);

        // 5. Sambungan licin jika pengguna menekan F2/F8 atau menggerakkan tetikus/pen di tengah lagu
        if (sink is IMousePositionProvider mouseProvider && mouseProvider.TryGetMousePosition(out Vec2 actualMouse))
        {
            if (justStarted)
            {
                CaptureLiveMouse(sink, time);
                BeginManualHandoff(
                    current,
                    time,
                    hasIdleAnchor ? idleAnchor : actualMouse,
                    hasIdleAnchor ? idleVelocity : new Vec2(0, 0),
                    danserPos);
            }
            else if (sentHistoryCount > 0)
            {
                float dLast = Distance(actualMouse, lastSentPos);
                float dPrev = sentHistoryCount > 1 ? Distance(actualMouse, prevSentPos) : dLast;
                float shift = Math.Min(dLast, dPrev);

                if (shift > 8.0f && shift < 450.0f)
                {
                    Vec2 userVel = deltaMs > 0.2
                        ? DanserCursorKinematics.ClampSpeed(
                            new Vec2((actualMouse.X - lastSentPos.X) / (float)deltaMs, (actualMouse.Y - lastSentPos.Y) / (float)deltaMs),
                            3.4f)
                        : idleVelocity;

                    idleAnchor = actualMouse;
                    idleVelocity = userVel;
                    lastCaptureTime = time;
                    hasIdleAnchor = true;

                    BeginManualHandoff(current, time, actualMouse, userVel, danserPos);
                }
            }
        }

        if (handoffActive)
        {
            double elapsed = Math.Max(0.0, time - handoffStartTime);
            float hT = Math.Clamp((float)(elapsed / Math.Max(1.0, handoffDuration)), 0f, 1f);
            if (hT >= 1f)
            {
                handoffActive = false;
                pos = danserPos;
                return true;
            }

            pos = DanserCursorKinematics.MoveSmoothEntry(
                handoffStartPos,
                handoffStartVel,
                danserPos,
                v1,
                hT,
                handoffDuration);
            return true;
        }

        pos = danserPos;
        return true;
    }

    double ComputeDynamicLeadIn(Vec2 targetPos, double baseMs)
    {
        if (!hasIdleAnchor)
            return baseMs;

        float dist = Distance(idleAnchor, targetPos);
        float speed = MathF.Sqrt(idleVelocity.X * idleVelocity.X + idleVelocity.Y * idleVelocity.Y);
        double extra = Math.Clamp(dist * 0.35 + speed * 55.0, 0.0, 220.0);
        return baseMs + extra;
    }

    void BeginManualHandoff(OsuPlayPlan current, double time, Vec2 startPos, Vec2 startVel, Vec2 targetPos)
    {
        float dist = Distance(startPos, targetPos);
        float speed = MathF.Sqrt(startVel.X * startVel.X + startVel.Y * startVel.Y);
        if (dist < 2.5f && speed < 0.08f)
        {
            handoffActive = false;
            return;
        }

        double dur = Math.Clamp(120.0 + dist * 0.38, 130.0, 260.0);
        if (noteCursor < current.Notes.Length)
        {
            double rem = current.Notes[noteCursor].Start - time;
            if (rem > 25.0)
                dur = Math.Min(dur, Math.Max(45.0, rem - 10.0));
        }

        handoffActive = true;
        handoffStartTime = time;
        handoffDuration = Math.Max(40.0, dur);
        handoffStartPos = startPos;
        handoffStartVel = startVel;
    }

    static float Distance(Vec2 a, Vec2 b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
