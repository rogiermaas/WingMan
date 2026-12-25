namespace EscortPlane2024;

// Optional, local-only PMDG feedback. Wing deflection alone can also mean roll.
internal sealed record BrakeReading(DateTimeOffset At,double Handle,bool Armed,double Left,double Right,
    double Power,double Bank,bool Approach)
{
    internal static readonly (string Name,string Unit)[] Fields=[
        ("SPOILERS HANDLE POSITION","percent"),("SPOILERS ARMED","bool"),
        ("SPOILERS LEFT POSITION","percent"),("SPOILERS RIGHT POSITION","percent"),
        ("GENERAL ENG THROTTLE LEVER POSITION:1","percent"),("GENERAL ENG THROTTLE LEVER POSITION:2","percent"),
        ("PLANE BANK DEGREES","degrees"),("AUTOPILOT APPROACH HOLD","bool")];

    internal static BrakeReading? Read(Func<int,double> field,DateTimeOffset now)
    {
        var a=Enumerable.Range(0,Fields.Length).Select(field).ToArray();
        if (a.Any(v=>!double.IsFinite(v)) || a[0] is <0 or >100 || a[2] is <0 or >100 ||
            a[3] is <0 or >100 || a[4] is <0 or >105 || a[5] is <0 or >105) return null;
        return new(now,a[0],a[1]!=0,a[2],a[3],Math.Max(a[4],a[5]),Math.Abs(a[6]),a[7]!=0);
    }
}

// One command per transition. Only release a lever that WingMan moved.
internal sealed class SpeedbrakeAssist(IFollowerSession sim,Diagnostics log)
{
    private uint command;
    private DateTimeOffset sent, cooldown, demand, lastSample;
    private double lastIas, rate;
    private bool confirmed, locked, proven;
    internal bool CheckLever { get; private set; }
    internal bool SlowerDescent { get; private set; }
    internal bool Deployed => command is Pmdg737.BrakeHalf or Pmdg737.BrakeFlight;
    internal string? Status => CheckLever ? "Check speedbrakes" :
        SlowerDescent ? "Slowing descent" : Deployed && confirmed ?
        command==Pmdg737.BrakeHalf ? "Speedbrakes 50%" : "Speedbrakes FLT DET" : null;

    // Live 738 panel events returned 59.13 and 76.44 percent handle travel.
    private bool Matches(BrakeReading b) => command switch {
        Pmdg737.BrakeHalf=>b.Handle is >=55 and <=63,
        Pmdg737.BrakeFlight=>b.Handle is >=73 and <=80,
        _=>b.Handle<=2 };
    private bool Fresh(DateTimeOffset now) => sim.Brakes is {} b && (now-b.At).TotalSeconds is >=0 and <1.25;

    internal bool Eligible(DateTimeOffset now,double min) =>
        sim.Connected && !sim.Paused && sim.Pmdg737Identified && Fresh(now) &&
        sim.Brakes is { Armed:false, Approach:false, Bank:<25 } &&
        sim.PmdgState is {Cmd:true, Powered:true, DisengageBar:false, Approach:false, BrakeWarning:false,
            AtArmed:true, SpeedBlank:false, ThrottleControl:true, Vnav:false} panel &&
        (now-panel.ReceivedAt).TotalSeconds is >=0 and <2 &&
        sim.Flight is {OnGround:0, AboveGround:>3500, SimRate:1,Gear:0,Flaps:>=0 and <=1, StallWarning:false} f &&
        (now-f.ReceivedAt).TotalSeconds is >=0 and <1.8 &&
        sim.Own is {} own && (now-own.ReceivedAt).TotalSeconds is >=0 and <1.5 &&
        own.IndicatedSpeedKnots>Math.Max(200,min+25) && own.VerticalSpeedFpm<300;

    internal bool CanCloseFaster(DateTimeOffset now,double min) => proven && !locked && command==0 &&
        now>=cooldown && Eligible(now,min) && sim.Brakes is {Handle:<=2,Bank:<10} &&
        sim.Flight is {Flaps:0, AboveGround:>7000} && sim.Own!.VerticalSpeedFpm is >-400 and <300;

