using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EscortPlane2024;

internal sealed record DiagnosticPart(int Schema, string Version, string Session, int Part, bool Final, double[][] Samples, double[][] Events)
{
    internal string Receipt => Session + "-" + Part.ToString("D9", System.Globalization.CultureInfo.InvariantCulture);
}

// The UI thread batches immutable numeric rows. Only the single background
// worker touches files or the network. A slow relay must not delay guidance.
internal sealed class DiagnosticStream
{
    internal const int Limit = 128 * 1024 * 1024;
    private static readonly Regex Filename = new(@"^part-[0-9a-f]{32}-[0-9]{9}\.json(?:\.gz)?$", RegexOptions.CultureInvariant);
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string folder;
    private readonly int budget;
    private readonly Func<byte[], byte[]> compress;
    private readonly string session = Guid.NewGuid().ToString("N");
    private readonly List<double[]> samples = [], events = [];
    private readonly ConcurrentQueue<DiagnosticPart> pending = new();
    private readonly Queue<FileInfo> disk = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Func<Uri, string, string, byte[], CancellationToken, Task<bool>> deliver;
    private int sequence, rawSize, failures;
    private long skipped;
    private DateTimeOffset opened, nextWork, retry;
    private Task worker = Task.CompletedTask;
    private CancellationTokenSource? active;
    private volatile UploadPolicy policy = UploadPolicy.Parked;
    private volatile bool uploading;
    private DateTimeOffset nextUpload;
    internal bool Uploading => uploading;
    private bool loaded, closed;
    private string? key;
    private Uri? server;
    private volatile int count, used, sent;
    private volatile bool blocked;
    private volatile string status = "Waiting for relay";
    internal int Count => count + pending.Count;
    internal int Used => used;
    internal int Sent => sent;
    internal long Skipped => skipped;
    internal bool Blocked => blocked;
    internal string Status => status;
    internal Task Idle => worker;
    internal DiagnosticStream(string folder, int budget = Limit,
        Func<Uri, string, string, byte[], CancellationToken, Task<bool>>? sender = null, Func<byte[], byte[]>? compressor = null)
    {
        this.folder = folder; this.budget = budget; deliver = sender ?? PostAsync;
        compress = compressor ?? Gzip;
    }
    internal static bool Trusted(Uri server) => server.IsAbsoluteUri && server.UserInfo.Length == 0 &&
        (server.IsLoopback && Program.DemoMode || server.Scheme == "https" && server.IsDefaultPort &&
         server.Host.Equals("wingman.rogiermaas.nl", StringComparison.OrdinalIgnoreCase));
    internal void Add(DateTimeOffset now, bool sample, double[] row)
    {
        if (closed) return;
        if (blocked || pending.Count >= 8) { skipped++; return; }
        if (opened == default) opened = now;
        if (skipped > lastGap)
        {
            events.Add([sample ? row[0] * 1000 : row[0], sample ? 0 : row[1], 13, 1, skipped - lastGap, 0]);
            lastGap = skipped; rawSize += 128;
        }
        (sample ? samples : events).Add(row);
        rawSize += JsonSerializer.SerializeToUtf8Bytes(row).Length + 1;
        if (rawSize >= 64 * 1024 || samples.Count + events.Count >= 3000) Seal(false);
    }
    private long lastGap;
    private void Seal(bool final)
    {
        if (rawSize == 0 && (!final || sequence == 0 && skipped == 0)) return;
        if (final && skipped > lastGap) events.Add([events.LastOrDefault()?[0] ?? 0, 0, 13, 1, skipped - lastGap, 0]);
        pending.Enqueue(new(3, ApplicationUpdates.Version, session, sequence++, final, samples.ToArray(), events.ToArray()));
        samples.Clear(); events.Clear(); rawSize = 0; opened = default;
    }
    internal void Tick(DateTimeOffset now, Uri? address, string? authorization, UploadPolicy priority = UploadPolicy.Parked)
    {
        if (closed) return;
        var oldPolicy = policy;
        policy = priority;
        if (priority == UploadPolicy.Paused || oldPolicy == UploadPolicy.Parked && priority == UploadPolicy.Flying)
            active?.Cancel();
        if (opened != default && now - opened >= TimeSpan.FromSeconds(10)) Seal(false);
        var changed = key != authorization || server != address;
        key = authorization; server = address;
        if (!worker.IsCompleted || !changed && now < nextWork) return;
        nextWork = now.AddSeconds(1);
        if (changed) retry = default;
        active?.Dispose();
        active = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var token = active.Token;
        if (priority == UploadPolicy.Parked) nextUpload = default;
        worker = Task.Run(() => Pump(now, address, authorization, token));
    }
    private void Load()
    {
        if (loaded) return;
        Directory.CreateDirectory(folder);
        if (new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        foreach (var temp in new DirectoryInfo(folder).EnumerateFiles("part-*.json*.writing"))
        {
            if (temp.Attributes.HasFlag(FileAttributes.ReparsePoint) || !Filename.IsMatch(temp.Name[..^8])) continue;
            // A completed flush can survive an interrupted rename. Quarantine
            // a partial write instead of stalling valid reports behind it.
            var target = temp.FullName[..^8];
            if (!File.Exists(target) && ValidFile(temp, target)) File.Move(temp.FullName, target);
            else File.Move(temp.FullName, temp.FullName + ".incomplete-" + Guid.NewGuid().ToString("N"));
        }
        var files = new DirectoryInfo(folder).EnumerateFiles("part-*.json*")
           .Where(f => Filename.IsMatch(f.Name) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
           .OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToArray();
        disk.Clear(); used = 0;
        foreach (var f in files) { disk.Enqueue(f); used += Cost(f.Length); }
        count = disk.Count; loaded = true;
    }
    private static int Cost(long bytes) => checked((int)((bytes + 4095) / 4096) * 4096);
    private static bool ValidFile(FileInfo file, string finalPath)
    {
        if (file.Length > 256 * 1024) return false;
        try
        {
            using var input = file.OpenRead();
            bool zipped = finalPath.EndsWith(".gz", StringComparison.Ordinal);
            using var gzip = zipped ? new GZipStream(input, CompressionMode.Decompress) : null;
            var bytes = new byte[256 * 1024 + 1];
            int n = ((Stream?)gzip ?? input).ReadAtLeast(bytes, bytes.Length, false);
            if (n == bytes.Length) return false;
            var part = JsonSerializer.Deserialize<DiagnosticPart>(bytes.AsSpan(0, n), RelayClient.Json);
            return part is { Schema: 3, Samples: not null, Events: not null } &&
                Path.GetFileName(finalPath) == "part-" + part.Receipt + (zipped ? ".json.gz" : ".json");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { return false; }
    }
    internal static byte[] Gzip(byte[] bytes)
    {
        using var buffer = new MemoryStream();
        using (var gz = new GZipStream(buffer, CompressionLevel.Fastest, true))
            gz.Write(bytes);
        return buffer.ToArray();
    }
    private void Persist()
    {
        Load();
        while (pending.TryPeek(out var part))
        {
            // Serialize once. A codec failure must never drop the original
            // rows or affect a later batch, and is distinct from a disk error.
            var raw = JsonSerializer.SerializeToUtf8Bytes(part, RelayClient.Json);
            byte[] payload;
            try { payload = compress(raw); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException
                or InvalidOperationException or TypeInitializationException or DllNotFoundException or EntryPointNotFoundException)
            { payload = raw; }
            if (used + Cost(payload.Length) > budget) { blocked = true; status = "Queue full · recording paused"; return; }
            var path = Path.Combine(folder, "part-" + part.Receipt + (payload == raw ? ".json" : ".json.gz"));
            var temp = path + ".writing";
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try { f.Write(payload); f.Flush(true); }
                catch (IOException) { f.Dispose(); File.Delete(temp); throw; }
            }
            File.Move(temp, path);
            disk.Enqueue(new FileInfo(path)); used += Cost(payload.Length); count = disk.Count;
            pending.TryDequeue(out _);
        }
        // Reserve headroom for the in-flight batches and the closing marker.
        blocked = used >= budget - Math.Min(budget / 4, 1024 * 1024);
        if (blocked) status = "Queue full · recording paused";
    }
    private async Task Pump(DateTimeOffset now, Uri? address, string? authorization, CancellationToken cancel)
    {
        try
        {
            Persist();
            if (address == null || !Trusted(address) || string.IsNullOrEmpty(authorization))
            { if (!blocked) status = "Waiting for compatible relay"; return; }
            if (!disk.TryPeek(out var file)) { if (!blocked) status = "Ready"; return; }
            if (policy == UploadPolicy.Paused) { if (!blocked) status = "Waiting for stable ping"; return; }
            if (now < nextUpload || now < retry) return;
            var id = file.Name[5..file.Name.IndexOf('.', 5)];
            if (file.Length > 256 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
            byte[] data = await File.ReadAllBytesAsync(file.FullName, cancel);
            cancel.ThrowIfCancellationRequested();
            if (policy == UploadPolicy.Paused) return;
            nextUpload = now.AddSeconds(policy == UploadPolicy.Parked ? 1 : 4);
            uploading = true;
            try
            {
                if (!await deliver(address, authorization, id, data, cancel))
                { Retry(now); return; }
            }
            finally { uploading = false; }
            var size = Cost(file.Length);
            file.Delete(); disk.Dequeue(); count = disk.Count; used -= size; sent++; failures = 0; retry = default;
            status = "Confirmed";
            Persist();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { Retry(now); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
        { blocked = true; status = "Check local storage"; retry = now.AddSeconds(5); }
    }
    private void Retry(DateTimeOffset now)
    {
        var delay = Math.Min(120, 1 << Math.Min(++failures, 7));
        retry = now.AddSeconds(delay);
        if (!blocked) status = "Retrying in " + delay + " s";
    }
    // Pace the HTTP request separately from the live WebSocket. A cancelled
    // upload keeps its file, including when a receipt was lost in transit.
    private sealed class Paced(byte[] body, bool parked) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = body.Length; return true; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            int step = parked ? 8192 : 1024;
            for (int offset = 0; offset < body.Length; offset += step)
            {
                if (offset > 0) await Task.Delay(125, token);
                await stream.WriteAsync(body.AsMemory(offset, Math.Min(step, body.Length - offset)), token);
                if (offset + step < body.Length) await stream.FlushAsync(token);
            }
        }
    }
    private async Task<bool> PostAsync(Uri address, string key, string id, byte[] data, CancellationToken cancel)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "/v1/diagnostics/parts"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        req.Content = new Paced(data, policy == UploadPolicy.Parked);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(data is [0x1f, 0x8b, ..] ? "application/gzip" : "application/json");
        using var response = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancel);
        return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created &&
            response.Headers.TryGetValues("WingMan-Receipt", out var values) && values.SequenceEqual([id]);
    }
    internal async Task FinishAsync(bool discard = false)
    {
        if (closed) return;
        closed = true;
        if (!discard) Seal(true);
        stop.Cancel();
        await worker.ConfigureAwait(false);
        active?.Dispose();
        if (policy == UploadPolicy.Parked) nextUpload = default;
        await Task.Run(async () =>
        {
            if (discard)
            {
                Load();
                foreach (var f in disk) f.Delete();
                while (pending.TryDequeue(out _)) { }
                disk.Clear(); count = used = 0;
            }
            else
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await Pump(DateTimeOffset.UtcNow, server, key, timeout.Token);
                if (!pending.IsEmpty) throw new IOException("Unwritten diagnostic parts. Save a local copy.");
            }
        }).ConfigureAwait(false);
        stop.Dispose();
    }
}
