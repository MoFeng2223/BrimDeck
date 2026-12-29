using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// A file of a release that the app downloads: its plain name, size and SHA-256.
public sealed record UpdatePackage(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256);

// update.json is published with every release and names the installer that belongs to it. "portable" names the
// portable zip; versions before it ignore the field, so file, size and sha256 keep describing the installer.
public sealed record UpdateManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("notes")] ReleaseNotes Notes,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("portable"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UpdatePackage? Portable = null)
{
    public const string FileName = "update.json";
    private const long MaxSize = 1L << 30;

    public static UpdateManifest Parse(string json)
    {
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(json) ?? throw new InvalidDataException("Empty update manifest.");
        return manifest.IsValid ? manifest with { Notes = manifest.Notes ?? ReleaseNotes.Of("") } : throw new InvalidDataException("Invalid update manifest.");
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    // The package a copy downloads: the installer, or for a portable copy the zip (null when the release has none).
    public UpdatePackage? Package(UpdateMode mode) => mode == UpdateMode.Portable ? Portable : new(File, Size, Sha256);

    // Only plain file names are accepted, so a manifest cannot direct the download outside the updates folder.
    private bool IsValid => IsVersion(Version) && IsPackage(new(File, Size, Sha256), ".exe") && (Portable is null || IsPackage(Portable, ".zip"));

    private static bool IsPackage(UpdatePackage package, string extension) => package.Size is > 0 and <= MaxSize &&
        !string.IsNullOrEmpty(package.File) && package.File.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
        package.File.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') &&
        package.Sha256 is { Length: 64 } && package.Sha256.All(char.IsAsciiHexDigit);

    // Major.minor.patch with an optional prerelease label, as in the release tags ("0.3.0", "0.3.0-beta.1").
    // The version also names the tag the installer is downloaded from, so nothing else is accepted.
    private static bool IsVersion(string? value) => value is not null && Regex.IsMatch(value, @"^\d+\.\d+\.\d+(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?\z");
}

// How this copy updates itself: through the installer that registered it, by replacing the files of a portable copy, or
// not at all (a build output or a copied folder).
public enum UpdateMode { None, Installer, Portable }

// Why the last update kept the old version: replacing a portable copy was declined or failed, or the installer could not
// install the new version and put the old one back.
public enum RestartFailure { Declined, Failed, Installer }

// Downloads the package of a newer release, verifies its size and SHA-256, and applies it after the app exits.
// Installer: runs it silently; it waits for the running instance, installs into the existing folder and starts BrimDeck again.
// Portable: extracts the zip and starts its own executable as the helper in PortableUpdate, which replaces the files.
public sealed class InstallerUpdateBackend : IAppUpdateBackend
{
    // Message boxes are not suppressed: when a file cannot be replaced, the installer asks whether to try again instead of
    // giving up. If it does give up, it puts the old version back, starts it and leaves RestartFailureFile.
    public const string InstallerArguments = "/SILENT /NORESTART /RELAUNCH";
    private const string PendingFile = "pending.json";
    private const string PortableFolder = "portable";
    private readonly HttpClient _http;
    private readonly Uri _manifest;
    private readonly Uri? _betaManifest;
    private readonly Func<UpdateManifest, UpdatePackage, Uri> _package;
    private readonly string _directory;
    private readonly string _appPath;
    private readonly Func<ProcessStartInfo, bool> _launch;
    private readonly DownloadRoutes? _routes;
    private readonly Func<UpdateManifest, Uri>? _release;
    private UpdateManifest? _available;
    // The manifest came through a mirror, and GitHub has not confirmed its package yet.
    private bool _unconfirmed;

    // appPath is the running executable; a portable copy replaces the folder it is in. betaManifest is the newest beta's
    // update.json, read only when betas are asked for. routes are the ways a package can be downloaded, and a manifest read
    // while GitHub cannot be reached. release is GitHub's own description of a version (its REST API), which lists the SHA-256
    // of each file.
    public InstallerUpdateBackend(HttpClient http, Uri manifest, Func<UpdateManifest, UpdatePackage, Uri> package, string currentVersion,
        string directory, UpdateMode mode, Func<ProcessStartInfo, bool>? launch = null, string? appPath = null, Uri? betaManifest = null,
        DownloadRoutes? routes = null, Func<UpdateManifest, Uri>? release = null)
    {
        _release = release;
        _http = http; _manifest = manifest; _betaManifest = betaManifest; _package = package; _directory = directory; Mode = mode; _routes = routes;
        CurrentVersion = currentVersion;
        _appPath = appPath ?? Environment.ProcessPath ?? "";
        _launch = launch ?? (start => { using var process = Process.Start(start); return process is not null; });
    }