    private void Send(uint id, DateTimeOffset now)
    {
        var ok=sim.SetSpeedbrake(id);
        log.Write("brake_command",new {id,ok,handle=sim.Brakes?.Handle,ias=sim.Own?.IndicatedSpeedKnots});
        sent=now; confirmed=false;
        if (ok) { command=id; return; }
        if (id==Pmdg737.BrakeDown) { locked=true; CheckLever=true; command=0; return; }
        locked=true; CheckLever=Deployed; command=0;
        if (CheckLever && id!=Pmdg737.BrakeDown) Send(Pmdg737.BrakeDown,now);
    }
    private void PilotOverride()
    {
        log.Write("brake_manual",new {handle=sim.Brakes?.Handle});
        command=0; confirmed=false; locked=true; proven=false; SlowerDescent=false;
    }
    internal void Release(DateTimeOffset now)
    {
        demand=default; SlowerDescent=false;
        if (!Deployed) return;
        if (sim.Brakes is {} b && (b.Armed || confirmed && !Matches(b))) { PilotOverride(); return; }
        Send(Pmdg737.BrakeDown,now);
        cooldown=now.AddSeconds(6);
    }
    internal void Reset(DateTimeOffset now)
    {
        Release(now);
        locked=false; proven=false; lastSample=default; rate=0;
    }
    internal void Observe(DateTimeOffset now)
    {
        if (command==0)
        {
            if (CheckLever && Fresh(now) && sim.Brakes!.Handle<=2) CheckLever=false;
            return;
        }
        var b=sim.Brakes;
        if (b!=null && b.At>sent && Fresh(now))
        {
            if (b.Armed || confirmed && !Matches(b)) { PilotOverride(); return; }
            if (!confirmed && command!=Pmdg737.BrakeDown && (now-sent).TotalSeconds>1 &&
                !Matches(b) && b.Handle>2 && b.Handle is not (>=55 and <=63) and not (>=73 and <=80))
            { PilotOverride(); return; }
            if (Matches(b))
            {
                if (command==Pmdg737.BrakeDown)
                {
                    command=0; CheckLever=false;
                    log.Write("brake_down_confirmed",new {b.Handle}); return;
                }
                var surfaceFloor=command==Pmdg737.BrakeHalf?20:38;
                if (!confirmed && Math.Min(b.Left,b.Right)>=surfaceFloor)
                {
                    confirmed=true; proven=true;
                    log.Write("brake_confirmed",new {command,b.Handle,b.Left,b.Right});
                }
            }
        }
        if (!confirmed && (now-sent).TotalSeconds>2)
        {
            locked=true; proven=false;
            log.Write("brake_timeout",new {command,handle=b?.Handle});
            if (Deployed) Release(now);
            else { CheckLever=true; command=0; }
        }
    }

    // Seconds of response plus stopping distance at the baseline guidance
    // deceleration (0.5 kt/s). A negative error means the slot was passed.
    internal static bool NeedBraking(double along,double closing) =>
        closing>5 && along <= (closing*12+closing*closing)/3600;

    internal double Update(DateTimeOffset now,GuidanceSolution plan,double selectedIas,double min,bool vsControl)
    {
        var vs=plan.VerticalSpeedFpm;
        if (!Eligible(now,min) || plan.Mode=="CIRCLE" || vs>300 || sim.Brakes is not {} b)
        { Release(now); lastSample=default; return vs; }
        var own=sim.Own!;
        double ias=own.IndicatedSpeedKnots;
        var elapsed=(own.ReceivedAt-lastSample).TotalSeconds;
        if (elapsed>=1)
        {
            rate=elapsed>3 ? 0 : .5*rate+.5*(ias-lastIas)/elapsed;
            lastSample=own.ReceivedAt; lastIas=ias;
        }
        var excess=ias-Math.Max(plan.Ias,selectedIas);
        var imminent=NeedBraking(plan.AlongErrorNm,-plan.OpeningKnots);
        bool descending=vsControl && vs<-200 && own.VerticalSpeedFpm<-300;
        if (b.Power>(Deployed?15:8) || excess<=(Deployed?5:imminent?8:14) ||
            excess+Math.Min(rate,0)*7<4 || !descending && !imminent || !Deployed && rate<-.55)
        { Release(now); return vs; }
        if (command==Pmdg737.BrakeDown) return vs;
        if (!Deployed && b.Handle>2) { PilotOverride(); return vs; }
        if (demand==default) demand=now;
        double seconds=(now-demand).TotalSeconds;
        if (!locked && now>=cooldown && !Deployed && seconds>=(imminent?1.5:3))
            Send(Pmdg737.BrakeHalf,now);
        else if (command==Pmdg737.BrakeHalf && confirmed && (now-sent).TotalSeconds>=4 &&
            excess>14 && rate>-.4 && b.Bank<15)
            Send(Pmdg737.BrakeFlight,now);
        else if (command==Pmdg737.BrakeFlight && confirmed && excess<11)
            Send(Pmdg737.BrakeHalf,now);
        SlowerDescent=descending && !CheckLever && excess>10 && rate>-.3 &&
            (locked && seconds>=4 && b.Handle<=2 ||
             command==Pmdg737.BrakeFlight && confirmed && (now-sent).TotalSeconds>=4);
        return SlowerDescent ? Math.Max(vs,-Math.Max(300,Math.Floor(Math.Abs(vs)*.005)*100)) : vs;
    }
}
