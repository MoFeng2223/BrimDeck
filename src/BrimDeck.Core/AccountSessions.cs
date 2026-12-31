using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// What a maker's own program answered about an account it is signed in to (IDesktopSources.ReadProgramAccountAsync).
public enum ProgramStatus { Ok, NotInstalled, SignedOut, NetworkUnavailable, TimedOut, Failed }
public sealed record ProgramReport(ProgramStatus Status, string Report = "", string Plan = "", string Mark = "");

public static partial class ProgramQuotas
{
    public static List<Quota> Parse(ProviderId source, string report, DateTimeOffset now) => source switch
    {
        ProviderId.Claude => Claude(report, now),
        ProviderId.Codex => Codex(report),
        ProviderId.Antigravity => Antigravity(report),
        _ => []
    };

    // Why a program answered with no quota, from what it said.
    public static ProgramStatus Failure(string said) => AntigravityUsage.LooksLikeNetworkError(said) || Unreached().IsMatch(said) ? ProgramStatus.NetworkUnavailable
        : AntigravityUsage.LooksLikeAuthPrompt(said) || SignInEnded().IsMatch(said) ? ProgramStatus.SignedOut : ProgramStatus.Failed;
    [GeneratedRegex(@"\bE(?:NOTFOUND|CONNREFUSED|CONNRESET|TIMEDOUT|AI_AGAIN)\b|fetch failed|error sending request|unable to connect|connection error|timed out", RegexOptions.IgnoreCase)]
    private static partial Regex Unreached();
    [GeneratedRegex(@"\b401\b|/login\b|log in|sign in again|refresh token|token (?:has )?(?:expired|been revoked)|authentication (?:required|failed|error)|invalid_grant", RegexOptions.IgnoreCase)]
    private static partial Regex SignInEnded();

