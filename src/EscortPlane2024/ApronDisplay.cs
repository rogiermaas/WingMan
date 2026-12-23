namespace EscortPlane2024;

// UI only. Never feed an anchored position back into flight control or the relay.
internal sealed class ApronDisplay
{
    internal sealed record Pose(Position Point, double Heading);
    private Pose? own, other;
    private string? pilot;

    internal void Reset() { own=other=null; pilot=null; }
    private static Pose Observe(Pose? prior, Position point, double heading, double speed)
    {
        if (prior!=null && speed<.35 && prior.Point.DistanceNm(point)*1852<.75 &&
            Math.Abs(point.AltitudeFeet-prior.Point.AltitudeFeet)<2 &&
            Math.Abs(FormationGeometry.Angle(heading-prior.Heading))<.75) return prior;
        return new(point,FormationGeometry.Normalize(heading));
    }
    internal (Pose Own,Pose Other) Update(string key, Position position, double heading, double speed,
        Position target, double targetHeading, double targetSpeed)
    {
        if (pilot!=key) Reset();
        pilot=key;
        own=Observe(own,position,heading,speed);
        other=Observe(other,target,targetHeading,targetSpeed);
        return (own,other);
    }
}
