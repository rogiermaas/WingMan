namespace EscortPlane2024;

// Each point belongs to the sender's model. Do not copy its index to a local
// AI model. Wire tuple: index, type, right/up/forward (cm), opening (%).
internal static class ApronDoors
{
    internal const int Points=24, Width=6;
    internal static bool Valid(int[]? data)
    {
        if (data==null) return true;
        if (data.Length is 0 or > Points*Width || data.Length%Width!=0) return false;
        int last=-1;
        for(int i=0;i<data.Length;i+=Width)
        {
            if (data[i]<=last || data[i]>255 || data[i+1] is <0 or >2 ||
                data[i+2] is <-1500 or >1500 || data[i+3] is <-1500 or >1500 ||
                data[i+4] is <-8000 or >8000 || data[i+5] is <-1 or >100 ||
                (data[i+2]==0 && data[i+3]==0 && data[i+4]==0)) return false;
            last=data[i];
        }
        return true;
    }

    internal static int[]? Read(ReadOnlySpan<double> points,IEnumerable<LocalJetway> gates,uint? own)
    {
        var rows=new SortedDictionary<int,int[]>();
        void Add(int index,int type,double side,double up,double forward,int open)
        {
            if (!double.IsFinite(side+up+forward) || Math.Abs(side)>15 || Math.Abs(up)>15 || Math.Abs(forward)>80) return;
            int[] row=[index,type,(int)Math.Round(side*100),(int)Math.Round(up*100),(int)Math.Round(forward*100),open];
            if (Valid(row)) rows[index]=row;
        }
        for(int i=0;i<Points && i*5+4<points.Length;i++)
        {
            var p=points.Slice(i*5,5);
            if (p[0] is not (0 or 1 or 2)) continue; // excludes services, windows and unused slots
            Add(i,(int)p[0],p[2]*.3048,p[3]*.3048,p[4]*.3048,
                p[1] is >=0 and <=100 ? (int)Math.Round(p[1]) : -1);
        }
        foreach(var g in gates)
            if (own is >0 && g.Aircraft==own && g.Stage is 1 or 2 or 3 or 7 &&
                rows.Count<Points && !rows.ContainsKey(g.Door))
                Add(g.Door,0,g.Side,g.Up,g.Forward,-1);
        return rows.Count==0 ? null : rows.Values.SelectMany(row=>row).ToArray();
    }

    internal static IEnumerable<object> Display(int[]? data)
    {
        if (data==null || !Valid(data)) yield break;
        for(int i=0;i<data.Length;i+=Width)
            yield return new {index=data[i],kind=data[i+1],side=data[i+2],up=data[i+3],forward=data[i+4],open=data[i+5]};
    }
}
