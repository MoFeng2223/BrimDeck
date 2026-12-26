using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// What the notices' settings have to ask Windows and the disk for. It is read away from the UI thread as the page opens and as the
// window comes forward, and kept while BrimDeck runs: the page shows at once with what was known last, and only the rows whose
// answer changed follow. Nothing a row asks on a refresh waits for any of it.
public sealed partial class SettingsWindow
{
    // Installed: the Start menu entries among those asked for. Brim: whether brim.exe is beside BrimDeck; Found: whether a terminal
    // finds it. Short and Loop: the files imported for the notices that flash and for those that stay.
    private sealed record NoticeFacts(IReadOnlySet<string> Installed, bool Brim, bool Found, IReadOnlyList<string> Distros, IReadOnlyList<string> Short, IReadOnlyList<string> Loop);
    private static NoticeFacts? s_noticeFacts;
    // Windows' banner switch of each application asked for: null while its notifications are off in Windows, or when it cannot be read.
    private static readonly Dictionary<string, bool?> s_banners = new(StringComparer.OrdinalIgnoreCase);
    private static Task<bool> s_bannerWrites = Task.FromResult(true);
    // What went wrong with an application's banner switch, by application id.
    private readonly Dictionary<string, string> _bannerNotes = new(StringComparer.OrdinalIgnoreCase);
    // Counts the changes of each application's switch: what comes of an earlier one is no longer said.
    private readonly Dictionary<string, int> _bannerChanges = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _bannersAsked = new(StringComparer.OrdinalIgnoreCase);
    // The reading under way: a later one, a change or the page's leaving makes its answer void.
    private int _factsRound;

    // How the settings learn whether an application is installed (by its Start menu entry) and whether brim is found in a terminal,
    // and how they add BrimDeck's folder to PATH; the rendering of this page for checking puts its own in their place, so that it
    // shows every state without reading or writing the registry.
    internal Func<string, bool> AppInstalled = appId => AppIdentity.RegisteredName(appId) is not null;
    internal Func<bool> BrimOnPath = BrimCommand.OnPath;
    internal Func<string?> BrimAddToPath = BrimCommand.AddForUser;

    private async void ReadNoticeFacts()
    {
        if (Center is not { } center) return;
        int round = ++_factsRound; var registry = center.BannerRegistry; string sounds = center.SoundFolder;
        string[] banners = [.. ListedApps().Select(app => app.Key).Append(NoticeKeys.Windows(TelegramApp.StoreId)).Where(HasBanner).Select(key => WindowsId(key)!)];
        var (installed, onPath) = (AppInstalled, BrimOnPath);
        await s_bannerWrites;
        var apps = ShellAppIcon.RunOnStaAsync(() => new[] { "QQ", TelegramApp.InstalledId, TelegramApp.StoreId }.Where(installed).ToHashSet(StringComparer.Ordinal));
        var rest = await Task.Run(() =>
        {
            if (s_noticeFacts is null) NoticeLetter.Warm();
            var shown = banners.Distinct(StringComparer.OrdinalIgnoreCase).Select(appId =>
            {
                try { return (appId, NoticeBanners.Shown(registry, appId)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return (appId, null); }
            }).ToList();
            bool brim = BrimCommand.Installed;
            return (Banners: shown, Brim: brim, Found: !brim || onPath(), Distros: WslLocations.Distributions(),
                Short: NoticeSounds.Files(NoticeSounds.GroupFolder(sounds, NoticeSoundKind.Short)), Loop: NoticeSounds.Files(NoticeSounds.GroupFolder(sounds, NoticeSoundKind.Loop)));
        });
        var facts = new NoticeFacts(await apps ?? new HashSet<string>(), rest.Brim, rest.Found, rest.Distros, rest.Short, rest.Loop);
        if (round != _factsRound) return;
        s_noticeFacts = facts; _commonApps = null;
        foreach (var (appId, shown) in rest.Banners) s_banners[appId] = shown;
        RefreshRows();
    }

    // One not asked for yet (an application added while the page is open) is read soon after.
    private bool BannerKnown(string appId)
    {
        if (s_banners.ContainsKey(appId)) return true;
        if (_bannersAsked.Add(appId)) Dispatcher.BeginInvoke(DispatcherPriority.Background, ReadNoticeFacts);
        return false;
    }
    private static bool BannerOn(string appId) => s_banners.GetValueOrDefault(appId) == true;
    private bool OffInWindows(string key) => HasBanner(key) && s_banners.TryGetValue(WindowsId(key)!, out var shown) && shown is null;

    // Shows the switch as asked and writes Windows' setting in the background; one that does not stay goes back, which is said.
    private async void SetBanner(string appId, bool shown)
    {
        if (Center is not { } center) return;
        var registry = center.BannerRegistry; _factsRound++;
        int change = _bannerChanges[appId] = _bannerChanges.GetValueOrDefault(appId) + 1;
        s_banners[appId] = shown; _bannerNotes.Remove(appId); RefreshRows();
        var write = s_bannerWrites = s_bannerWrites.ContinueWith(_ => NoticeBanners.SetShown(registry, appId, shown), TaskScheduler.Default);
        bool stays = await write;
        if (!stays && change == _bannerChanges[appId]) _bannerNotes[appId] = shown ? Loc.T("未能打开系统横幅，请在 Windows 设置中打开", "The system banner could not be turned on; turn it on in Windows Settings") : Loc.T("未能关闭系统横幅，请在 Windows 设置中关闭", "The system banner could not be turned off; turn it off in Windows Settings");
        // Read once the last of the writes is through.
        if (ReferenceEquals(write, s_bannerWrites)) ReadNoticeFacts();
    }

    // Builds the elements of a long list: the first ones at once, the rest a few at a time between other work, so that the window
    // answers meanwhile. The rest stop once the list they belong to is no longer wanted.
    private void Gradually<T>(IReadOnlyList<T> items, int atOnce, Action<T> build, Func<bool> wanted)
    {
        foreach (var item in items.Take(atOnce)) build(item);
        var live = _live;
        void Next(int at)
        {
            if (at < items.Count) Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!wanted()) return;
                var clock = Stopwatch.StartNew(); var before = _live; int had = live.Count; _live = live;
                try { using (OwnFonts()) do build(items[at++]); while (at < items.Count && clock.ElapsedMilliseconds < 5); }
                finally { _live = before; }
                for (int i = had; i < live.Count; i++) live[i]();
                Next(at);
            });
        }
        Next(atOnce);
    }
}
