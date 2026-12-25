namespace HP1.UEScript
{
    // Why the state frame yielded: the port's model of FStateFrame.LatentAction (+0x28; in shipped the latent
    // native's number, e.g. 0x180 = Sleep, AActor::execSleep, Engine.dll.c:124852). Polled by the
    // AActor::ProcessState loop (Engine.dll.c:45801): it steps only while LatentAction == 0.
    public enum LatentRunState
    {
        Continue,
        Stop,
        Sleep,
        FinishAnim,
        FinishInterpolation,
        MoveTo,
        MoveToward,
        StrafeTo,
        StrafeFacing,
        TurnTo,
        TurnToward,
        WaitForLanding,
        Hp3Latent,   // HP3: a latent polled by UEHp3Tick.PollLatent (UELevelRuntime.Hp3LatentPoll)
    }

    // Internal statement outcome code in the port's Run. Shipped has no separate structure: ProcessInternal
    // (Core.dll.c:21624) steps until opcode 0x04, iterators wait for 0x30/0x31, execSwitch moves Code itself.
    // What a statement leaves for Run rides in the value it returns (UEVal.R; a jump's code offset in UEVal.A): one
    // 24-byte struct per token instead of a value inside a 40-byte result.
    public enum UEStmtResult : byte
    {
        Next,
        Return,
        Stop,
        Jump,
        Switch,
        GotoLabel,
        Iterator,
        IteratorNext,
        IteratorPop,
    }

}
