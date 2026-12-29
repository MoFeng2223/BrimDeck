using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using BrimDeck.Core;

// A version check while GitHub answers, refuses, is slow or cannot be reached, and the confirmation of what a mirror said.
internal static class UpdateMirrorTests
{
    private const string GitHub = "github.test", Api = "api.test", V4 = "v4.gh-proxy.org", Cdn = "cdn.gh-proxy.org", V6 = "v6.gh-proxy.org", Axisnow = "axisnow.gh-proxy.org";
    private const string Latest = "/latest/update.json", Beta = "/beta/update.json", Tagged = "/v0.2.0/update.json", Setup = "/v0.2.0/BrimDeck-0.2.0-Setup.exe", Release = "/tags/v0.2.0";
    private static readonly RouteTiming Timing = new() { CheckWait = TimeSpan.FromMilliseconds(150) };

    public static async Task Run(string root, Action<string, bool> check)
    {
        var file = RandomNumberGenerator.GetBytes(5_000); var sha = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
        string Manifest(string version, string? hash = null) => new UpdateManifest(version, "notes", $"BrimDeck-{version}-Setup.exe", file.Length, hash ?? sha).ToJson();
        string Listed(string hash) => $$"""{"assets":[{"name":"other.zip","size":1,"digest":null},{"name":"BrimDeck-0.2.0-Setup.exe","size":{{file.Length}},"digest":"sha256:{{hash}}"}]}""";
        var server = new Hosts(); using var http = new HttpClient(server);
        int runs = 0;
        InstallerUpdateBackend Backend() => new(http, new Uri("https://github.test" + Latest), (manifest, package) => new Uri($"https://github.test/v{manifest.Version}/{package.File}"), "0.1.0",
            Path.Combine(root, "mirrors-" + ++runs), UpdateMode.Installer, _ => true, betaManifest: new Uri("https://github.test" + Beta),
            routes: new DownloadRoutes(http, GitHubMirrors.Routes, Timing), release: manifest => new Uri("https://api.test/tags/v" + manifest.Version)) { ResumeWait = TimeSpan.Zero };
        async Task<(string? Version, Exception? Error)> Check(bool beta = false)
        {
            try { return ((await Backend().CheckAsync(beta, CancellationToken.None))?.Version, null); } catch (Exception ex) { return (null, ex); }
        }
        void Mirrors(string path, string text) { foreach (var host in GitHubMirrors.Hosts) server.Texts[host + path] = text; }

        server.Texts[GitHub + Latest] = Manifest("0.2.0");
        var (version, error) = await Check();
        check("a GitHub that answers is asked alone", version == "0.2.0" && server.Asked.SequenceEqual([GitHub + Latest]));

        server.Reset(); server.Refusals[GitHub] = HttpStatusCode.TooManyRequests; Mirrors(Latest, Manifest("0.2.0"));
        (_, error) = await Check();
        check("a refusal by GitHub is reported with its Retry-After and no mirror is asked", error is UpdateCheckException { RetryAfter.TotalSeconds: 60 } && server.Asked.Count == 1);

        // The first answer is an error page, the second a valid manifest.
        server.Reset(); server.Down.Add(GitHub); Mirrors(Latest, Manifest("0.3.0")); server.Texts[V4 + Latest] = "<html></html>"; server.Texts[V6 + Latest] = Manifest("0.2.0");
        server.Late[V6] = 100; server.Late[Cdn] = server.Late[Axisnow] = 5_000;
        (version, error) = await Check();
        check("without GitHub every mirror is asked at once and the first valid answer is taken", version == "0.2.0" && error is null
            && server.Asked.Order().SequenceEqual(GitHubMirrors.Hosts.Append(GitHub).Select(host => host + Latest).Order()));

        server.Reset(); server.Late[GitHub] = 10_000; Mirrors(Latest, Manifest("0.2.0"));
        (version, _) = await Check();
        check("a GitHub that stays silent is not waited for", version == "0.2.0" && server.Asked.Count == 5);

        server.Reset(); server.Late[GitHub] = 400; server.Texts[GitHub + Latest] = Manifest("0.2.0"); foreach (var host in GitHubMirrors.Hosts) server.Down.Add(host);
        (version, _) = await Check();
        check("a slow GitHub still counts when the mirrors fail", version == "0.2.0" && server.Asked.Count == 5);

        server.Reset(); foreach (var host in GitHubMirrors.Hosts.Append(GitHub)) server.Down.Add(host);
        (_, error) = await Check();
        check("without GitHub and the mirrors the check fails", error is HttpRequestException);

        server.Reset(); server.Down.Add(GitHub); Mirrors(Latest, Manifest("0.2.0")); Mirrors(Beta, Manifest("0.3.0-beta.1"));
        (version, _) = await Check(true);
        check("betas are read from the mirrors without asking GitHub again", version == "0.3.0-beta.1" && !server.Asked.Contains(GitHub + Beta));

        // The download of a version that a mirror named.
        async Task<AppUpdates> Download()
        {
            var updates = new AppUpdates(Backend(), Path.Combine(root, "mirrors-state-" + runs));
            await updates.CheckAsync(true); await updates.DownloadAsync(); return updates;
        }
        void ByMirror(string hash)
        {
            server.Reset(); server.Down.Add(GitHub); server.Files = file;
            Mirrors(Latest, Manifest("0.2.0", hash));
        }
        bool Fetched() => server.Asked.Any(asked => asked.EndsWith(Setup));
        ByMirror(sha); server.Texts[Api + Release] = Listed(sha);
        var updates = await Download();
        check("a package named by a mirror is downloaded once GitHub's API confirms it", updates.Stage == AppUpdateStage.Ready && server.Asked.Contains(Api + Release));

        var other = new string('0', 64);
        ByMirror(other); server.Texts[Api + Release] = Listed(sha);
        updates = await Download();
        check("a package GitHub describes otherwise is not downloaded", updates.Stage == AppUpdateStage.Available && updates.Error!.Contains("GitHub") && !Fetched());

        ByMirror(sha); server.Down.Add(Api);
        updates = await Download();
        check("a package that cannot be confirmed is not downloaded", updates.Stage == AppUpdateStage.Available && updates.Error!.Contains("GitHub") && !Fetched());

        // GitHub is reachable again by the time of the download, and its API is not.
        ByMirror(sha); server.Down.Add(Api); server.Texts[GitHub + Tagged] = Manifest("0.2.0");
        updates = new AppUpdates(Backend(), Path.Combine(root, "mirrors-state-" + runs));
        await updates.CheckAsync(true); server.Down.Remove(GitHub); await updates.DownloadAsync();
        check("the version's own update.json on GitHub confirms it too", updates.Stage == AppUpdateStage.Ready);

        server.Reset(); server.Files = file; server.Texts[GitHub + Latest] = Manifest("0.2.0");
        updates = await Download();
        check("a version read from GitHub needs no confirmation", updates.Stage == AppUpdateStage.Ready && !server.Asked.Contains(Api + Release) && !server.Asked.Contains(GitHub + Tagged));
    }