    // The answer of `claude -p "/usage"`, one quota to a line:
    //   Current session: 12% used · resets Dec 30, 3:30am (Asia/Taipei)
    //   Current week (all models): 10% used · resets Jan 4, 2027, 8pm (Asia/Taipei)
    //   Current week (Fable): 3% used · resets Jan 4, 2027, 8pm (Asia/Taipei)
    // The time is in the zone it names; the year stands only where it is not this one. A quota not used yet has no reset.
    public static List<Quota> Claude(string report, DateTimeOffset now)
    {
        var quotas = new List<Quota>();
        foreach (Match line in ClaudeLine().Matches(report))
        {
            string scope = line.Groups["scope"].Value.Trim();
            bool session = line.Groups["period"].Value.Equals("session", StringComparison.OrdinalIgnoreCase);
            string label = session ? "5 小时额度" : scope.Length == 0 || scope.Equals("all models", StringComparison.OrdinalIgnoreCase) ? "每周额度" : scope + " 每周";
            quotas.Add(new(label, Math.Clamp(double.Parse(line.Groups["used"].Value, CultureInfo.InvariantCulture), 0, 100), Reset(line.Groups["at"].Value, line.Groups["zone"].Value, now), session ? 300 : 10080));
        }
        return quotas;
    }
    [GeneratedRegex(@"^\s*Current (?<period>session|week)(?: \((?<scope>[^)\r\n]+)\))?:\s*(?<used>\d+(?:\.\d+)?)% used(?:[^\r\n]*?resets (?<at>[^(\r\n]+?)\s*(?:\((?<zone>[^)\r\n]+)\))?)?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ClaudeLine();

    private static DateTimeOffset? Reset(string text, string zoneName, DateTimeOffset now)
    {
        if (text.Length == 0) return null;
        TimeZoneInfo zone;
        try { zone = zoneName.Length > 0 ? TimeZoneInfo.FindSystemTimeZoneById(zoneName) : TimeZoneInfo.Local; }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
        var today = TimeZoneInfo.ConvertTime(now, zone);
        DateTimeOffset At(DateTime local) => new(local, zone.GetUtcOffset(local));
        bool Is(string[] formats, out DateTime time) => DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
        if (Is(["MMM d, yyyy, h:mmtt", "MMM d, yyyy, htt"], out var dated)) return At(dated);
        // A day of this year that is long past is one of the next.
        if (Is(["MMM d, h:mmtt", "MMM d, htt"], out var day))
        {
            var at = At(new DateTime(today.Year, day.Month, Math.Min(day.Day, DateTime.DaysInMonth(today.Year, day.Month))).Add(day.TimeOfDay));
            return at < now.AddDays(-30) ? At(at.DateTime.AddYears(1)) : at;
        }
        if (!Is(["h:mmtt", "htt"], out var hour)) return null;
        var next = At(today.Date.Add(hour.TimeOfDay));
        return next < now ? At(next.DateTime.AddDays(1)) : next;
    }

    // The result of Codex's app server for account/rateLimits/read.
    public static List<Quota> Codex(string report)
    {
        using var doc = JsonDocument.Parse(report);
        var limits = doc.RootElement.Get("rateLimits"); var quotas = new List<Quota>();
        foreach (var name in new[] { "primary", "secondary" })
        {
            var window = limits.Get(name);
            if (window.Get("usedPercent").Number() is not { } used) continue;
            int? minutes = window.Get("windowDurationMins").Number() is { } length ? (int)length : null;
            quotas.Add(new(QuotaParser.CodexLabel(minutes, name == "primary"), Math.Clamp(used, 0, 100), window.Get("resetsAt").Date(), minutes));
        }
        return quotas;
    }

    // The answer of `agy usage --json`: command.data.groups, each with its buckets.
    public static List<Quota> Antigravity(string report)
    {
        using var doc = JsonDocument.Parse(report);
        var quotas = new List<Quota>();
        foreach (var group in doc.RootElement.Get("command").Get("data").Get("groups").Items())
            foreach (var bucket in group.Get("buckets").Items())
                if (bucket.Get("remaining_fraction").Number() is { } left)
                {
                    var (label, minutes) = QuotaParser.AntigravityBucket(bucket.Get("id").Text(), bucket.Get("window").Text(), bucket.Get("name").Text(), group.Get("name").Text());
                    quotas.Add(new(label, (1 - Math.Clamp(left, 0, 1)) * 100, QuotaParser.AntigravityReset(bucket.Get("reset_time").Date()), minutes));
                }
        return quotas;
    }
}

// A sign-in BrimDeck made in the browser and keeps for itself (SignInWay.Browser), so that it neither uses nor ends the one the
// application has. Never shown or logged. Renew is good for one renewal where the service hands out a new one each time, so the answer
// is saved before anything else is asked. Mark tells the account and its organization apart (AppEntry.AccountMark).
public sealed record AccountSession(string Token, string Renew, DateTimeOffset? ExpiresAt, string User, string Mark)
{
    // The account the session acts for in a team, where renewing asks for it (QwenWork).
    public string Team { get; init; } = "";
    public bool Expired(DateTimeOffset now) => ExpiresAt is { } at && at <= now.AddMinutes(1);
    public override string ToString() => nameof(AccountSession);
    public string Write() => JsonSerializer.Serialize(this);
    public static AccountSession? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<AccountSession>(json) is { Token.Length: > 0 } session ? session with { Renew = session.Renew ?? "", User = session.User ?? "", Mark = session.Mark ?? "", Team = session.Team ?? "" } : null; }
        catch (JsonException) { return null; }
    }
}

// The browser sign-ins of Grok Build, Qoder and QwenWork: a page opened with a one-time challenge, and a question repeated until the user
// has finished there, as the applications themselves do. The sign-in made this way stands beside the application's own.
public static class AccountSignIn
{
    public sealed class RejectedException : Exception;
    public sealed record Started(string Page, Func<HttpRequestMessage> Ask);
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(10), Pace = TimeSpan.FromSeconds(2);

