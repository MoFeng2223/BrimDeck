using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

internal sealed record MagpieAccount(
    string Key, string Title, string Provider, string Plan, IReadOnlyList<UsageMetric> Metrics,
    IReadOnlyDictionary<string, string> Details, IReadOnlyList<string> Warnings, string Error,
    DateTimeOffset? ReadAt, bool Inheritable = true);

internal sealed record MagpieReport(string Version, IReadOnlyList<MagpieAccount> Accounts, IReadOnlyList<string> Warnings);

internal sealed class MagpieException(string label, string message, HttpStatusCode? status = null, TimeSpan? retryAfter = null) : Exception(message)
{
    public string Label { get; } = label;
    public HttpStatusCode? Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

// The read-only client and parser for a Magpie gateway. The quotas endpoint returns a JSON list object
// whose data array holds every account, plan, key and quota window; an account with several windows is
// kept as one BrimDeck account column. A bare array is also accepted for the command-line JSON shape.
internal static class MagpieUsage
{
    public const string DefaultGateway = ProviderCatalog.MagpieDefaultGateway;
    public const string HelloPath = "/api/hello";
    public const string QuotasPath = "/v1/magpie/quotas";
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    // A quota read asks the vendors and the gateway allows it about 12 seconds to answer.
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    public static string Gateway(string? site)
    {
        var text = Target(site);
        return text.Length == 0 ? DefaultGateway : text;
    }

    // The gateway address a key was entered for. An empty address stays empty instead of becoming the default gateway. Only
    // the endpoints this reader appends are dropped; a deployment path prefix is kept.
    internal static string Target(string? site) => ProviderCatalog.MagpieGatewayTarget(site);

    // A saved key is only sent to the gateway address it was entered for; a changed address needs the key again.
    internal static bool KeyApplies(AppEntry entry) => ProviderCatalog.MagpieKeyApplies(entry);

    internal static string Redact(string text, string? apiKey)
    {
        var key = (apiKey ?? "").Trim();
        if (key.Length == 0 || text.Length == 0) return text;
        var hidden = Loc.T("[密钥已隐藏]", "[key hidden]");
        text = text.Replace(key, hidden, StringComparison.Ordinal);
        var escaped = Uri.EscapeDataString(key);
        return escaped.Length > 0 && escaped != key ? text.Replace(escaped, hidden, StringComparison.Ordinal) : text;
    }

    public static async Task<MagpieReport> ReadAsync(HttpClient http, string gateway, string apiKey, DateTimeOffset now, CancellationToken ct)
    {
        gateway = Gateway(gateway);
        var version = await HelloAsync(http, gateway, apiKey, ct).ConfigureAwait(false);
        using var doc = await GetJsonAsync(http, gateway, QuotasPath, apiKey, ct).ConfigureAwait(false);
        return Parse(doc.RootElement, now, apiKey, ct) with { Version = version };
    }

    public static async Task<string> HelloAsync(HttpClient http, string gateway, string apiKey, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(http, gateway, HelloPath, apiKey, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !string.Equals(Text(root, "name"), "magpie", StringComparison.Ordinal))
            throw new MagpieException(Loc.T("不是 Magpie", "Not Magpie"),
                Loc.T("这个地址应答了，但不是 Magpie 网关。请检查 Magpie 网关地址与端口。", "This address answered, but it is not a Magpie gateway. Check the gateway address and port."));
        var version = Text(root, "version", apiKey);
        if (version.Length == 0)
            throw new MagpieException(Loc.T("版本未知", "Unknown version"),
                Loc.T("Magpie 网关没有返回版本号，无法确认是否兼容。", "The Magpie gateway did not report its version, so compatibility cannot be confirmed."));
        return Short(version, 80);
    }