    // Answers by host and path; a mirror's path is that of the GitHub address it is asked for.
    private sealed class Hosts : HttpMessageHandler
    {
        public Dictionary<string, string> Texts { get; } = [];
        public byte[]? Files { get; set; }
        public HashSet<string> Down { get; } = [];
        public Dictionary<string, HttpStatusCode> Refusals { get; } = [];
        // Milliseconds before a host answers.
        public Dictionary<string, int> Late { get; } = [];
        private readonly List<string> _asked = [];
        public List<string> Asked { get { lock (_asked) return [.. _asked]; } }

        public void Reset() { Texts.Clear(); Files = null; Down.Clear(); Refusals.Clear(); Late.Clear(); lock (_asked) _asked.Clear(); }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var host = request.RequestUri!.Host;
            var path = GitHubMirrors.Hosts.Contains(host) ? new Uri(request.RequestUri.PathAndQuery.TrimStart('/')).AbsolutePath : request.RequestUri.AbsolutePath;
            lock (_asked) _asked.Add(host + path);
            if (Late.TryGetValue(host, out var wait)) await Task.Delay(wait, cancellationToken);
            if (Down.Contains(host)) throw new HttpRequestException("unreachable");
            if (Refusals.TryGetValue(host, out var status))
            {
                var refused = new HttpResponseMessage(status) { Content = new StringContent("") };
                refused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60)); return refused;
            }
            if (path == Setup && Files is not null) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Files) };
            return Texts.TryGetValue(host + path, out var text) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) } : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
