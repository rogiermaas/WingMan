namespace EscortPlane2024;

// A visual snapshot, never an input to flight guidance or a simulator command.
// Exterior light bits, nine extension percentages, four angles in tenths of a degree.
internal static class AircraftExterior
{
    internal const int Unknown=9999;
    internal static readonly (string Name,string Unit)[] Fields=[
        ("LIGHT ON STATES","number"),
        ("GEAR CENTER POSITION","percent"),("GEAR LEFT POSITION","percent"),("GEAR RIGHT POSITION","percent"),
        ("TRAILING EDGE FLAPS LEFT PERCENT","percent"),("TRAILING EDGE FLAPS RIGHT PERCENT","percent"),
        ("LEADING EDGE FLAPS LEFT PERCENT","percent"),("LEADING EDGE FLAPS RIGHT PERCENT","percent"),
        ("SPOILERS LEFT POSITION","percent"),("SPOILERS RIGHT POSITION","percent"),
        ("AILERON LEFT DEFLECTION","degrees"),("AILERON RIGHT DEFLECTION","degrees"),
        ("ELEVATOR DEFLECTION","degrees"),("RUDDER DEFLECTION","degrees")];

    internal static int[] Encode(Func<int,double> read)
    {
        var values=new int[Fields.Length];
        for(int i=0;i<values.Length;i++)
        {
            double v=read(i);
            values[i]=i switch {
                0 when v is >=0 and <=65535 && v==Math.Truncate(v)=>(int)v & 0x1df,
                >=1 and <=9 when v is >=0 and <=100=>(int)Math.Round(v),
                >=10 when v is >=-90 and <=90=>(int)Math.Round(v*10),
                _=>Unknown };
        }
        return values;
    }

    internal static bool Valid(int[]? values)
    {
        if (values?.Length!=14) return false;
        for(int i=0;i<values.Length;i++)
        {
            int v=values[i];
            if (v!=Unknown && (i==0 ? (v & ~0x1df)!=0 : i<10 ? v is <0 or >100 : v is <-900 or >900)) return false;
        }
        return true;
    }
}
