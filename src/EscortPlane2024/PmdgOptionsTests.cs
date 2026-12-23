using System.Text;

namespace EscortPlane2024;

internal static class PmdgOptionsTests
{
    internal static void Run(Action<bool, string> check)
    {
        static string? Edited(string ini) => PmdgOptions.Enable(Encoding.Latin1.GetBytes(ini)) is { } updated ?
            Encoding.Latin1.GetString(updated) : null;
        const string key = "EnableDataBroadcast=1";
        const string full = "[SDK]\n" + key + "\n\n";
        check(Edited("[UserOptions]\nModel=sim\n") == "[UserOptions]\nModel=sim\n\n" + full,
            "PMDG adds a missing SDK section");
        check(Edited("[Other]\r\n[SDK]") == "[Other]\r\n[SDK]\r\n" + key + "\r\n\r\n",
            "PMDG completes final SDK header with the original CRLF convention");
        check(Edited("[SDK]\n;EnableDataBroadcast=1\nEnableCDUBroadcast.0=0\n[Other]\n"+key) ==
            "[SDK]\n" + key + "\n;EnableDataBroadcast=1\nEnableCDUBroadcast.0=0\n[Other]\n"+key+"\n\n",
            "PMDG ignores comments and other sections and leaves CDU sharing alone");
        check(Edited(" [sDK] ; ok\r\n  enableDataBroadcast = 1  # already on") == null,
            "PMDG skips enabled files regardless of casing and spaces");
        check(Edited("[SDK]\nEnabled=0\nEnableDataBroadcast = 0 ; comment\n[User]\nName=André\n\n") ==
            "[SDK]\nEnabled=0\nEnableDataBroadcast = 1 ; comment\n[User]\nName=André\n\n",
            "PMDG retains ANSI, inline comments and unrelated options");
        foreach (var invalid in new[] { "", "not an ini", "[SDK]\nEnableDataBroadcast=2", full + full,
            full + "EnableDataBroadcast=0", "[SDK]\n\0", "[SDK\n" + key })
        {
            bool rejected = false;
            try { Edited(invalid); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "PMDG skips invalid or ambiguous settings");
        }

        var root = Directory.CreateTempSubdirectory("WingMan-Pmdg-");
        try
        {
            string roaming = Path.Combine(root.FullName, "Roaming"), local = Path.Combine(root.FullName, "Local");
            string backups = Path.Combine(root.FullName, "Backups");
            PmdgOptions.Scan Scan() => PmdgOptions.Find(roaming, local);
            string profile = Path.Combine(roaming, "Microsoft Flight Simulator 2024");
            string packages = Path.Combine(root.FullName, "Packages");
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "UserCfg.opt"), $"InstalledPackagesPath \"{packages}\"\n");
            Directory.CreateDirectory(Path.Combine(packages, @"Community\pmdg-aircraft-738-liveries"));
            Directory.CreateDirectory(Path.Combine(packages, @"Community\pmdg-aircraft-77w"));
            check(Scan() is { Pending.Count: 0, Uninitialised.Count: 0 }, "PMDG ignores liveries and other families");
            Directory.CreateDirectory(Path.Combine(packages, @"Community\pmdg-aircraft-738"));
            string file = Path.Combine(profile, @"WASM\MSFS2024\pmdg-aircraft-738\work\737_Options.ini");
            var firstLoad = Scan();
            check(firstLoad is { Pending.Count: 0, Uninitialised.Count: 1 } && !File.Exists(file),
                "PMDG installation alone does not authorise creating options");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            const string original = "[SDK]\r\nEnableDataBroadcast=0\r\n[User]\r\nPilot=François\r\n\r\n";
            File.WriteAllText(file, original, Encoding.UTF8);
            byte[] before = File.ReadAllBytes(file);
            var change = PmdgOptions.Inspect(firstLoad.Uninitialised).Pending.Single();
            check(change.Aircraft.FileName == file && Scan().Pending.Single().Aircraft == change.Aircraft,
                "PMDG first load is detected without another WingMan startup");
            check(change.Msfs2024 && change.Name.Contains("737-800") && change.Name.Contains("Steam") &&
                before.SequenceEqual(File.ReadAllBytes(file)) && !Directory.Exists(backups),
                "PMDG Steam 2024 check is read-only before consent");
            File.AppendAllText(file, "Other=123");
            check(!PmdgOptions.Apply(change, backups) && File.ReadAllText(file).EndsWith("Other=123") &&
                !Directory.Exists(backups), "PMDG protects changes made after the prompt");
            File.WriteAllBytes(file, before);
            File.SetAttributes(file, FileAttributes.ReadOnly);
            try { check(!PmdgOptions.Apply(change, backups), "PMDG respects read-only configuration"); }
            finally { File.SetAttributes(file, FileAttributes.Normal); }
            check(PmdgOptions.Apply(change, backups) && Scan().Pending.Count == 0,
                "PMDG authorised change verified and idempotent on restart");
            check(File.ReadAllBytes(Directory.GetFiles(backups).Single()).SequenceEqual(before) &&
                File.ReadAllBytes(file).SequenceEqual(Encoding.UTF8.Preamble.ToArray()
                .Concat(Encoding.UTF8.GetBytes(original.Replace("=0","=1")))),
                "PMDG byte-exact backup and UTF-8 BOM preserved");
            foreach (var path in new[] {
                Path.Combine(local, @"Packages\Microsoft.Limitless_8wekyb3d8bbwe\LocalState\WASM\MSFS2024\pmdg-aircraft-739"),
                Path.Combine(roaming, @"Microsoft Flight Simulator\Packages\pmdg-aircraft-737"),
                Path.Combine(local, @"Packages\Microsoft.FlightSimulator_8wekyb3d8bbwe\LocalState\Packages\pmdg-aircraft-736") })
            {
                Directory.CreateDirectory(Path.Combine(path, "work"));
                File.WriteAllText(Path.Combine(path, "work", "737_Options.ini"), "[User]\n");
            }
            var scan = Scan();
            check(scan.Pending.Count == 3 && scan.Pending.Count(c=>c.Msfs2024) == 1 &&
                scan.Pending.Count(c=>c.Name.Contains("Store")) == 2, "PMDG detects each simulator, store and NG3 variant independently");
            File.WriteAllText(file, full + full);
            check(Scan() is { Unavailable.Count: 1, Pending.Count: 3 } && File.ReadAllText(file) == full + full,
                "A malformed PMDG file never prevents a separate installation from being detected");
        }
        finally
        {
            if (root.Name.StartsWith("WingMan-Pmdg-", StringComparison.Ordinal) &&
                Path.GetRelativePath(Path.GetTempPath(), root.FullName) == root.Name) root.Delete(true);
        }
    }
}
