using System.Diagnostics;
using System.Text;

namespace EscortPlane2024;

// Only the NG3 aircraft have a WingMan adapter. Never edit the SDK examples
// in Community or create an options file on behalf of an uninitialised aircraft.
internal static class PmdgOptions
{
    internal sealed record Aircraft(string Name, bool Msfs2024, string FileName);
    internal sealed record Change(Aircraft Aircraft, byte[] Original, byte[] Updated)
    {
        internal string Name => Aircraft.Name;
        internal bool Msfs2024 => Aircraft.Msfs2024;
    }
    internal sealed record Scan(List<Change> Pending, List<Aircraft> Uninitialised, List<string> Unavailable);

    internal static Scan Find(string roaming, string local)
    {
        var aircraft = new List<Aircraft>();
        foreach (bool msfs2024 in new[] { true, false })
        {
            string simulator = msfs2024 ? "MSFS 2024" : "MSFS 2020";
            string store = Path.Combine(local, "Packages", msfs2024
                ? "Microsoft.Limitless_8wekyb3d8bbwe" : "Microsoft.FlightSimulator_8wekyb3d8bbwe");
            string steam = Path.Combine(roaming, msfs2024 ? "Microsoft Flight Simulator 2024" : "Microsoft Flight Simulator");
            foreach (bool isStore in new[] { false, true })
            {
                string state = isStore ? Path.Combine(store, "LocalState") : steam;
                string root = Path.Combine(state, msfs2024 ? @"WASM\MSFS2024" : "Packages");
                string? packages = PackagesPath(isStore ? Path.Combine(store, "LocalCache") : steam);
                for (int model = 6; model <= 9; model++)
                {
                    string folder = $"pmdg-aircraft-73{model}";
                    string name = $"737-{model}00 · {simulator} ({(isStore ? "Store" : "Steam")})";
                    string work = Path.Combine(root, folder, "work");
                    string path = Path.Combine(work, "737_Options.ini");
                    if (Directory.Exists(work) || (packages != null && Installed(packages, folder, isStore)))
                        aircraft.Add(new(name, msfs2024, path));
                }
            }
        }
        return Inspect(aircraft);
    }

    internal static Scan Inspect(IEnumerable<Aircraft> aircraft)
    {
        var result = new Scan([], [], []);
        foreach (var item in aircraft)
        {
            try
            {
                if (!File.Exists(item.FileName)) { result.Uninitialised.Add(item); continue; }
                var original = ReadOptions(item.FileName);
                if (Enable(original) is { } updated)
                    result.Pending.Add(new(item, original, updated));
            }
            catch (Exception ex) when (FileError(ex)) { result.Unavailable.Add(item.Name); }
        }
        return result;
    }

    private static bool FileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    internal static string? PackagesPath(string profile)
    {
        const string key = "InstalledPackagesPath ";
        try
        {
            var cfg = new FileInfo(Path.Combine(profile, "UserCfg.opt"));
            if (!cfg.Exists || cfg.Length > 1024 * 1024) return null;
            foreach (string line in File.ReadLines(cfg.FullName))
            {
                if (!line.TrimStart().StartsWith(key, StringComparison.OrdinalIgnoreCase)) continue;
                string path = line.TrimStart()[key.Length..].Trim().Trim('"');
                if (!Path.IsPathFullyQualified(path) || path.StartsWith('\\') || path.StartsWith('/')) return null;
                path = Path.GetFullPath(path);
                if (new DriveInfo(path).DriveType != DriveType.Fixed) return null;
                return path;
            }
        }
        catch (Exception ex) when (FileError(ex)) { }
        return null;
    }

    private static bool Installed(string packages, string folder, bool store)
    {
        string vendor = store ? "OneStore" : "Steam";
        return Directory.Exists(Path.Combine(packages, "Community", folder)) ||
               Directory.Exists(Path.Combine(packages, "Community2024", folder)) ||
               Directory.Exists(Path.Combine(packages, "Official", vendor, folder)) ||
               Directory.Exists(Path.Combine(packages, "Official2024", vendor, folder));
    }

