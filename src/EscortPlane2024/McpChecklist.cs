namespace EscortPlane2024;

// Use the 737's own indicators. Knob values can remain populated behind blank
// windows, and neither an MCP heading nor the aircraft's motion proves HDG SEL.
internal sealed record McpItem(string Key,string Label,string State);
internal sealed record McpChecklist(McpItem[] Items,string? Instruction)
{
    internal const string Wait = "Check MCP";
    internal const string Heading = "Select HDG SEL on the MCP.";
    internal const string Vertical = "Select V/S on the MCP.";
    internal const string Speed = "Press SPD INTV to show the speed.";
    internal bool Complete => Items.All(item=>item.State=="ok");

    internal static McpChecklist? Read(IFollowerSession sim,FollowerController follower,DateTimeOffset now,
        bool preparing,string? manualAxis=null)
    {
        var s=follower.Settings;
        if (follower.PilotOnly || !follower.IsPmdg || !sim.Connected || sim.Paused || sim.CameraActive ||
            sim.PmdgState is not { Powered:true, DisengageBar:false } p ||
            sim.Flight is not {SimRate:1,OnGround:0,StallWarning:false,AboveGround:>=500,Valid:true} flight ||
            (now-p.ReceivedAt).TotalSeconds is <0 or >2 || (now-flight.ReceivedAt).TotalSeconds is <0 or >2 ||
            !s.Valid || !(s.Speed || s.Altitude || s.Heading)) return null;

        var steps=new List<McpItem>(5);
        string? instruction=null;
        void Item(string key,string label,bool confirmed,string action,bool automatic=false)
        {
            bool auto=automatic && (preparing && s.Assist || key=="vertical" && !preparing && s.VerticalSpeed) && manualAxis!=key;
            steps.Add(new(key,label,confirmed?"ok":auto?"auto":"required"));
            if (!confirmed && !auto) instruction??=action;
        }
        Item("ap","CMD",p.Cmd,"Engage CMD A or CMD B.",true);
        if (s.Speed && !follower.ManualSpeed)
        {
            Item("at","A/T ARM",p.AtArmed,"Set A/T to ARM.",true);
            Item("speed",p.SpeedBlank && p.Vnav?"SPD INTV":"IAS/MACH",!p.SpeedBlank,
                p.Vnav ? Speed : "Select a speed mode to open the PMDG speed window.");
        }
        if (s.Heading)
        {
            var hdg=FormationGeometry.Normalize(Math.Round(flight.MagneticHeading));
            var align=!p.HeadingSelected && Math.Abs(FormationGeometry.Angle(hdg-p.Heading))>5;
            Item("heading",align?$"HDG → {hdg:000}°":"HDG SEL",p.HeadingSelected,
                align?"Match HDG to your current heading first.":p.Lnav?"Press HDG SEL to leave LNAV.":Heading);
        }
        if (!follower.ManualAltitude && s.Altitude && s.VerticalSpeed)
            Item("vertical",p.AltHold && !p.Vnav && manualAxis!="vertical"?"ALT HOLD":"V/S",
                p.VerticalSelected || p.HeightReady && manualAxis!="vertical",
                p.Vnav?"Select V/S to leave VNAV.":Vertical,true);
        return new(steps.ToArray(),instruction);
    }

    // Never arm the aircraft from this view. The controller checks identities,
    // flight data and mode confirmations independently before sending commands.
    internal static bool WaitingForPilot(string? reason) =>
        reason is Wait or PilotAdvice.BlankSpeed or Heading or Vertical;
}