    internal static MagpieReport Parse(JsonElement root, DateTimeOffset now, string? apiKey = null, CancellationToken ct = default)
    {
        var items = QuotaItems(root);
        var objects = new List<JsonElement>();
        var skipped = new List<int>();
        var reportWarnings = new List<string>();
        int position = 0;
        foreach (var item in items.EnumerateArray())
        {
            ct.ThrowIfCancellationRequested();
            int at = position++;
            if (item.ValueKind == JsonValueKind.Object) objects.Add(item); else skipped.Add(at);
        }
        // An array with nothing recognizable is a malformed answer, not a gateway that reported no accounts; failing keeps
        // the last trusted snapshot instead of replacing it with an empty one.
        if (items.GetArrayLength() > 0 && objects.Count == 0)
            throw new MagpieException(Loc.T("数据不可用", "Data unavailable"),
                Loc.T("Magpie 返回的账户列表没有可识别的账户，可能版本不兼容。", "The account list from Magpie has no recognizable account; its version may be incompatible."));
        foreach (int at in skipped)
            reportWarnings.Add(Loc.T($"第 {at + 1} 项不是对象，已跳过。", $"Item {at + 1} is not an object and was skipped."));

        // Read every account's stable fields first, so identities do not depend on the order the gateway lists them in.
        var parsed = new List<Pending>();
        foreach (var item in objects)
        {
            ct.ThrowIfCancellationRequested();
            var warnings = new List<string>();
            string Field(string name)
            {
                if (!item.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "";
                if (value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(Loc.T($"{name} 不是字符串，已忽略。", $"{name} is not a string and was ignored."));
                    return "";
                }
                return Short(Redact(value.GetString()!.Trim(), apiKey), 500);
            }
            var itemProvider = Field("provider");
            var itemName = Field("name");
            var itemKind = Field("kind");
            var itemPlan = Field("plan");
            var itemUser = Field("user");
            var itemPin = Field("pin");
            var itemSeat = Field("seat");
            var itemError = Field("error");
            var itemReadError = Field("readError");
            if (itemError.Length == 0) itemError = itemReadError;
            var primary = itemPin.Length > 0 ? "pin:" + itemPin
                : string.Join("\u001f", "fallback", itemProvider, itemKind, itemName, itemUser, itemSeat);
            // Stable secondary fields tell duplicate pins apart without depending on their order in the array.
            var secondary = string.Join("\u001f", itemProvider, itemKind, itemName, itemUser, itemSeat);
            parsed.Add(new Pending(item, warnings, itemProvider, itemName, itemKind, itemPlan, itemUser, itemPin, itemError,
                Field("renew").ToLowerInvariant(), ReadDate(item, "until"), ReadDate(item, "readAt") ?? ReadDate(item, "asOf"),
                ReadDate(item, "lastServedAt"), primary, secondary));
        }
        var primaryCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var account in parsed)
            primaryCounts[account.Primary] = primaryCounts.GetValueOrDefault(account.Primary) + 1;
        var secondaryCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var account in parsed)
            if (primaryCounts[account.Primary] > 1 && account.Pin.Length > 0)
            {
                var pair = account.Primary + "\u001f" + account.Secondary;
                secondaryCounts[pair] = secondaryCounts.GetValueOrDefault(pair) + 1;
            }
        foreach (var account in parsed)
        {
            if (primaryCounts[account.Primary] == 1) account.Identity = account.Primary;
            else if (account.Pin.Length > 0)
            {
                var pair = account.Primary + "\u001f" + account.Secondary;
                if (secondaryCounts[pair] == 1) account.Identity = pair;
                else { account.Identity = "ambiguous\u001f" + pair; account.Inheritable = false; }
            }
            else { account.Identity = "ambiguous\u001f" + account.Primary; account.Inheritable = false; }
        }