    internal static bool Running(IEnumerable<Change> changes)
    {
        foreach (bool msfs2024 in changes.Select(c => c.Msfs2024).Distinct())
        {
            var processes = Process.GetProcessesByName(msfs2024 ? "FlightSimulator2024" : "FlightSimulator");
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) return true;
        }
        return false;
    }

    private static byte[] ReadOptions(string path)
    {
        var file = new FileInfo(path);
        if (file.Length is 0 or > 1024 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException();
        return File.ReadAllBytes(path);
    }

    // INI syntax is ASCII. Use a one-to-one byte mapping so an ANSI file and
    // UTF-8 comments, BOM, casing, indentation and mixed line endings survive.
    internal static byte[]? Enable(byte[] bytes)
    {
        if (bytes.Contains((byte)0)) throw new InvalidDataException();
        string text = Encoding.Latin1.GetString(bytes);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        int section = -1, value = -1, offset = 0;
        bool sdk = false, enabled = false, hasSection = false;
        foreach (string line in text.Split('\n'))
        {
            int start = offset;
            offset += line.Length + 1;
            int bom = start == 0 && bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            var content = line.AsSpan(bom);
            int comment = content.IndexOfAny(';', '#');
            if (comment >= 0) content = content[..comment];
            content = content.Trim();
            if (content.StartsWith("["))
            {
                if (!content.EndsWith("]")) throw new InvalidDataException();
                hasSection = true;
                sdk = content[1..^1].Trim().Equals("SDK", StringComparison.OrdinalIgnoreCase);
                if (!sdk) continue;
                if (section >= 0) throw new InvalidDataException();
                section = offset;
            }
            else if (sdk)
            {
                int equals = content.IndexOf('=');
                if ((equals < 0 ? content : content[..equals]).Trim().Equals("EnableDataBroadcast", StringComparison.OrdinalIgnoreCase))
                {
                    if (value >= 0 || equals < 0) throw new InvalidDataException();
                    var setting = content[(equals + 1)..].Trim();
                    if (setting is not ("0" or "1")) throw new InvalidDataException();
                    enabled = setting[0] == '1';
                    value = start + line.IndexOf('=', bom) + 1;
                    while (char.IsWhiteSpace(text[value])) value++;
                }
            }
        }
        if (!hasSection) throw new InvalidDataException();
        if (enabled) return null;
        if (value >= 0) text = text[..value] + "1" + text[(value + 1)..];
        if (!text.EndsWith('\n')) text += newline;
        if (section < 0) text += newline + "[SDK]" + newline;
        if (value < 0)
        {
            if (section < 0 || section >= bytes.Length) section = text.Length;
            text = text.Insert(section, "EnableDataBroadcast=1" + newline);
        }
        if (!text.EndsWith(newline + newline, StringComparison.Ordinal)) text += newline;
        return Encoding.Latin1.GetBytes(text);
    }

    internal static bool Apply(Change change, string backups)
    {
        string path = change.Aircraft.FileName;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Consent covers only the file as seen when the question was asked.
            if (!ReadOptions(path).AsSpan().SequenceEqual(change.Original) ||
                File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)) return false;
            Directory.CreateDirectory(backups);
            string backup = Path.Combine(backups, $"{change.Name} {DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.ini.bak");
            File.Copy(path, backup);
            if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(change.Original)) return false;
            File.WriteAllBytes(temp, change.Updated);
            if (!ReadOptions(path).AsSpan().SequenceEqual(change.Original)) return false;
            File.Replace(temp, path, null);
            return ReadOptions(path).AsSpan().SequenceEqual(change.Updated);
        }
        catch (Exception ex) when (FileError(ex)) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (FileError(ex)) { }
        }
    }
}
