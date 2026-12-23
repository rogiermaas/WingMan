namespace EscortPlane2024;

internal static class AircraftIdentification
{
    public static bool CouldBe737(string title) => title.Contains("737", StringComparison.OrdinalIgnoreCase);

    // Keep the original SimConnect title for aircraft identity, update resume and
    // SDK selection. This name is only for the public model field in the relay.
    internal static string SharedTitle(string title, bool pmdg737)
    {
        title = title.Trim();
        if (title.Length==0) return "";
        var brand = AircraftControls.Identify(title,pmdg737) switch
        {
            AircraftPanel.Pmdg737 => "PMDG",
            AircraftPanel.Fenix => "Fenix",
            AircraftPanel.IniBuilds => "iniBuilds",
            _ => ""
        };
        if (brand.Length==0) return title;
        if (title.StartsWith(brand,StringComparison.OrdinalIgnoreCase))
        {
            var rest = title[brand.Length..].TrimStart(' ','_','-');
            return rest.Length==0 ? brand : brand+" "+rest;
        }
        if (title.Contains(brand,StringComparison.OrdinalIgnoreCase)) return title;
        return brand+" "+title;
    }

    // The installed PMDG preset reports TITLE="737-800 PAX BW HD", without the vendor name.
    // Require separate vendor evidence from active PMDG instruments or its validated SDK data.
    public static bool IsPmdg737(string title, bool pmdgInstrument, bool sdkData) =>
        CouldBe737(title)
        && (title.Contains("PMDG", StringComparison.OrdinalIgnoreCase) || pmdgInstrument || sdkData);
}
