namespace EscortPlane2024;

// Metadata only. MSFS streams the actual meshes when a SimObject is created.
// Never infer a different vehicle type from a livery or a simulator failure.
internal sealed class GroundCatalog
{
    private readonly HashSet<string> families = new(StringComparer.OrdinalIgnoreCase);
    internal static GroundCatalog Load(string? directory,CancellationToken cancel)
    {
        var result=new GroundCatalog();
        if (directory==null) return result;
        try
        {
            foreach(var folder in Directory.EnumerateDirectories(directory,"FSDT_*",SearchOption.TopDirectoryOnly))
            {
                if(cancel.IsCancellationRequested) break;
                if (GroundItem.Classify(Path.GetFileName(folder))==null) continue;
                try
                {
                    var config=new FileInfo(Path.Combine(folder,"sim.cfg"));
                    if(!config.Exists || config.Length>8*1024*1024) continue;
                    // Read just the base title and a sample of livery variants.
                    string? model=null;
                    int count=0;
                    foreach(var line in File.ReadLines(config.FullName))
                    {
                        if(cancel.IsCancellationRequested || ++count>512)break;
                        int pos=line.IndexOf('=');
                        if(pos<=0 || !line[..pos].Trim().Equals("title",StringComparison.OrdinalIgnoreCase))continue;
                        var name=line[(pos+1)..].Split(';')[0].Trim().Trim('"');
                        if(GroundItem.Classify(name)==null) continue;
                        model??=name;
                        if(name.StartsWith(model+"_",StringComparison.OrdinalIgnoreCase) && Operator(name[(model.Length+1)..]))
                        {result.families.Add(model);break;}
                    }
                }
                catch(Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return result;
    }

    private static bool Operator(string id)
    {
        if (id.EndsWith("_WHITE",StringComparison.Ordinal)) id=id[..^6];
        return id.Length is >=2 and <=5 && id.All(char.IsAsciiLetterOrDigit) &&
            id.Any(char.IsAsciiLetter) && id==id.ToUpperInvariant() && id is not ("OPEN" or "CARGO" or "SHORT" or "EMPTY" or "WHITE");
    }

    internal string? Alternate(string title)
    {
        int i=title.EndsWith("_WHITE",StringComparison.Ordinal) ? title[..^6].LastIndexOf('_') : title.LastIndexOf('_');
        if (i<5 || !Operator(title[(i+1)..])) return null;
        var model=title[..i];
        return families.TryGetValue(model,out var installed) && GroundItem.Classify(installed)==GroundItem.Classify(title)
            ? installed : null;
    }
}