    // The device sign-in Qoder and QwenWork (built on Qoder's desktop application) share, by edition.
    private sealed record Device(string Page, string Api, string Client, string Redirect, bool ThroughSignInPage = false);
    private static Device DeviceOf(ProviderId source) => source switch
    {
        ProviderId.Qoder => new("https://qoder.com/device/selectAccounts", QoderUsage.For(source).DefaultApi, "", "qoder-ide://aicoding.aicoding-agent/login-success"),
        ProviderId.QoderCn => new("https://qoder.cn/device/selectAccounts", QoderUsage.For(source).DefaultApi, "732aef47-9cf2-46a2-95fe-4cebb5d0d1fa", "", ThroughSignInPage: true),
        ProviderId.QwenWorkCn => new("https://gateway.qwenwork.cn/device/selectAccounts", QwenWorkUsage.For(source).DefaultApi, "e883ade2-e6e3-4d6d-adf7-f92ceff5fdcb", "qwenwork-cn://"),
        ProviderId.QwenWork => new("https://gateway.qwenwork.ai/device/selectAccounts", QwenWorkUsage.For(source).DefaultApi, "cc65e5fc-05bd-4f5d-a4e8-0df19aa3d75a", "qwenwork://"),
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };
    private const string GrokBuildClient = "KbZUR41cY7W6zRSdpSUJ7I7mLYBKOCmB";

    public static Started Start(ProviderId source)
    {
        string verifier = Url(RandomNumberGenerator.GetBytes(32)), challenge = Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        if (source == ProviderId.GrokBuild)
        {
            var id = Guid.NewGuid().ToString();
            return new($"https://cursor.com/loginDeepControl?challenge={challenge}&uuid={id}&mode=login",
                () => new(HttpMethod.Post, "https://api2.cursor.sh/auth/poll") { Content = Json(new { uuid = id, verifier }) });
        }
        var device = DeviceOf(source); string nonce = Guid.NewGuid().ToString("N");
        var page = $"{device.Page}?nonce={nonce}&challenge={challenge}&challenge_method=S256&machine_id={Guid.NewGuid()}"
            + (device.Client.Length > 0 ? "&client_id=" + device.Client : "") + (device.Redirect.Length > 0 ? "&redirect_uri=" + Uri.EscapeDataString(device.Redirect) : "");
        // Qoder CN signs in on its site first and goes on to the same page from there.
        if (device.ThroughSignInPage) page = $"{new Uri(device.Page).GetLeftPart(UriPartial.Authority)}/users/sign-in?biz_variant=qoder&oauth_callback={Uri.EscapeDataString(page)}";
        return new(page, () => new(HttpMethod.Get, $"{device.Api}/api/v1/deviceToken/poll?nonce={nonce}&verifier={verifier}&challenge_method=S256"));
    }

    // The sign-in in an answer to Ask; null while the user has not finished.
    public static AccountSession? Finished(ProviderId source, JsonElement answer, DateTimeOffset now)
        => source == ProviderId.GrokBuild ? GrokBuild(answer) : Granted(answer, now, null);

