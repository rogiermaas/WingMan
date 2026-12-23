namespace EscortPlane2024;

internal sealed partial class MainForm
{
    // The WebView sees only the affected models. No paths or INI data cross
    // the UI boundary, and a response is valid for one prompt only.
    private sealed record PmdgPrompt(string Id, bool Ask, string[] Models, bool Running, string[] Failed);
    private PmdgPrompt? pmdgSetup;
    private List<PmdgOptions.Change> pmdgChanges = [];
    private bool savingPmdg;

    private async Task CheckPmdgSetup()
    {
        try
        {
            var scan = await Task.Run(() => PmdgOptions.Find(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
            if (closing || IsDisposed) return;
            if (scan.Uninitialised.Count > 0)
                Notice("PMDG", "Load this 737 once. WingMan will check again when PMDG creates its settings file." +
                    " · " + string.Join(", ", scan.Uninitialised.Select(c => c.Name)));
            while (!closing && !IsDisposed)
            {
                if (scan.Unavailable.Count > 0)
                    Notice("PMDG", "Cannot read 737_Options.ini. Check the file after closing MSFS." +
                        " · " + string.Join(", ", scan.Unavailable));
                if (scan.Pending.Count > 0)
                {
                    pmdgChanges = scan.Pending;
                    pmdgSetup = new(Guid.NewGuid().ToString("N"), true, scan.Pending.Select(c => c.Name).ToArray(),
                        PmdgOptions.Running(scan.Pending), []);
                }
                if (scan.Uninitialised.Count == 0) return;
                // A first load can create the INI later, even on simulator exit.
                // Only revisit those specific missing files, never a declined prompt.
                do
                {
                    await Task.Delay(TimeSpan.FromSeconds(15));
                    if (closing || IsDisposed) return;
                } while (pmdgSetup != null || savingPmdg || Busy);
                scan = await Task.Run(() => PmdgOptions.Inspect(scan.Uninitialised));
            }
        }
        catch (Exception ex)
        {
            log.Write("pmdg_check_failed", new { error = ex.GetType().Name });
            if (!closing && !IsDisposed) Notice("PMDG", "Cannot read 737_Options.ini. Check the file after closing MSFS.");
        }
    }

    private async Task AnswerPmdgSetup(string? id, bool allow)
    {
        if (pmdgSetup is not { } prompt || prompt.Id != id) return;
        var changes = pmdgChanges;
        pmdgSetup = null;
        pmdgChanges = [];
        if (!prompt.Ask || !allow || Busy) return;

        savingPmdg = true;
        try
        {
            var saved = await Task.Run(() =>
            {
                string backups = Path.Combine(UserPreferences.DataRoot, "Backups", "PMDG");
                return changes.Where(c => PmdgOptions.Apply(c, backups)).ToArray();
            });
            if (closing || IsDisposed) return;
            string[] failed = changes.Except(saved).Select(c => c.Name).ToArray();
            bool running = PmdgOptions.Running(saved);
            pmdgSetup = new(Guid.NewGuid().ToString("N"), false, saved.Select(c => c.Name).ToArray(), running, failed);
            if (saved.Length > 0)
                Notice("PMDG", running ? "Finish your flight, then restart MSFS to use the new setting." : "Cockpit data sharing enabled.");
            if (failed.Length > 0) Notice("PMDG", "Could not confirm the change. Close MSFS and reopen WingMan to try again.");
        }
        catch (Exception ex)
        {
            log.Write("pmdg_setup_failed", new { error = ex.GetType().Name });
            if (!closing && !IsDisposed) Notice("PMDG", "Could not confirm the change. Close MSFS and reopen WingMan to try again.");
        }
        finally { savingPmdg = false; }
    }
}
