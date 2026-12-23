using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EscortPlane2024;

internal static class SessionLogCleanup
{
    private static readonly Regex Name = new(@"\AWingMan-([0-9]{8}-[0-9]{6})-[1-9][0-9]{0,9}\.jsonl\z",
        RegexOptions.CultureInvariant);

    // One level only. Never include report parts, saved exports, or other programs' logs.
    internal static void Run(string active)
    {
        var folders = new[] { Path.Combine(AppContext.BaseDirectory, "logs"), Path.Combine(UserPreferences.DataRoot, "logs") };
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            Prune(folder,active,DateTime.UtcNow);
    }

    private static bool AccessError(Exception ex) => ex is IOException or UnauthorizedAccessException
        or System.Security.SecurityException or NotSupportedException;

    internal static void Prune(string folder, string active, DateTime utc)
    {
        try
        {
            var dir=new DirectoryInfo(folder);
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint)!=0) return;
            foreach (var file in dir.EnumerateFiles("WingMan-*.jsonl", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (file.FullName.Equals(active,StringComparison.OrdinalIgnoreCase) ||
                        (file.Attributes & (FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0) continue;
                    var match=Name.Match(file.Name);
                    if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value,"yyyyMMdd-HHmmss",
                        CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var created)
                        || utc-created<TimeSpan.FromDays(14) || utc-file.LastWriteTimeUtc<TimeSpan.FromDays(14)) continue;
                    // Windows refuses this handle if another process still has the log open for writing.
                    using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Delete);
                    file.Refresh();
                    if (Expired(stream,utc-file.LastWriteTimeUtc)) File.Delete(file.FullName);
                }
                catch (Exception ex) when (AccessError(ex) || ex is JsonException) { }
            }
        }
        catch (Exception ex) when (AccessError(ex)) { }
    }

    // Inspect only the first line and a small tail, even for large early test logs.
    internal static bool Expired(Stream stream,TimeSpan age)
    {
        if (age<TimeSpan.FromDays(14)) return false;
        if (stream.Length==0) return true;
        var block=new byte[(int)Math.Min(stream.Length,8192)];
        stream.ReadExactly(block);
        int newline=Array.IndexOf(block,(byte)'\n');
        if (newline<0) return false;
        using var entry=JsonDocument.Parse(Encoding.UTF8.GetString(block,0,newline).TrimStart('\uFEFF'));
        var root=entry.RootElement;
        if (root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("timestamp",out var stamp) ||
            stamp.ValueKind!=JsonValueKind.String || !stamp.TryGetDateTimeOffset(out _) ||
            !root.TryGetProperty("kind",out var kind) || kind.ValueKind!=JsonValueKind.String ||
            !root.TryGetProperty("data",out _)) return false;
        if (age>=TimeSpan.FromDays(30)) return true;
        stream.Seek(-block.Length,SeekOrigin.End);
        stream.ReadExactly(block);
        var tail=Encoding.UTF8.GetString(block);
        return (tail.Contains("\"kind\":\"session_ended\"") || tail.Contains("\"kind\":\"disconnected\""))
            && !tail.Contains("_error\"") && !tail.Contains("_failed\"");
    }
}