    // Renews a sign-in; RejectedException when it can no longer be.
    public static async Task<AccountSession> RenewAsync(HttpClient http, ProviderId source, AccountSession session, DateTimeOffset now, CancellationToken ct)
    {
        if (session.Renew.Length == 0) throw new RejectedException();
        HttpRequestMessage request;
        if (source == ProviderId.GrokBuild)
            request = new(HttpMethod.Post, "https://api2.cursor.sh/oauth/token") { Content = Json(new { grant_type = "refresh_token", client_id = GrokBuildClient, refresh_token = session.Renew }) };
        else
        {
            var device = DeviceOf(source);
            object body = source is ProviderId.QwenWork or ProviderId.QwenWorkCn
                ? session.Team.Length > 0 ? new { refresh_token = session.Renew, target = "biz", client_id = device.Client, redirect_uri = device.Redirect, team_id = session.Team }
                    : new { refresh_token = session.Renew, target = "c", client_id = device.Client, redirect_uri = device.Redirect }
                : new { refresh_token = session.Renew };
            request = new(HttpMethod.Post, device.Api + "/api/v1/deviceToken/refresh") { Content = Json(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        }
        using (request)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest) throw new RejectedException();
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (source != ProviderId.GrokBuild) return Granted(doc.RootElement, now, session) ?? throw new InvalidDataException();
            if (doc.RootElement.Get("shouldLogout").ValueKind == JsonValueKind.True) throw new RejectedException();
            var token = doc.RootElement.Get("access_token").Text(); if (token.Length == 0) throw new InvalidDataException();
            var renew = doc.RootElement.Get("refresh_token").Text();
            return session with { Token = token, Renew = renew.Length > 0 ? renew : session.Renew, ExpiresAt = Claims(token).Get("exp").Date() };
        }
    }

    private static AccountSession? GrokBuild(JsonElement answer)
    {
        var token = answer.Get("accessToken").Text(); if (token.Length == 0) return null;
        var claims = Claims(token); var id = answer.Get("authId").Text();
        return new(token, answer.Get("refreshToken").Text(), claims.Get("exp").Date(), id.Contains('@') ? id : "", MarkOf(ProviderId.GrokBuild, claims.Get("sub").Text()));
    }

    // Qoder and QwenWork answer alike, under various names; a renewal names no account, so before's stands.
    private static AccountSession? Granted(JsonElement answer, DateTimeOffset now, AccountSession? before)
    {
        var data = answer.Get("data").ValueKind == JsonValueKind.Object ? answer.Get("data") : answer;
        string First(params string[] names) => names.Select(name => data.Get(name).Text()).FirstOrDefault(text => text.Length > 0) ?? "";
        var token = First("token", "device_token", "deviceToken", "access_token", "accessToken"); if (token.Length == 0) return null;
        var claims = Claims(token);
        DateTimeOffset? ends = data.Get("expires_at").Date() ?? data.Get("expiresAt").Date() ?? claims.Get("exp").Date();
        if (ends is null && (data.Get("expires_in").Number() ?? data.Get("expiresIn").Number()) is > 0 and var seconds) ends = now.AddSeconds(seconds);
        var renew = First("refresh_token", "refreshToken");
        string Claim(params string[] names) => names.Select(name => claims.Get(name).Text()).FirstOrDefault(text => text.Length > 0) ?? "";
        var user = First("email") is { Length: > 0 } mail ? mail : Claim("email") is { Length: > 0 } named ? named : First("name", "user_name", "username") is { Length: > 0 } name ? name : Claim("username");
        var id = First("user_id", "userId") is { Length: > 0 } given ? given : Claim("user_id", "sub"); string team = Claim("team_id"), organization = Claim("biz_org_id", "org_id");
        return new(token, renew.Length > 0 ? renew : before?.Renew ?? "", ends, user.Length > 0 ? user : before?.User ?? "", id.Length > 0 ? MarkOf(default, id, team.Length > 0 ? team : organization) : before?.Mark ?? "")
        { Team = team.Length > 0 ? team : before?.Team ?? "" };
    }

    // Tells accounts apart without keeping their ids; empty when the service named none.
    public static string MarkOf(ProviderId source, string account, string organization = "") => account.Length == 0 ? ""
        : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"BrimDeck account {organization.ToLowerInvariant()}/{account.ToLowerInvariant()}")))[..32];

    internal static JsonElement Claims(string token)
    {
        var parts = token.Split('.'); if (parts.Length != 3) return default;
        try
        {
            var body = parts[1].Replace('-', '+').Replace('_', '/');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(body.PadRight((body.Length + 3) / 4 * 4, '='))); return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return default; }
    }
    private static string Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
}
