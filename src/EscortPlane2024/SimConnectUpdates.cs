using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EscortPlane2024;

internal sealed record SimConnectRelease(string Version, string Simulator, string Architecture, string Sha256, int Size);

internal static class SimConnectUpdates
{
    private static readonly Uri RuntimeRoot = new("https://wingman.rogiermaas.nl/runtime/");
    private static string Cache => Path.Combine(UserPreferences.DataRoot, "SimConnectRuntimes");
    private const string ManifestName = "wingman-runtime.json";
    private static readonly Version FallbackVersion = new(1, 7, 3);

    internal static SimConnectRelease Verify(SignedRelease envelope, string? publicKey = null)
    {
        var payload = ApplicationUpdates.VerifyPayload(envelope, publicKey);
        var release = JsonSerializer.Deserialize<SimConnectRelease>(payload, RelayClient.Json);
        if (release == null || release.Simulator != "msfs2024" || release.Architecture != "win-x64"
            || release.Version == null || !Regex.IsMatch(release.Version, @"^\d{1,5}\.\d{1,5}\.\d{1,5}$")
            || !Version.TryParse(release.Version, out var version) || version <= FallbackVersion || version.ToString(3) != release.Version
            || release.Sha256 == null || !Regex.IsMatch(release.Sha256, "^[a-fA-F0-9]{64}$")
            || release.Size is <= 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Unsupported SimConnect release");
        return release;
    }

    private static bool Matches(ReadOnlySpan<byte> bytes, SimConnectRelease release) => bytes.Length == release.Size
        && Convert.ToHexString(SHA256.HashData(bytes)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(Version Version, string Path)> Cached(string cache, string? publicKey = null)
    {
        if (!Directory.Exists(cache)) yield break;
        foreach (var directory in Directory.EnumerateDirectories(cache))
        {
            (Version Version, string Path)? accepted = null;
            try
            {
                var meta = new FileInfo(Path.Combine(directory, ManifestName));
                if (!meta.Exists || meta.Length > 20_000) continue;
                var signed = JsonSerializer.Deserialize<SignedRelease>(File.ReadAllBytes(meta.FullName), RelayClient.Json);
                if (signed == null) continue;
                var release = Verify(signed, publicKey);
                if (Path.GetFileName(directory) != release.Version) continue;
                var binary = new FileInfo(Path.Combine(directory, "SimConnect.dll"));
                if (binary.Exists && binary.Length == release.Size && Matches(File.ReadAllBytes(binary.FullName), release))
                    accepted = (Version.Parse(release.Version), binary.FullName);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or FormatException or CryptographicException) { }
            if (accepted is { } entry) yield return entry;
        }
    }

    public static IEnumerable<string> VerifiedPaths() => Cached(Cache).OrderByDescending(entry => entry.Version).Select(entry => entry.Path);

    private static (SimConnectRelease Release, byte[] Manifest, byte[] Binary, byte[] License)? ReadBundled()
    {
        var assembly = typeof(Program).Assembly;
        using var metadata = assembly.GetManifestResourceStream("simconnect-runtime.json");
        if (metadata == null) return null;
        using var binary = assembly.GetManifestResourceStream("simconnect-runtime.dll")
            ?? throw new InvalidDataException("Bundled SimConnect DLL is missing");
        using var license = assembly.GetManifestResourceStream("simconnect-runtime-license.pdf")
            ?? throw new InvalidDataException("Bundled SimConnect license is missing");
        if (metadata.Length is <= 0 or > 20_000 || license.Length is <= 0 or > 4 * 1024 * 1024)
            throw new InvalidDataException("Bundled SimConnect metadata or license size is invalid");
        var manifestBytes = new byte[(int)metadata.Length];
        metadata.ReadExactly(manifestBytes);
        var signed = JsonSerializer.Deserialize<SignedRelease>(manifestBytes, RelayClient.Json)
            ?? throw new InvalidDataException("Missing signed SimConnect metadata");
        var release = Verify(signed);
        if (binary.Length != release.Size) throw new InvalidDataException("Bundled SimConnect size differs from the signed manifest");
        var dll = new byte[release.Size];
        binary.ReadExactly(dll);
        if (!Matches(dll, release)) throw new InvalidDataException("Bundled SimConnect hash differs from the signed manifest");
        var licenseBytes = new byte[(int)license.Length];
        license.ReadExactly(licenseBytes);
        return (release, manifestBytes, dll, licenseBytes);
    }

    public static bool ValidateBundle() => ReadBundled() != null;

    public static async Task<string?> StageBundleAsync()
    {
        var bundle = ReadBundled();
        if (bundle is not { } assets) return null;
        if (Cached(Cache).Any(item => item.Version >= Version.Parse(assets.Release.Version))) return null;
        await StageVerifiedAsync(assets.Release, assets.Manifest, assets.Binary, Cache, CancellationToken.None, assets.License).ConfigureAwait(false);
        return assets.Release.Version;
    }

    internal static async Task<string?> StageAsync(HttpClient client, CancellationToken cancellation,
        Uri? root = null, string? cache = null, string? publicKey = null)
    {
        root ??= RuntimeRoot; cache ??= Cache;
        using var response = await client.GetAsync(new Uri(root, ManifestName), HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NoContent) return null;
        response.EnsureSuccessStatusCode();
        using var metadata = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        var buffer = new byte[20_001];
        var length = await metadata.ReadAtLeastAsync(buffer, buffer.Length, false, cancellation).ConfigureAwait(false);
        if (length == buffer.Length) throw new InvalidDataException("SimConnect manifest is too large");
        var bytes = buffer.AsMemory(0, length);
        var signed = JsonSerializer.Deserialize<SignedRelease>(bytes.Span, RelayClient.Json)
            ?? throw new InvalidDataException("Missing SimConnect metadata");
        var release = Verify(signed, publicKey);
        var version = Version.Parse(release.Version);
        if (Cached(cache, publicKey).Any(item => item.Version >= version)) return null;

        using var download = await client.GetAsync(new Uri(root, $"msfs2024-{release.Version}/SimConnect.dll"),
            HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        download.EnsureSuccessStatusCode();
        if (download.Content.Headers.ContentLength is { } size && size != release.Size)
            throw new InvalidDataException("Unexpected SimConnect download size");
        using var input = await download.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        var binary = new byte[release.Size];
        await input.ReadExactlyAsync(binary, cancellation).ConfigureAwait(false);
        if (await input.ReadAsync(new byte[1], cancellation).ConfigureAwait(false) != 0 || !Matches(binary, release))
            throw new InvalidDataException("SimConnect download failed verification");

        await StageVerifiedAsync(release, bytes, binary, cache, cancellation).ConfigureAwait(false);
        return release.Version;
    }

    private static async Task StageVerifiedAsync(SimConnectRelease release, ReadOnlyMemory<byte> signed, byte[] binary,
        string cache, CancellationToken cancellation, byte[]? license = null)
    {
        var directory = Path.Combine(cache, release.Version);
        Directory.CreateDirectory(directory);
        // The manifest is the commit marker. The loader rechecks it and the
        // entire DLL before the next process uses the new directory.
        await ReplaceAsync(Path.Combine(directory, "SimConnect.dll"), binary, cancellation).ConfigureAwait(false);
        if (license != null) await ReplaceAsync(Path.Combine(directory, "MSFS SDK EULA.pdf"), license, cancellation).ConfigureAwait(false);
        await ReplaceAsync(Path.Combine(directory, ManifestName), signed, cancellation).ConfigureAwait(false);
    }

    private static async Task ReplaceAsync(string destination, ReadOnlyMemory<byte> bytes, CancellationToken cancellation)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellation).ConfigureAwait(false);
            File.Move(temporary, destination, true);
        }
        finally { File.Delete(temporary); }
    }
}
