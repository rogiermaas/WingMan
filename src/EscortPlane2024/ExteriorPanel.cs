namespace EscortPlane2024;

// Optional read-only panel data, independent of flight guidance.
// A zero word means there is no verified panel source.
internal static class ExteriorPanel
{
    internal const int FenixTag = 1 << 16, PmdgTag = 2 << 16;
    internal static readonly string[] FenixNames =
        ["BEACON", "NAV_LOGO", "NOSE", "STROBE", "WING", "RWY_TURNOFF", "LANDING_L", "LANDING_R"];

    // Two bits per overhead switch, in FenixNames order.
    internal static int Fenix(Func<int,double> field)
    {
        int bits = 0;
        for (int i=0; i<FenixNames.Length; ++i)
        {
            double v=field(i);
            if (!double.IsFinite(v) || v!=Math.Truncate(v) || v<0 || v>(i is 0 or 4 or 5 ? 1 : 2)) return 0;
            bits |= (int)v << (2*i);
        }
        // Unregistered L: variables can all read zero. Retain the simulator fallback.
        return bits==0 ? 0 : FenixTag | bits;
    }

    // NG3 SDK: L/R runway turnoff, LE transit/extended, two six-bit flap needles.
    internal static int Pmdg(byte[] b)
    {
        if (b.Length<500 || b[376]>1 || b[377]>1 || b[490]>1 || b[491]>1) return 0;
        int Needle(int offset)
        {
            float v=BitConverter.ToSingle(b,offset);
            return v is >=0 and <=40 ? (int)Math.Round(v) : 63;
        }
        return PmdgTag | b[376] | b[377]<<1 | b[490]<<2 | b[491]<<3 | Needle(492)<<4 | Needle(496)<<10;
    }

    internal static int[] Apply(int[] source, int panel, bool airborne)
    {
        if (panel==0) return source;
        var v=(int[])source.Clone();
        if ((panel>>16)==1)
        {
            int Switch(int i) => (panel>>(2*i)) & 3;
            int bits=v[0]==AircraftExterior.Unknown ? 0 : v[0] & (64|256);
            if (Switch(1)!=0) bits|=1;
            if (Switch(0)==1) bits|=2;
            if (Switch(6)==2 || Switch(7)==2) bits|=4;
            if (Switch(2)!=0) bits|=8;
            if (Switch(3)==2 || Switch(3)==1 && airborne) bits|=16;
            if (Switch(4)==1) bits|=128;
            v[0]=bits;
        }
        // A lit PMDG LE annunciator contradicts two zero percentages. Do not invent a percentage.
        if ((panel>>16)==2 && (panel & 12)!=0 && v[6]==0 && v[7]==0)
            v[6]=v[7]=AircraftExterior.Unknown;
        return v;
    }
}
