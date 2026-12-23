namespace EscortPlane2024;

// Both object IDs in these samples belong exclusively to the local simulator.
// A partner can describe a bridge, but cannot supply an object ID to control.
internal sealed record LocalJetway(Position Point,int Door,int Stage,int Parking,uint Bridge,uint Aircraft);

internal static class GroundJetways
{
    internal static LocalJetway? Match(string airport,GroundScene scene,GroundJet jet,IEnumerable<LocalJetway> local)
    {
        if (airport.Length!=4 || !string.Equals(airport,scene.Frame.Airport,StringComparison.OrdinalIgnoreCase) || !jet.Valid)
            return null;
        var pivot=FormationGeometry.Offset(scene.Origin,jet.Y/18520d,jet.X/18520d);
        // Sceneries may use different parking indexes. Never assume that the
        // same index is the same gate, or that a multi-bridge gate is unique.
        LocalJetway? found=null;
        foreach(var j in local)
        {
            if (!j.Point.IsValid || j.Point.DistanceNm(pivot)*1852>5) continue;
            if (found!=null) return null;
            found=j;
        }
        return found;
    }

    internal static string? State(LocalJetway? j,uint? own) => j switch
    {
        null=>"No local match",
        {Stage:0,Aircraft:0}=>"Free in MSFS",
        {Aircraft:not 0} when j.Aircraft==own=>"Your jetway",
        {Stage:7,Aircraft:not 0}=>"Docked in MSFS",
        _=>"Busy in MSFS"
    };
}
