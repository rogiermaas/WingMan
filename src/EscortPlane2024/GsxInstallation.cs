using Microsoft.Win32;
using System.Diagnostics;

namespace EscortPlane2024;

// Keep package discovery separate from the live engine and from actual SimConnect
// creation acknowledgements. A GSX package can be installed but unlinked.
internal sealed record GsxInstallation(bool Engine, bool Running, bool Models, bool Linked)
{
    internal string? VehicleDirectory {get;init;}
    internal static GsxInstallation Inspect()
    {
        bool running = false, engine = false, models = false, linked = false;
        string? vehicles=null;
        static bool Active(string name)
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var p in processes) p.Dispose();
            return processes.Length != 0;
        }
        try
        {
            bool newer = Active("FlightSimulator2024"), older = Active("FlightSimulator");
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var root = Registry.GetValue(@"HKEY_CURRENT_USER\Software\FSDreamTeam", "root", null) as string ??
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\FSDreamTeam Universal Installer_is1", "InstallLocation", null) as string;
            foreach (bool msfs24 in new[] {true,false})
            {
                if (msfs24 ? older && !newer : newer && !older) continue;
                string exe = msfs24 ? "couatl64_MSFS2024" : "couatl64_MSFS";
                running |= Active(exe);
                if (Local(root))
                {
                    engine |= File.Exists(Path.Combine(root!, "couatl64", exe + ".exe"));
                    models |= HasModels(Path.Combine(root!, "MSFS", Package));
                }
                string steam = Path.Combine(roaming, msfs24 ? "Microsoft Flight Simulator 2024" : "Microsoft Flight Simulator");
                string store = Path.Combine(local, "Packages", msfs24 ? "Microsoft.Limitless_8wekyb3d8bbwe" :
                    "Microsoft.FlightSimulator_8wekyb3d8bbwe", "LocalCache");
                foreach (var profile in new[]{steam, store})
                {
                    if (PmdgOptions.PackagesPath(profile) is not {} packages || !Local(packages)) continue;
                    foreach(var name in msfs24 ? new[]{"Community2024","Community"} : new[]{"Community"})
                    {
                        var package=Path.Combine(packages,name,Package);
                        if (!HasModels(package)) continue;
                        linked=true;
                        vehicles??=Path.Combine(package,"SimObjects","GroundVehicles");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        return new(engine || running, running, models || linked, linked) {VehicleDirectory=vehicles};
    }

    private const string Package = "fsdreamteam-gsx-pro";
    private static bool Local(string? s) => !string.IsNullOrWhiteSpace(s) && Path.IsPathFullyQualified(s)
        && !s.StartsWith('\\') && !s.StartsWith('/') && new DriveInfo(Path.GetPathRoot(s)!).DriveType == DriveType.Fixed;
    internal static bool HasModels(string package)
    {
        var path = Path.Combine(package, "SimObjects", "GroundVehicles");
        return File.Exists(Path.Combine(package, "manifest.json")) && Directory.Exists(path) &&
            Directory.EnumerateDirectories(path, "FSDT_*", SearchOption.TopDirectoryOnly).Any();
    }
}
