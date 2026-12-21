using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace EscortPlane2024;

internal static class RuntimeTests
{
    private sealed class Response(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }
    private sealed class RuntimeFeed(byte[] signed, byte[] binary) : HttpMessageHandler
    {
        public int BinaryRequests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/SimConnect.dll", StringComparison.Ordinal))
            {
                BinaryRequests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(binary) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(signed) });
        }
    }
    internal static void Run(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "WingMan-runtime-test-" + Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(root, "SimConnect.dll");
        foreach (var size in new[] { 1, SimConnectRuntime.ByteCount })
        {
            using var client = new HttpClient(new Response(new byte[size]));
            bool rejected = false;
            try { SimConnectRuntime.InstallAsync(client, [destination]).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected && !Directory.Exists(root), size == 1 ? "Wrong-sized runtime never reaches disk" : "Tampered runtime never reaches disk");
        }
        using var key = RSA.Create(2048);
        var publicKey = key.ExportSubjectPublicKeyInfoPem();
        var uri = new Uri("https://test.invalid/runtime/");
        byte[] binary = [1, 2, 3];
        byte[] Sign(string version)
        {
            var manifest = new SimConnectRelease(version, "msfs2024", "win-x64", Convert.ToHexString(SHA256.HashData(binary)), binary.Length);
            var data = JsonSerializer.SerializeToUtf8Bytes(manifest, RelayClient.Json);
            var signature = key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return JsonSerializer.SerializeToUtf8Bytes(new SignedRelease(Convert.ToBase64String(data), Convert.ToBase64String(signature)), RelayClient.Json);
        }
        string? CheckFeed(RuntimeFeed feed)
        {
            using var client = new HttpClient(feed);
            return SimConnectUpdates.StageAsync(client, CancellationToken.None, uri, root, publicKey).GetAwaiter().GetResult();
        }
        try
        {
            var signed = Sign("1.8.3");
            var feed = new RuntimeFeed(signed, binary);
            check(CheckFeed(feed) == "1.8.3" && File.ReadAllBytes(Path.Combine(root, "1.8.3", "SimConnect.dll")).SequenceEqual(binary),
                "A signed SimConnect download is installed in its own versioned folder");
            var older = new RuntimeFeed(Sign("1.8.2"), binary);
            check(CheckFeed(older) == null && older.BinaryRequests == 0, "Signed older runtime offers cannot downgrade the local cache");
            foreach (var (badFeed, expected) in new[]
            {
                (new RuntimeFeed(Sign("1.8.4"), [3, 2, 1]), "Signed manifest with altered runtime bytes is rejected"),
                (new RuntimeFeed(JsonSerializer.SerializeToUtf8Bytes(new SignedRelease(
                    Convert.ToBase64String([1, 2, 3]), Convert.ToBase64String(new byte[256])), RelayClient.Json), binary),
                    "Untrusted runtime metadata is rejected before use")
            })
            {
                var rejected = false;
                try { CheckFeed(badFeed); }
                catch (InvalidDataException) { rejected = true; }
                check(rejected && !Directory.Exists(Path.Combine(root, "1.8.4")), expected);
            }
        }
        finally
        {
            foreach (var name in new[] { "SimConnect.dll", "wingman-runtime.json" })
                File.Delete(Path.Combine(root, "1.8.3", name));
            if (Directory.Exists(Path.Combine(root, "1.8.3"))) Directory.Delete(Path.Combine(root, "1.8.3"));
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }
    internal static async Task<int> Integration(Diagnostics log)
    {
        var root = Path.Combine(Path.GetTempPath(), "WingMan-runtime-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var existing = Path.Combine(root, "existing", "SimConnect.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        await File.WriteAllTextAsync(existing, "Preserve this existing SDK file");
        var target = Path.Combine(root, "fallback", "SimConnect SDK", "lib", "SimConnect.dll");
        nint handle = 0;
        try
        {
            using var client = new HttpClient();
            var installed = await SimConnectRuntime.InstallAsync(client, [existing, target]);
            if (installed != target || await File.ReadAllTextAsync(existing) != "Preserve this existing SDK file") throw new Exception("Existing SDK file was not preserved");
            SimConnectRuntime.Validate(await File.ReadAllBytesAsync(target));
            handle = NativeLibrary.Load(target);
            foreach (var export in new[] { "SimConnect_Open", "SimConnect_SubscribeToCommBusEvent", "SimConnect_CameraGet" })
                if (!NativeLibrary.TryGetExport(handle, export, out _)) throw new Exception("Missing runtime export " + export);
            log.Write("runtime_integration_summary", new { passed = true, download = SimConnectRuntime.DownloadUrl, existingSdkPreserved = true, fallbackInstalled = true, nativeLoad = true });
            return 0;
        }
        finally
        {
            if (handle != 0) NativeLibrary.Free(handle);
            // Only files created by this test, under its unique temporary directory.
            var resolved = Path.GetFullPath(root);
            if (!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(resolved).StartsWith("WingMan-runtime-install-", StringComparison.Ordinal)) throw new IOException("Unexpected test cleanup path");
            Directory.Delete(resolved, true);
        }
    }
}
