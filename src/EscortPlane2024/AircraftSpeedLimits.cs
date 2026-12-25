namespace EscortPlane2024;

internal static class AircraftSpeedLimits
{
    public const int Version = 1;
    // ATC MODEL may be a localization token, e.g. ATCCOM.AC_MODEL B738.0.text.
    // Unknown or incomplete identities must not group unrelated aircraft.
    internal static string TypeKey(string? model, AircraftPanel panel = AircraftPanel.Standard)
    {
        var value = (model ?? "").Trim().ToUpperInvariant();
        if (value.StartsWith("ATCCOM.AC_MODEL ", StringComparison.Ordinal))
            value = value["ATCCOM.AC_MODEL ".Length..].Split('.')[0].Trim();
        if (value.Length is < 2 or > 4 || !value.All(char.IsAsciiLetterOrDigit) ||
            !char.IsAsciiLetter(value[0]) || value is "NONE" or "NULL" or "ZZZZ" or "UNKN" or "NIL" or "NA")
            return "";
        return $"ICAO|{value}|{panel}";
    }

    // Display the aircraft limits before applying WingMan's guidance margin.
    // A Mach limit can bind below a fixed IAS limit as static pressure falls.
    internal static (double? Ias, double? Mach) Redline(FlightTelemetry? f, OwnTelemetry? own, DateTimeOffset now)
    {
        if (f == null || (now-f.ReceivedAt).TotalSeconds is <0 or >2) return (null,null);
        var ias = f.BarberPoleIas;
        double? limitMach=f.BarberPoleMach;
        if (f.PmdgNg) { ias=Math.Min(ias??340,340); limitMach=Math.Min(limitMach??.82,.82); }
        if (limitMach is double mach && f.AmbientPressure is >1000 and <150000)
        {
            var calibration = own is { IndicatedSpeedKnots: > 30 } && double.IsFinite(own.IndicatedSpeedKnots) &&
                (now-own.ReceivedAt).TotalSeconds is >=0 and <=2 && f.Mach is >.1 and <1.5
                ? Math.Clamp(own.IndicatedSpeedKnots / GuidanceController.Cas(f.Mach, f.AmbientPressure), .8, 1.2) : 1;
            var equivalent = GuidanceController.Cas(mach, f.AmbientPressure) * calibration;
            ias = Math.Min(ias ?? double.PositiveInfinity, equivalent);
        }
        return (ias,limitMach);
    }
    // Use aircraft design data, never a sample taken during the takeoff roll.
    public static (double Min, double Max) Suggest(FlightTelemetry flight, bool pmdg)
    {
        if (pmdg) return (210, 320);
        var stall = double.IsFinite(flight.StallSpeed) && flight.StallSpeed > 0 ? flight.StallSpeed : 50;
        var min = Math.Clamp(Math.Ceiling(stall * 1.3), 40, 280);
        var cruise = flight.DesignCruiseSpeed;
        var max = double.IsFinite(cruise) && cruise >= min + 20 && cruise <= 600
            ? Math.Min(320, Math.Floor(cruise)) : Math.Min(320, Math.Max(min + 40, Math.Floor(stall * 2)));
        return (min, Math.Max(min + 20, max));
    }
    public static bool IsLegacyCollapsedRange(FormationSettings settings, FlightTelemetry flight) =>
        double.IsFinite(flight.StallSpeed) && flight.StallSpeed > 0
        && Math.Abs(settings.MaxIas - settings.MinIas - 1) < 0.0001
        && Math.Abs(settings.MinIas - Math.Clamp(flight.StallSpeed * 1.3, 40, 598)) < 0.0001;

    public static (double Ias, string Label, bool FromSimulator) Ceiling(FormationSettings settings, FlightTelemetry flight, double calibration)
    {
        var fromSimulator = !settings.OverrideMaxSpeed && (flight.BarberPoleIas.HasValue || flight.BarberPoleMach.HasValue);
        // Keep the speed target just inside the reported redline.
        var ias = fromSimulator ? (flight.BarberPoleIas ?? double.PositiveInfinity) - 3 : settings.MaxIas;
        var mach = fromSimulator ? (flight.BarberPoleMach ?? double.PositiveInfinity) - .01 : settings.MaxMach;
        // The PMDG NG3 can report a generic 370 kt pole. FAA A16WE section VII:
        // 340 KCAS and M0.82. Keep the lower live/configuration limits and the
        // existing 3 kt / .01 Mach buffers. Do not raise a saved manual limit.
        if (flight.PmdgNg && !settings.OverrideMaxSpeed)
        {
            ias = Math.Min(ias, 340 * Math.Min(1, calibration) - 3);
            mach = Math.Min(mach, .81);
        }
        var machAsIas = GuidanceController.Cas(mach, flight.AmbientPressure) * calibration;
        var label = fromSimulator ? "MSFS speed limit" : machAsIas < ias ? $"Max Mach {mach:F2}" : $"Max IAS {ias:F0} kt";
        return (Math.Min(ias, machAsIas), label, fromSimulator);
    }
}