    public string CurrentVersion { get; }
    public UpdateMode Mode { get; }
    public bool CanInstall => Mode != UpdateMode.None;
    public string RestartFailureFile => Path.Combine(_directory, PortableUpdate.FailureFile);

    // Read once at startup. A pending package that is not newer than the running version was applied or is stale.
    public AppRelease? PendingRelease
    {
        get
        {
            if (Pending() is { } manifest) return Describe(manifest);
            DeleteDownloads(); return null;
        }
    }

    // Left by the portable helper or the installer when it kept the old version and started it again. Read once, before
    // PendingRelease.
    public RestartFailure? LastRestartFailure
    {
        get
        {
            try
            {
                if (!File.Exists(RestartFailureFile)) return null;
                var code = File.ReadLines(RestartFailureFile).FirstOrDefault();
                File.Delete(RestartFailureFile);
                return Mode == UpdateMode.Installer ? RestartFailure.Installer
                    : code == PortableUpdate.Declined ? RestartFailure.Declined : RestartFailure.Failed;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public Task<AppRelease?> CheckAsync(CancellationToken cancellation) => CheckAsync(false, cancellation);

    // With beta, the newer of the release and the newest beta is offered. The beta channel exists only once a beta has been
    // published, so a beta manifest that cannot be read leaves the result of the release check.
    public async Task<AppRelease?> CheckAsync(bool beta, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var (manifest, direct) = await ReadManifestAsync(_manifest, true, timeout.Token).ConfigureAwait(false);
        if (beta && _betaManifest is not null)
        {
            try
            {
                var newest = await ReadManifestAsync(_betaManifest, direct, timeout.Token).ConfigureAwait(false);
                if (ApplicationVersion.Compare(newest.Manifest.Version, manifest.Version) > 0) (manifest, direct) = newest;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException ||
                ex is OperationCanceledException && !cancellation.IsCancellationRequested) { }
        }
        _available = IsNewer(manifest) ? manifest : null; _unconfirmed = !direct;
        return _available is null ? null : Describe(_available);
    }

    // GitHub is asked first, and what it answers counts, a refusal included. When it cannot be reached, or has not answered
    // within CheckWait, all mirrors are asked at once and the first valid manifest is taken; a GitHub that is only slow may
    // still be the first. With gitHub false it was found unreachable just before and is not asked. Direct: read from GitHub itself.
    private async Task<(UpdateManifest Manifest, bool Direct)> ReadManifestAsync(Uri uri, bool gitHub, CancellationToken cancellation)
    {
        var mirrors = _routes?.All.Where(route => route.Id != GitHubMirrors.GitHub).ToList() ?? [];
        if (mirrors.Count == 0) return (await FetchManifestAsync(uri, cancellation).ConfigureAwait(false), true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        async Task<(UpdateManifest? Manifest, Exception? Error, bool Direct)> Ask(Uri address, bool direct)
        {
            try { return (await FetchManifestAsync(address, stop.Token).ConfigureAwait(false), null, direct); }
            catch (Exception ex) { return (null, ex, direct); }
        }
        try
        {
            List<Task<(UpdateManifest? Manifest, Exception? Error, bool Direct)>> asked = [];
            Exception? error = null;
            if (gitHub)
            {
                var first = Ask(uri, true); asked.Add(first);
                await Task.WhenAny(first, Task.Delay(_routes!.Timing.CheckWait, stop.Token)).ConfigureAwait(false);
                if (first.IsCompleted)
                {
                    var answer = await first.ConfigureAwait(false);
                    if (answer.Manifest is { } manifest) return (manifest, true);
                    if (answer.Error is UpdateCheckException or InvalidDataException or JsonException) ExceptionDispatchInfo.Throw(answer.Error);
                }
                cancellation.ThrowIfCancellationRequested();
            }
            asked.AddRange(mirrors.Select(route => Ask(route.Address(uri), false)));
            await foreach (var done in Task.WhenEach(asked).ConfigureAwait(false))
            {
                var answer = await done.ConfigureAwait(false);
                if (answer.Manifest is { } manifest) return (manifest, answer.Direct);
                if (answer.Direct) error = answer.Error;
            }
            cancellation.ThrowIfCancellationRequested();
            // A Retry-After that GitHub sent late still counts.
            if (error is UpdateCheckException refused) ExceptionDispatchInfo.Throw(refused);
            throw new HttpRequestException("The update manifest could not be read from GitHub or a mirror.", error);
        }
        finally { stop.Cancel(); }
    }

    private async Task<UpdateManifest> FetchManifestAsync(Uri uri, CancellationToken cancellation)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new UpdateCheckException(response.StatusCode, RetryAfter(response.Headers.RetryAfter));
        return UpdateManifest.Parse(await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false));
    }

    // Retry-After is either a number of seconds or a date.
    private static TimeSpan? RetryAfter(System.Net.Http.Headers.RetryConditionHeaderValue? value) =>
        value?.Delta ?? (value?.Date is { } date ? date - DateTimeOffset.UtcNow : null);

    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    public DownloadRoutes? Routes => _routes;

    // Test the routes together, except the one a running download uses.
    public async Task MeasureRoutesAsync(AppRelease release, string? except, CancellationToken cancellation)
    {
        if (_routes is null || _available is not { } manifest || manifest.Version != release.Version || manifest.Package(Mode) is not { } package) return;
        var direct = _package(manifest, package);
        await Task.WhenAll(_routes.All.Where(route => route.Id != except)
            .Select(route => _routes.MeasureAsync(route, direct, package.Size, KeepSpeeds, cancellation))).ConfigureAwait(false);
    }
    private static readonly TimeSpan KeepSpeeds = TimeSpan.FromMinutes(10);

    public Task DownloadAsync(AppRelease release, Action<int> progress, CancellationToken cancellation) =>
        DownloadAsync(release, new UpdateDownload("", progress), cancellation);

    // Only the selected route writes to the file. The next route goes on from
    // the bytes the last one delivered, since the SHA-256 covers the whole file; after a wrong size or checksum it starts again
    // from 0. A file that cannot be written (a full disk) ends the download at once: another route would not help.
    public async Task DownloadAsync(AppRelease release, UpdateDownload run, CancellationToken cancellation)
    {
        var manifest = _available is { } available && available.Version == release.Version ? available
            : throw new InvalidOperationException("Update selection changed.");
        // A release published before portable packages existed has nothing a portable copy can apply.
        var package = manifest.Package(Mode) ?? throw new InvalidDataException("The release has no package for this copy.");
        if (_unconfirmed)
        {
            await ConfirmAsync(manifest, package, cancellation).ConfigureAwait(false);
            if (_available == manifest) _unconfirmed = false;
        }
        Writing(() => Directory.CreateDirectory(_directory));
        var target = Path.Combine(_directory, package.File); var partial = target + ".partial";
        try
        {
            await using var download = new PackageDownload(partial, package, run.Progress);
            var direct = _package(manifest, package);
            download.Start = await FirstAsync(run, direct, package.Size, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var steering = new RouteSteering(_routes, run, direct, package.Size, () => download.Total, download.Start?.Route);
            using var watching = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var watch = steering.WatchAsync(watching.Token);
            try { await DownloadByRoutesAsync(steering, download, cancellation).ConfigureAwait(false); }
            finally { watching.Cancel(); await watch.ConfigureAwait(false); }
            // Cancelled up to here, nothing is kept; from here on the update is ready.
            cancellation.ThrowIfCancellationRequested();
        }
        catch { TryDelete(partial); throw; }
        try
        {
            Writing(() =>
            {
                File.Move(partial, target, true);
                var pending = Path.Combine(_directory, PendingFile);
                File.WriteAllText(pending + ".tmp", manifest.ToJson());
                File.Move(pending + ".tmp", pending, true);
                return true;
            });
        }
        catch { TryDelete(partial); TryDelete(target); throw; }
    }

    // A mirror could name a package of its own with a SHA-256 to match, so what it said about the package must be what GitHub
    // says: in its API, whose host is often reachable while github.com is not, or in the version's own update.json.
    private async Task ConfirmAsync(UpdateManifest manifest, UpdatePackage package, CancellationToken cancellation)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stop.CancelAfter(ConfirmTimeout);
        async Task<bool> Agrees(Func<Task<UpdatePackage?>> read)
        {
            try { return await read().ConfigureAwait(false) is { } known && known.Size == package.Size && known.Sha256.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }
        List<Task<bool>> asked = [Agrees(async () => (await FetchManifestAsync(_package(manifest, package with { File = UpdateManifest.FileName }), stop.Token).ConfigureAwait(false)).Package(Mode))];
        if (_release is not null) asked.Add(Agrees(async () => ListedPackage(await _http.GetStringAsync(_release(manifest), stop.Token).ConfigureAwait(false), package.File)));
        try
        {
            await foreach (var done in Task.WhenEach(asked).ConfigureAwait(false))
                if (await done.ConfigureAwait(false)) return;
        }
        finally { stop.Cancel(); }
        cancellation.ThrowIfCancellationRequested();
        throw new UpdateUnconfirmedException();
    }
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(20);

    // A file as GitHub's API lists it among a release's assets, with its digest as "sha256:<hex>".
    private static UpdatePackage? ListedPackage(string release, string file)
    {
        const string prefix = "sha256:";
        using var json = JsonDocument.Parse(release);
        foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
            if (asset.GetProperty("name").GetString() == file && asset.GetProperty("digest").GetString() is { } digest && digest.StartsWith(prefix, StringComparison.Ordinal))
                return new(file, asset.GetProperty("size").GetInt64(), digest[prefix.Length..]);
        return null;
    }

    private sealed record PackageStart(DownloadRoute Route, Uri Address, HttpResponseMessage Response, byte[] Prefix) : IDisposable
    {
        public void Dispose() => Response.Dispose();
    }

    // Race the actual requests so the first route to deliver 16 KiB can keep its connection. Until then each
    // response has only a small buffer in memory. A manual choice interrupts the race.
    private async Task<PackageStart?> FirstAsync(UpdateDownload run, Uri direct, long size, CancellationToken cancellation)
    {
        if (_routes is not { All.Count: > 1 } routes || routes.Find(run.Route) is not null) return null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stop.CancelAfter(routes.Timing.TestWait);
        void Chosen() => stop.Cancel();
        run.Chosen += Chosen;
        PackageStart? first = null;
        Task<PackageStart?>[] requests = [];
        try
        {
            if (routes.Find(run.Route) is not null) return null;
            run.Report?.Invoke(new(0, size, null, "", true, false));
            requests = routes.All.Select(route => StartAsync(route, direct, size, stop.Token)).ToArray();
            await foreach (var done in Task.WhenEach(requests).ConfigureAwait(false))
                if (await done.ConfigureAwait(false) is { } start) { first = start; break; }
            // If none answered, keep the usual retry and failure handling.
            return first;
        }
        finally
        {
            run.Chosen -= Chosen;
            stop.Cancel();
            foreach (var request in requests)
            {
                var start = await request.ConfigureAwait(false);
                if (start != first) start?.Dispose();
            }
        }
    }

    private async Task<PackageStart?> StartAsync(DownloadRoute route, Uri direct, long size, CancellationToken cancellation)
    {
        HttpResponseMessage? response = null;
        try
        {
            var address = route.Address(direct);
            response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            var end = ResponseEnd(response, 0, size);
            var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
            var prefix = new byte[Math.Min(16 * 1024, end)];
            await source.ReadExactlyAsync(prefix, cancellation).ConfigureAwait(false);
            var start = new PackageStart(route, address, response, prefix);
            response = null; // The caller owns the open response.
            return start;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException) { return null; }
        finally { response?.Dispose(); }
    }

    private async Task DownloadByRoutesAsync(RouteSteering steering, PackageDownload download, CancellationToken cancellation)
    {
        while (true)
        {
            var (uri, token) = steering.Begin(cancellation);
            try { await DownloadFromAsync(uri, download, steering, token).ConfigureAwait(false); return; }
            catch (Exception ex) when (ex is not UpdateWriteException && !cancellation.IsCancellationRequested && steering.Moving)
            {
                if (ex is InvalidDataException) download.Restart();
            }
            catch (Exception ex) when (ex is not UpdateWriteException && !cancellation.IsCancellationRequested)
            {
                if (ex is InvalidDataException)
                {
                    // Another route sent a part of it: this one is tried alone before moving on.
                    bool mixed = !download.SentOnlyBy(uri);
                    download.Restart();
                    if (mixed) continue;
                }
                if (!steering.Fail()) throw;
            }
        }
    }

    // How long one address is tried. A request that breaks off after delivering bytes is resumed after ResumeWait, at most
    // MaxBreaks times. One that delivers nothing moves on to the next address at once; the last address is asked again up to
    // MaxIdle times in a row, waiting ResumeWait longer each time. A Retry-After up to MaxRetryAfter is waited for; a longer one
    // ends the address. A refusal (404), a wrong size or checksum and cancelling end it at once.
    internal const int MaxIdle = 5;
    internal const int MaxBreaks = 20;
    internal static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);
    internal TimeSpan ResumeWait { get; init; } = TimeSpan.FromSeconds(2);

    private async Task DownloadFromAsync(Uri uri, PackageDownload download, RouteSteering steering, CancellationToken cancellation)
    {
        var buffer = new byte[81920]; var size = download.Package.Size;
        int breaks = 0, idle = 0;
        while (download.Total < size)
        {
            long before = download.Total;
            try { await ReceiveAsync(uri, download, steering, buffer, cancellation).ConfigureAwait(false); }
            catch (Exception ex) when (!cancellation.IsCancellationRequested && Resumable(ex))
            {
                // Every byte arrived before the connection broke: the checksum decides, and no range past the end is asked for.
                if (download.Total == size) break;
                steering.Broke();
                idle = download.Total > before ? 0 : idle + 1;
                var wait = ResumeWait * Math.Max(idle, 1);
                if (ex is PackageRequestException { RetryAfter: { } after })
                {
                    if (after > MaxRetryAfter) throw;
                    if (after > wait) wait = after;
                }
                if (++breaks > MaxBreaks || idle > (steering.Last ? MaxIdle : 0)) throw;
                await Task.Delay(wait, cancellation).ConfigureAwait(false);
            }
        }
        download.Verify();
    }

    // One request for the rest of the package. A 206 may hold less than was asked for, as Content-Range says, and the rest is
    // asked for next; it must start at the bytes already received and stay within the package, whose length it gives or leaves
    // unknown ("*"). A server that ignores the range sends the whole file, and the bytes received are dropped for it. A request
    // that returns has delivered at least one byte.
    private static long ResponseEnd(HttpResponseMessage response, long offset, long size)
    {
        if (!response.IsSuccessStatusCode) throw new PackageRequestException(response.StatusCode, RetryAfter(response.Headers.RetryAfter));
        var headers = response.Content.Headers;
        long end;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            if (headers.ContentRange is not { Unit: "bytes", From: { } from, To: { } to } range || from != offset || to < from || to >= size ||
                range.Length is { } whole && whole != size)
                throw new InvalidDataException("Package size mismatch.");
            end = to + 1;
        }
        else
        {
            offset = 0;
            end = size;
        }
        if (headers.ContentLength is { } length && length != end - offset) throw new InvalidDataException("Package size mismatch.");
        return end;
    }

    private async Task ReceiveAsync(Uri uri, PackageDownload download, RouteSteering steering, byte[] buffer, CancellationToken cancellation)
    {
        download.Trim();
        // Use the open response exactly once, unless a manual choice has already changed the route.
        var first = download.Start;
        download.Start = null;
        if (first is not null && first.Address != uri) { first.Dispose(); first = null; }
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (download.Total > 0) request.Headers.Range = new RangeHeaderValue(download.Total, null);
        using var response = first?.Response ?? await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
        var end = ResponseEnd(response, download.Total, download.Package.Size);
        steering.Answered();
        if (response.StatusCode != HttpStatusCode.PartialContent && download.Total > 0) download.Restart();
        if (first is not null) await download.AppendAsync(uri, first.Prefix, cancellation).ConfigureAwait(false);
        await using var source = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        // The client timeout ends with the response headers; a body that stops arriving fails after 30 seconds without data.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        stall.CancelAfter(StallTimeout);
        int read;
        while ((read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
        {
            stall.CancelAfter(StallTimeout);
            if (download.Total + read > end) throw new InvalidDataException("Package size mismatch.");
            await download.AppendAsync(uri, buffer.AsMemory(0, read), cancellation).ConfigureAwait(false);
        }
        // A body that ends early, as a dropped connection can, is resumed as well.
        if (download.Total < end) throw new IOException("The package ended early.");
    }

    // What a resumed request may get past: the connection or the body breaking off, 30 seconds without data, and the server
    // answering busy or failing (408, 429, 5xx). Not a missing file or any other refusal, a wrong size or checksum, or a file
    // that cannot be written.
    private static bool Resumable(Exception ex) => ex switch
    {
        InvalidDataException or UpdateWriteException => false,
        HttpRequestException { StatusCode: { } status } => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500,
        HttpRequestException or IOException or OperationCanceledException => true,
        _ => false
    };

    // A package request the server refused; RetryAfter carries its Retry-After header when it sent one.
    private sealed class PackageRequestException(HttpStatusCode status, TimeSpan? retryAfter)
        : HttpRequestException($"The package request failed with status {(int)status}.", null, status)
    {
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }

    // The package file being received, kept across addresses: the bytes written, their SHA-256 and the progress reported.
    // Every failure to write it becomes an UpdateWriteException, so it is not taken for a broken connection.
    private sealed class PackageDownload : IAsyncDisposable
    {
        private readonly FileStream _file;
        private readonly Action<int> _progress;
        private IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _reported = -1;

        public PackageDownload(string path, UpdatePackage package, Action<int> progress)
        {
            Package = package; _progress = progress;
            _file = Writing(() => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true));
        }

        public UpdatePackage Package { get; }
        public PackageStart? Start { get; set; }
        public long Total { get; private set; }
        private readonly HashSet<Uri> _sources = [];
        public bool SentOnlyBy(Uri source) => _sources.All(sent => sent == source);

        // What a broken write may have left past the bytes counted is cut off.
        public void Trim() => Writing(() => { _file.SetLength(Total); _file.Position = Total; return 0; });

        public void Restart()
        {
            _sources.Clear(); Total = 0; _hash.Dispose(); _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Trim();
        }

        public async Task AppendAsync(Uri source, ReadOnlyMemory<byte> data, CancellationToken cancellation)
        {
            try { await _file.WriteAsync(data, cancellation).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
            _hash.AppendData(data.Span);
            _sources.Add(source);
            Total += data.Length;
            var percent = (int)(Total * 100 / Package.Size);
            if (percent != _reported) { _reported = percent; _progress(percent); }
        }

        public void Verify()
        {
            Writing(() => { _file.Flush(); return 0; });
            if (Total != Package.Size || !Matches(_hash.GetHashAndReset(), Package.Sha256)) throw new InvalidDataException("Package checksum mismatch.");
        }

        public async ValueTask DisposeAsync()
        {
            Start?.Dispose();
            _hash.Dispose();
            try { await _file.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
        }
    }

    private static T Writing<T>(Func<T> write)
    {
        try { return write(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new UpdateWriteException(ex); }
    }

    // The file is hashed again right before it is run or extracted, so a download changed after verification is never used.
    public void PrepareRestart()
    {
        var manifest = Pending() ?? throw new InvalidOperationException("No verified update is ready.");
        var package = manifest.Package(Mode)!;
        var path = Path.Combine(_directory, package.File);
        bool valid;
        using (var stream = File.OpenRead(path)) valid = stream.Length == package.Size && Matches(SHA256.HashData(stream), package.Sha256);
        if (!valid) { DeleteDownloads(); throw new InvalidDataException("Package checksum mismatch."); }
        var start = Mode == UpdateMode.Portable ? PortableHelper(path)
            : new ProcessStartInfo(path, InstallerArguments) { UseShellExecute = true, WorkingDirectory = _directory };
        if (!_launch(start)) throw new InvalidOperationException("Update did not start.");
    }

    // The new version's own executable replaces the files once this process has exited, then starts the new version.
    private ProcessStartInfo PortableHelper(string zip)
    {
        var staging = Path.Combine(_directory, PortableFolder);
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        ZipFile.ExtractToDirectory(zip, staging);
        var source = PortableUpdate.FindPackage(staging) ?? throw new InvalidDataException("The portable package has no file list.");
        var helper = Path.Combine(source, Path.GetFileName(_appPath));
        if (!File.Exists(helper)) throw new InvalidDataException("The portable package has no " + Path.GetFileName(_appPath) + ".");
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = source };
        foreach (var argument in PortableUpdate.HelperArguments(Path.GetDirectoryName(_appPath)!, Environment.ProcessId, RestartFailureFile))
            start.ArgumentList.Add(argument);
        return start;
    }

    private UpdateManifest? Pending()
    {
        try
        {
            var path = Path.Combine(_directory, PendingFile);
            if (!File.Exists(path)) return null;
            var manifest = UpdateManifest.Parse(File.ReadAllText(path));
            if (manifest.Package(Mode) is not { } package) return null;
            var file = new FileInfo(Path.Combine(_directory, package.File));
            return IsNewer(manifest) && file.Exists && file.Length == package.Size ? manifest : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return null; }
    }

    private bool IsNewer(UpdateManifest manifest) => ApplicationVersion.Compare(manifest.Version, CurrentVersion) > 0;
    // The size shown is that of the package this copy downloads.
    private AppRelease Describe(UpdateManifest manifest) => new(manifest.Version, manifest.Notes, manifest.Package(Mode)?.Size ?? manifest.Size);
    private static bool Matches(byte[] hash, string expected) => Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase);

    private void DeleteDownloads()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
