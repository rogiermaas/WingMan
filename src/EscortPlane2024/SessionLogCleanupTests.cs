namespace EscortPlane2024;

internal static class SessionLogCleanupTests
{
    internal static void Run(Action<bool,string> check)
    {
        var temp=Directory.CreateTempSubdirectory("WingMan-logs-");
        try
        {
            var now=new DateTime(2026,12,23,12,0,0,DateTimeKind.Utc);
            const string line="{\"timestamp\":\"2026-09-18T12:00:00Z\",\"kind\":\"session_started\",\"data\":{}}\n";
            int pid=0;
            string Create(int age,string kind="session_ended",string? name=null)
            {
                var file=Path.Combine(temp.FullName,name??$"WingMan-20260918-120000-{++pid}.jsonl");
                File.WriteAllText(file,line+line.Replace("session_started",kind));
                File.SetLastWriteTimeUtc(file,now.AddDays(-age));
                return file;
            }
            var active=Create(35);
            var recent=Create(13);
            var closed=Create(14);
            var failed=Create(21,"fatal_error");
            var partial=Create(29,"speed_limits_initialized");
            var expired=Create(30,"update_error");
            var locked=Create(31);
            var other=Create(90,name:"WingMan-export.jsonl");
            var unknown=Create(35);
            File.WriteAllText(unknown,"user file\n");
            File.SetLastWriteTimeUtc(unknown,now.AddDays(-35));
            var parts=temp.CreateSubdirectory("diagnostic-parts");
            var queue=Create(50,name:Path.Combine(parts.FullName,"WingMan-20260918-120000-402.jsonl"));
            using var busy=new FileStream(locked,FileMode.Open,FileAccess.Write,FileShare.Read);
            SessionLogCleanup.Prune(temp.FullName,active,now);
            check(!File.Exists(closed)&&!File.Exists(expired),"Expire closed logs at 14 days and interrupted logs at 30 days");
            check(File.Exists(failed)&&File.Exists(partial)&&File.Exists(recent),"Retain recent issues and current sessions");
            check(File.Exists(active)&&File.Exists(locked),"Never delete active or open logs");
            check(File.Exists(queue)&&File.Exists(other)&&File.Exists(unknown),"Keep subdirectories, exports and unrecognised data");
        }
        finally { temp.Delete(true); }
    }
}