        var accounts = new List<MagpieAccount>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var nextSalt = new Dictionary<string, int>(StringComparer.Ordinal);
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pending in parsed)
        {
            ct.ThrowIfCancellationRequested();
            var warnings = pending.Warnings;
            var provider = pending.Provider; var name = pending.Name; var kind = pending.Kind; var plan = pending.Plan;
            var user = pending.User; var pin = pending.Pin; var error = pending.Error; var renew = pending.Renew;
            var until = pending.Until; var readAt = pending.ReadAt; var lastServedAt = pending.LastServedAt;
            var accountKey = HashKey(pending.Identity, keys, nextSalt);
            var metrics = new List<UsageMetric>();

            if (pending.Item.TryGetProperty("windows", out var windows) && windows.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (windows.ValueKind != JsonValueKind.Array)
                    warnings.Add(Loc.T("windows 不是数组，已忽略。", "windows is not an array and was ignored."));
                else
                {
                    int windowIndex = 0;
                    foreach (var window in windows.EnumerateArray())
                    {
                        ct.ThrowIfCancellationRequested();
                        int current = windowIndex++;
                        var metric = ParseWindow(window, accountKey, current, warnings, apiKey);
                        if (metric is not null) metrics.Add(WithTerm(metric, until, renew));
                    }
                }
            }

            if (pending.Item.TryGetProperty("balance", out var balanceValue) && balanceValue.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (balanceValue.ValueKind != JsonValueKind.String)
                    warnings.Add(Loc.T("balance 不是字符串，已忽略。", "balance is not a string and was ignored."));
                else if (balanceValue.GetString() is { } balanceText && balanceText.Trim().Length > 0)
                    metrics.Add(WithTerm(ParseBalance(Short(Redact(balanceText.Trim(), apiKey), 500), accountKey), until, renew));
            }

            var display = name.Length > 0 ? name : user.Length > 0 ? user : plan.Length > 0 ? plan : kind.Length > 0 ? kind : Loc.T("未命名账户", "Unnamed account");
            // Provider ids often repeat the product name ("workbuddy" vs "WorkBuddy"); keep one segment in that case.
            var providerKey = NameKey(provider);
            var title = provider.Length > 0 && (providerKey.Length == 0 || providerKey != NameKey(display)) ? provider + " · " + display : display;
            title = Short(title, 180);
            titles[title] = titles.GetValueOrDefault(title) + 1;
            if (titles[title] > 1) title += " " + titles[title].ToString(CultureInfo.InvariantCulture);

            var details = new Dictionary<string, string>();
            if (provider.Length > 0) details["provider"] = provider;
            if (kind.Length > 0) details["kind"] = kind;
            if (user.Length > 0) details["user"] = user;
            if (pin.Length > 0) details["pin"] = pin;
            if (readAt is { } read) details["readAt"] = read.ToString("O", CultureInfo.InvariantCulture);
            if (lastServedAt is { } served) details["lastServedAt"] = served.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            if (until is { } end) details["until"] = end.ToString("O", CultureInfo.InvariantCulture);
            if (renew.Length > 0) details["renew"] = renew;

            accounts.Add(new MagpieAccount(accountKey, title, provider, plan, metrics, details, warnings, error, readAt, pending.Inheritable));
        }
        return new MagpieReport("", accounts, reportWarnings);
    }

    private sealed class Pending(JsonElement item, List<string> warnings, string provider, string name, string kind, string plan,
        string user, string pin, string error, string renew, DateTimeOffset? until, DateTimeOffset? readAt, DateTimeOffset? lastServedAt,
        string primary, string secondary)
    {
        public JsonElement Item { get; } = item;
        public List<string> Warnings { get; } = warnings;
        public string Provider { get; } = provider;
        public string Name { get; } = name;
        public string Kind { get; } = kind;
        public string Plan { get; } = plan;
        public string User { get; } = user;
        public string Pin { get; } = pin;
        public string Error { get; } = error;
        public string Renew { get; } = renew;
        public DateTimeOffset? Until { get; } = until;
        public DateTimeOffset? ReadAt { get; } = readAt;
        public DateTimeOffset? LastServedAt { get; } = lastServedAt;
        public string Primary { get; } = primary;
        public string Secondary { get; } = secondary;
        public string Identity { get; set; } = "";
        public bool Inheritable { get; set; } = true;
    }

    // GET /v1/magpie/quotas is an object list: {"object":"list","data":[...]}. The data array is the
    // quota list. Accept a bare array too, as magpie quota --json and older test doubles return it.
    private static JsonElement QuotaItems(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) return root;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.Array) return data;
            throw new MagpieException(Loc.T("数据不可用", "Data unavailable"),
                Loc.T("Magpie 返回的 data 不是数组，可能版本不兼容。", "The data in the Magpie response is not an array; its version may be incompatible."));
        }
        throw new MagpieException(Loc.T("数据不可用", "Data unavailable"),
            Loc.T("Magpie 返回的响应里没有 data 数组，可能版本不兼容。", "The Magpie response has no data array; its version may be incompatible."));
    }

    private static UsageMetric? ParseWindow(JsonElement window, string accountKey, int index, List<string> warnings, string? apiKey = null)
    {
        if (window.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(Loc.T($"第 {index + 1} 个额度窗口不是对象，已跳过。", $"Quota window {index + 1} is not an object and was skipped."));
            return null;
        }
        var name = Text(window, "name", apiKey);
        if (name.Length == 0) name = Loc.T($"额度 {index + 1}", $"Quota {index + 1}");
        var id = accountKey + "." + index.ToString(CultureInfo.InvariantCulture);
        var reset = ReadDate(window, "resetsAt");
        var unlimited = ReadBool(window, "unlimited");
        var text = ReadBool(window, "text");
        var display = Short(Text(window, "display", apiKey), 200);
        var unit = Short(Text(window, "unit", apiKey), 40);
        var amount = Number(window, "amount");
        var limit = Number(window, "limit");
        var balance = Number(window, "balance");
        var note = display;
        if (note.Length == 0 && amount is { } a && limit is { } l)
            note = $"{a.ToString("0.##", CultureInfo.InvariantCulture)} / {l.ToString("0.##", CultureInfo.InvariantCulture)} {unit}".Trim();

        if (balance is { } wallet)
        {
            if (Math.Abs(wallet) > 1_000_000_000_000_000_000d)
            {
                warnings.Add(Loc.T($"额度窗口 {Short(name, 80)} 的 balance 超出范围，已跳过。", $"Quota window {Short(name, 80)} has an out-of-range balance and was skipped."));
                return null;
            }
            var currency = CurrencyOf(unit);
            var label = Short(name, 200) + (currency.Length == 0 && unit.Length > 0 ? " · " + unit : "");
            return new UsageMetric(MetricKind.Balance, Short(label, 200))
            { Id = id, Amount = (decimal)wallet, Currency = currency, Unit = unit, ResetAt = reset, Note = note };
        }
        if (unlimited)
            return new UsageMetric(MetricKind.Text, Short(name, 200))
            {
                Id = id, Value = Loc.T("无上限", "No limit"), Unlimited = true, ResetAt = reset
            };
        if (text || (!HasNumber(window, "used") && !HasNumber(window, "remaining") && display.Length > 0))
            return new UsageMetric(MetricKind.Text, Short(name, 200)) { Id = id, Value = display, ResetAt = reset, Note = note };

        bool hasUsed = HasNumber(window, "used"), hasRemaining = HasNumber(window, "remaining");
        if (!hasUsed && !hasRemaining)
        {
            warnings.Add(Loc.T($"额度窗口 {Short(name, 80)} 缺少可用百分比，已跳过。", $"Quota window {Short(name, 80)} has no usable percentage and was skipped."));
            return null;
        }
        double percent;
        if (hasUsed) percent = Math.Clamp(Number(window, "used")!.Value, 0, 100);
        else percent = Math.Clamp(100 - Number(window, "remaining")!.Value, 0, 100);
        if (limit is { } countedLimit && double.IsFinite(countedLimit) && countedLimit > 0 && countedLimit <= 1_000_000_000_000_000_000d
            && (amount is null || double.IsFinite(amount.Value) && amount.Value >= 0 && amount.Value <= 1_000_000_000_000_000_000d))
            return new UsageMetric(MetricKind.Count, Short(name, 200))
            {
                Id = id, Percent = percent, Used = (decimal)(amount ?? 0), Total = (decimal)countedLimit,
                Unit = unit, Currency = CurrencyOf(unit), ResetAt = reset, Note = note
            };
        var metric = new UsageMetric(MetricKind.Percent, Short(name, 200)) { Id = id, Percent = percent, ResetAt = reset, Note = note };
        if (amount is { } usedAmount && double.IsFinite(usedAmount) && Math.Abs(usedAmount) <= 1_000_000_000_000_000_000d)
            metric = metric with { Used = (decimal)usedAmount };
        if (limit is { } totalAmount && double.IsFinite(totalAmount) && Math.Abs(totalAmount) <= 1_000_000_000_000_000_000d)
            metric = metric with { Total = (decimal)totalAmount };
        if (unit.Length > 0) metric = metric with { Unit = unit, Currency = CurrencyOf(unit) };
        return metric;
    }

    private static UsageMetric ParseBalance(string text, string accountKey)
    {
        var match = Regex.Match(text, @"-?\d[\d,]*(?:\.\d+)?");
        if (!match.Success || !decimal.TryParse(match.Value.Replace(",", ""), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount) || Math.Abs(amount) > 1_000_000_000_000_000_000m)
            return new UsageMetric(MetricKind.Text, Loc.T("余额", "Balance")) { Id = accountKey + ".balance", Value = Short(text, 200) };

        var lower = text.ToLowerInvariant();
        var currency = lower.Contains("usd") || lower.Contains('$') ? "USD"
            : lower.Contains("cny") || lower.Contains("rmb") || lower.Contains('¥') || lower.Contains('￥') || lower.Contains("元") ? "CNY"
            : lower.Contains("eur") || lower.Contains('€') ? "EUR"
            : lower.Contains("gbp") || lower.Contains('£') ? "GBP" : "";
        var rest = Regex.Replace(text.Remove(match.Index, match.Length), @"(?i)\b(left|remaining|available)\b|剩余|可用", " ");
        rest = rest.Trim(' ', '\t', ':', '：', '-', '—', '·', '/');
        var unit = currency.Length == 0 && rest.Length > 0 ? Short(rest, 40) : "";
        var label = Loc.T("余额", "Balance") + (unit.Length > 0 ? " · " + unit : "");
        return new UsageMetric(MetricKind.Balance, label) { Id = accountKey + ".balance", Amount = amount, Currency = currency, Unit = unit, Note = Short(text, 200) };
    }

    private static UsageMetric WithTerm(UsageMetric metric, DateTimeOffset? until, string renew)
    {
        if (until is not { } date) return metric;
        if (renew == "auto")
            return metric with { Note = Join(metric.Note, Loc.T($"自动续费：{date.LocalDateTime:yyyy-MM-dd HH:mm}", $"Renews: {date.LocalDateTime:yyyy-MM-dd HH:mm}")) };
        return metric with { ExpiresAt = date };
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + Loc.T("；", "; ") + b;

    private static string CurrencyOf(string unit) => unit.Trim().ToUpperInvariant() switch
    {
        "USD" or "US$" or "$" => "USD",
        "CNY" or "RMB" or "¥" or "￥" or "元" => "CNY",
        "EUR" or "€" => "EUR",
        "GBP" or "£" => "GBP",
        _ => ""
    };

    private static DateTimeOffset? ReadDate(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.String)
            return DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number)) return null;
        var seconds = number is >= 946684800 and <= 4102444800 ? number : number is >= 946684800000 and <= 4102444800000 ? number / 1000 : double.NaN;
        return double.IsNaN(seconds) ? null : DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToUniversalTime();
    }

    private static string Text(JsonElement item, string name, string? apiKey = null)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? Short(Redact(value.GetString()!.Trim(), apiKey), 500) : "";

    private static bool ReadBool(JsonElement item, string name)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool HasNumber(JsonElement item, string name)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number) && double.IsFinite(number);

    private static double? Number(JsonElement item, string name) => HasNumber(item, name) ? item.GetProperty(name).GetDouble() : null;

    private static string Short(string text, int max) => text.Length <= max ? text : text[..max];

    private static string NameKey(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string HashKey(string identity, HashSet<string> used, Dictionary<string, int> next)
    {
        for (int salt = next.GetValueOrDefault(identity, 1); ; salt++)
        {
            var candidate = salt == 1 ? identity : identity + "\0" + salt.ToString(CultureInfo.InvariantCulture);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(candidate)))[..24];
            if (used.Add(hash)) { next[identity] = salt + 1; return hash; }
        }
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string gateway, string path, string apiKey, CancellationToken ct)
    {
        Uri uri;
        try { uri = new Uri(Gateway(gateway) + path); }
        catch (UriFormatException) { throw new MagpieException(Loc.T("地址无效", "Invalid address"), Loc.T("Magpie 网关地址无效。", "The Magpie gateway address is invalid.")); }
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            var key = apiKey.Trim();
            if (key.Any(c => c is '\r' or '\n'))
                throw new MagpieException(Loc.T("网关密钥无效", "Invalid gateway key"), Loc.T("Magpie 网关密钥包含无效字符。", "The Magpie gateway key contains invalid characters."));
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            request.Headers.TryAddWithoutValidation("x-api-key", key);
        }
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException)
        {
            throw new MagpieException(Loc.T("无法连接", "Unavailable"),
                Loc.T("无法连接到 Magpie 网关。请确认 Magpie 已运行，并检查网关地址和端口。", "Cannot reach the Magpie gateway. Check that Magpie is running and that its address and port are correct."));
        }
        catch (IOException)
        {
            throw new MagpieException(Loc.T("无法连接", "Unavailable"), Loc.T("读取 Magpie 网关时连接中断，请稍后重试。", "The connection to the Magpie gateway was interrupted. Retrying later."));
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            if (status is < 200 or >= 300)
            {
                TimeSpan? retryAfter = null;
                if (status == 429)
                {
                    var retry = response.Headers.RetryAfter;
                    var wait = retry?.Delta ?? (retry?.Date is { } until ? until - (response.Headers.Date ?? DateTimeOffset.UtcNow) : null);
                    if (wait is not { } told || told > RateLimitBackoff.MaxPlausibleRetryAfter) wait = TimeSpan.FromSeconds(60);
                    retryAfter = wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
                }
                throw HttpError(status, retryAfter);
            }
            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
                throw new MagpieException(Loc.T("数据不可用", "Data unavailable"), Loc.T("Magpie 返回的额度超过大小上限。", "The quota response from Magpie exceeds the size limit."));
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var bytes = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(bytes.AsMemory(0, bytes.Length), ct).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > MaxResponseBytes)
                        throw new MagpieException(Loc.T("数据不可用", "Data unavailable"), Loc.T("Magpie 返回的额度超过大小上限。", "The quota response from Magpie exceeds the size limit."));
                    buffer.Write(bytes, 0, read);
                }
                try { return JsonDocument.Parse(buffer.ToArray()); }
                catch (JsonException)
                {
                    throw new MagpieException(Loc.T("数据不可用", "Data unavailable"),
                        Loc.T("Magpie 返回的不是有效 JSON，可能版本不兼容。", "Magpie did not return valid JSON; its version may be incompatible."));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (IOException) { throw new MagpieException(Loc.T("无法连接", "Unavailable"), Loc.T("读取 Magpie 网关时连接中断，请稍后重试。", "The connection to the Magpie gateway was interrupted. Retrying later.")); }
        }
    }

    private static MagpieException HttpError(int status, TimeSpan? retryAfter = null) => status switch
    {
        401 => new(Loc.T("网关密钥无效", "Invalid gateway key"),
            Loc.T("Magpie 拒绝了网关密钥，请在设置中检查这个 Magpie 行的网关密钥，或清空它（本机网关不需要密钥）。",
                "Magpie rejected the gateway key. Check the key in this Magpie row in Settings, or clear it (a local gateway needs no key)."), HttpStatusCode.Unauthorized),
        403 => new(Loc.T("访问被拒绝", "Access denied"),
            Loc.T("Magpie 拒绝了这个网关密钥访问额度。请检查密钥的权限，或是否需要开启额度可见性。",
                "Magpie refused this gateway key access to quotas. Check the key's permissions and whether quota visibility is enabled."), HttpStatusCode.Forbidden),
        404 => new(Loc.T("地址不正确", "Incorrect address"),
            Loc.T("这个地址没有 Magpie 的额度接口。请检查网关地址、端口，以及是否已启动 Magpie。",
                "This address has no Magpie quota endpoint. Check the gateway address and port, and that Magpie is running."), HttpStatusCode.NotFound),
        429 => new(Loc.T("请求频繁", "Too many requests"), Loc.T("Magpie 请求频繁，稍后自动重试。", "Magpie is receiving too many requests. Retrying automatically later."), (HttpStatusCode)429, retryAfter),
        >= 500 => new(Loc.T("读取失败", "Read failed"), Loc.T($"Magpie 网关暂时出错（HTTP {status}），稍后重试。", $"The Magpie gateway failed temporarily (HTTP {status}). Retrying later."), (HttpStatusCode)status),
        >= 300 and < 400 => new(Loc.T("地址不正确", "Incorrect address"), Loc.T("Magpie 网关地址发生了跳转，请填写最终地址。", "The Magpie gateway address redirected; enter the final address."), (HttpStatusCode)status),
        _ => new(Loc.T("读取失败", "Read failed"), Loc.T($"读取 Magpie 额度失败（HTTP {status}）。", $"Reading Magpie quotas failed (HTTP {status})."), (HttpStatusCode)status)
    };

    internal static ProviderSnapshot ToSnapshot(AppEntry entry, MagpieReport report, ProviderSnapshot? previous, DateTimeOffset now)
    {
        var root = new ProviderSnapshot(ProviderId.Magpie)
        {
            Configurations = [entry.ConfigurationKey], Source = ProviderCatalog.Name(ProviderId.Magpie),
            QuotaTime = now, PlanSource = ProviderCatalog.Name(ProviderId.Magpie)
        };
        if (report.Version.Length > 0) root.Details["version"] = report.Version;
        var old = previous?.AccountQuotas.GroupBy(a => a.AccountKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal)
            ?? new Dictionary<string, ProviderSnapshot>(StringComparer.Ordinal);

        foreach (var account in report.Accounts)
        {
            ProviderSnapshot column;
            // A failed reading, with or without values of its own, keeps the account's last trusted reading when there is one.
            // Identities that could not be told apart never inherit another account's data.
            if ((account.Metrics.Count == 0 || account.Error.Length > 0) && account.Inheritable
                && old.TryGetValue(account.Key, out var prior) && prior.Metrics.Count > 0 && !prior.Unverified)
            {
                column = Copy(prior);
                column.AccountTitle = account.Title;
                column.Plan = account.Plan.Length > 0 ? account.Plan : prior.Plan;
                column.IsStale = true;
                column.LiveQuota = false;
                column.Unverified = false;
                column.QuotaTime = prior.QuotaTime;
                column.StatusLabel = account.Error.Length > 0 ? Loc.T("读取失败", "Read failed") : Loc.T("没有新读数", "No new reading");
                column.Status = (account.Error.Length > 0 ? account.Error : Loc.T("这次没有返回这个账户的额度。", "This account returned no quota this time."))
                    + Loc.T($" 显示 {prior.QuotaTime?.LocalDateTime:MM-dd HH:mm} 读取的数据。", $" Showing the data read at {prior.QuotaTime?.LocalDateTime:MM-dd HH:mm}.");
            }
            else
            {
                column = new ProviderSnapshot(ProviderId.Magpie)
                {
                    AccountKey = account.Key, AccountTitle = account.Title, Plan = account.Plan,
                    PlanSource = account.Provider.Length > 0 ? ProviderCatalog.Name(ProviderId.Magpie) + " · " + account.Provider : ProviderCatalog.Name(ProviderId.Magpie),
                    Scope = "account", Source = ProviderCatalog.Name(ProviderId.Magpie), QuotaTime = account.ReadAt ?? now,
                    Details = new Dictionary<string, string>(account.Details), Metrics = account.Metrics.ToList()
                };
                bool hasError = account.Error.Length > 0;
                column.LiveQuota = account.Metrics.Count > 0 && !hasError;
                column.IsStale = hasError && account.Metrics.Count > 0;
                // Values that came with an error and had no trusted older reading are shown as stale once, but never cached
                // as the account's last good reading.
                column.Unverified = hasError && account.Metrics.Count > 0;
                column.StatusLabel = hasError ? Loc.T("读取失败", "Read failed")
                    : account.Metrics.Count > 0 ? Loc.T("已连接", "Connected") : Loc.T("没有额度", "No quota");
                column.Status = column.StatusLabel;
                var message = hasError ? account.Error : account.Metrics.Count == 0 ? Loc.T("Magpie 没有返回这个账户可显示的额度。", "Magpie returned no displayable quota for this account.") : "";
                if (message.Length > 0) column.Status = Join(column.Status, message);
                if (account.Warnings.Count > 0) column.Status = Join(column.Status, string.Join(Loc.T("；", "; "), account.Warnings));
                if (column.Status.Length > 500) column.Status = column.Status[..500];
            }
            root.AccountQuotas.Add(column);
        }

        if (root.AccountQuotas.Count == 0)
        {
            root.StatusLabel = Loc.T("没有额度", "No quota");
            root.Status = Loc.T("Magpie 没有返回任何账户或额度。", "Magpie returned no accounts or quotas.");
            if (report.Warnings.Count > 0) root.Status = Join(root.Status, string.Join(Loc.T("；", "; "), report.Warnings));
            return root;
        }

        foreach (var column in root.AccountQuotas)
        {
            root.Metrics.AddRange(column.Metrics.Select(metric => metric with { Label = column.AccountTitle + " · " + metric.Label }));
            if (column.LiveQuota) root.LiveQuota = true;
            if (column.IsStale) root.IsStale = true;
        }
        int failed = report.Accounts.Count(account => account.Error.Length > 0);
        root.StatusLabel = root.LiveQuota ? Loc.T("已连接", "Connected") : root.AccountQuotas[0].StatusLabel;
        root.Status = root.LiveQuota ? Loc.T("已连接", "Connected") : root.AccountQuotas[0].Status;
        if (root.LiveQuota && failed > 0) root.Status = Join(root.Status, Loc.T($"{failed} 个账户读取失败", $"{failed} account(s) failed to read"));
        if (root.LiveQuota && report.Warnings.Count > 0) root.Status = Join(root.Status, string.Join(Loc.T("；", "; "), report.Warnings));
        if (root.Status.Length > 500) root.Status = root.Status[..500];
        return root;
    }

    // The part of a reading that may be kept as the last good snapshot: failed responses whose values could not be matched
    // to a trusted older reading are dropped. Root metrics and status follow the columns that remain.
    internal static ProviderSnapshot Trusted(ProviderSnapshot source)
    {
        if (source.AccountQuotas.Count == 0) return source;
        var copy = Copy(source);
        copy.AccountQuotas = copy.AccountQuotas.Where(column => !column.Unverified).ToList();
        copy.Metrics = [];
        copy.LiveQuota = false;
        copy.IsStale = false;
        foreach (var column in copy.AccountQuotas)
        {
            copy.Metrics.AddRange(column.Metrics.Select(metric => metric with { Label = column.AccountTitle + " · " + metric.Label }));
            if (column.LiveQuota) copy.LiveQuota = true;
            if (column.IsStale) copy.IsStale = true;
        }
        if (copy.AccountQuotas.Count == 0) return copy;
        copy.StatusLabel = copy.LiveQuota ? Loc.T("已连接", "Connected") : copy.AccountQuotas[0].StatusLabel;
        copy.Status = copy.LiveQuota ? Loc.T("已连接", "Connected") : copy.AccountQuotas[0].Status;
        int failed = copy.AccountQuotas.Count(column => column.StatusLabel == Loc.T("读取失败", "Read failed"));
        if (copy.LiveQuota && failed > 0) copy.Status = Join(copy.Status, Loc.T($"{failed} 个账户读取失败", $"{failed} account(s) failed to read"));
        if (copy.Status.Length > 500) copy.Status = copy.Status[..500];
        return copy;
    }

    internal static ProviderSnapshot Failure(AppEntry entry, ProviderSnapshot? previous, string label, string message, DateTimeOffset now)
    {
        if (previous is not null && previous.AccountQuotas.Count > 0)
        {
            var copy = Copy(previous);
            copy.Configurations = [entry.ConfigurationKey];
            copy.LiveQuota = false;
            copy.IsStale = true;
            copy.StatusLabel = label;
            copy.Status = message + Loc.T($" 显示 {previous.QuotaTime?.LocalDateTime:MM-dd HH:mm} 读取的数据。", $" Showing the data read at {previous.QuotaTime?.LocalDateTime:MM-dd HH:mm}.");
            foreach (var column in copy.AccountQuotas)
            {
                column.LiveQuota = false;
                column.IsStale = true;
                column.StatusLabel = label;
                var time = column.QuotaTime ?? previous.QuotaTime;
                column.Status = message + Loc.T($" 显示 {time?.LocalDateTime:MM-dd HH:mm} 读取的数据。", $" Showing the data read at {time?.LocalDateTime:MM-dd HH:mm}.");
                if (column.Status.Length > 500) column.Status = column.Status[..500];
            }
            if (copy.Status.Length > 500) copy.Status = copy.Status[..500];
            return copy;
        }
        return new ProviderSnapshot(ProviderId.Magpie)
        {
            Configurations = [entry.ConfigurationKey], Source = ProviderCatalog.Name(ProviderId.Magpie), QuotaTime = now,
            StatusLabel = label, Status = message
        };
    }

    internal static ProviderSnapshot Copy(ProviderSnapshot source)
    {
        var copy = source.Copy();
        copy.Quotas = source.Quotas.ToList();
        copy.Metrics = source.Metrics.ToList();
        copy.Configurations = [.. source.Configurations];
        copy.Details = new Dictionary<string, string>(source.Details);
        copy.AccountQuotas = source.AccountQuotas.Select(Copy).ToList();
        return copy;
    }
}
