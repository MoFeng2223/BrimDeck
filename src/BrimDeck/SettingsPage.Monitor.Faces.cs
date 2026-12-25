using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The pictures of the expanded page's readings on the monitor's page: each drawn by the page's own parts (MonitorView) in the settings
// window's colors, with figures made up for the picture; the cores and the drives are this computer's.
public sealed partial class SettingsWindow
{
    private PanelLook? _cardLook;
    private bool _cardLookDark;
    // The window's cards as a panel theme, so the parts draw their text and tracks to read on them.
    private PanelLook CardLook
    {
        get
        {
            if (_cardLook is not null && _cardLookDark == _palette.Dark) return _cardLook;
            string track = _palette.Dark ? "#42424A" : "#D3D6DF", hover = _palette.Dark ? "#25252B" : "#E8E9EF";
            var file = new PanelThemeFile
            {
                FormatVersion = 1, Id = "settings-card", Base = _palette.Dark ? PanelThemes.Dark : PanelThemes.Light,
                Colors = new()
                {
                    ["surface"] = _palette.Card, ["popup"] = _palette.Popup, ["input"] = _palette.Input, ["textPrimary"] = _palette.Primary, ["textSecondary"] = _palette.Secondary, ["textTertiary"] = _palette.Tertiary,
                    ["accent"] = _palette.Accent, ["track"] = track, ["ringTrack"] = track, ["seekRail"] = track, ["outline"] = _palette.Border, ["hairline"] = _palette.RowDivider, ["rowDivider"] = _palette.RowDivider,
                    ["fill"] = _palette.Inset, ["fillSelected"] = hover, ["hover"] = hover, ["rowHover"] = hover, ["pressed"] = hover
                }
            };
            _cardLookDark = _palette.Dark;
            return _cardLook = PanelLook.Of(PanelThemes.Build(file.Id, file));
        }
    }

    // One reading's picture: its name, then the reading as its tile draws it at that size. It takes no pointer, so what it stands on is
    // dragged by it.
    private sealed class ReadingFace : Grid
    {
        private readonly SettingsWindow _owner; private readonly TextBlock _name; private readonly Border _room = new();
        private ExpandedGridTile _tile; private string _key = "";
        public ReadingFace(SettingsWindow owner, ExpandedGridTile tile)
        {
            _owner = owner; _tile = tile; IsHitTestVisible = false; ClipToBounds = true;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); RowDefinitions.Add(new RowDefinition());
            _name = owner.TextLine(GridTileName(tile), 11.5, owner.TextSecondary); _name.TextTrimming = TextTrimming.CharacterEllipsis;
            // The list begins with its tabs, which stand clear of the name.
            if (tile.Item == ExpandedItem.Processes) _name.Margin = new Thickness(0, 0, 0, 4);
            SetRow(_room, 1); Children.Add(_name); Children.Add(_room);
        }
        // Drawn again only when what it shows or how it is drawn has changed. later: with the page, for its first picture.
        public void Show(ExpandedGridTile? tile = null, bool later = false)
        {
            _tile = tile ?? _tile;
            if (later && _key.Length == 0) { if (!_waiting) { _waiting = true; _owner.Later(_room, () => { if (_key.Length == 0) Draw(); }); } }
            else Draw();
        }
        private bool _waiting;
        private void Draw()
        {
            var s = _owner.S; var look = _owner.CardLook;
            // Its place and its width change nothing but how wide it is drawn.
            var drives = _owner.GridDriveLetters();
            // A drive that is not connected keeps its place, and says so.
            bool away = _tile.Letter is { } own && drives.Length > 0 && !drives.Contains(own, StringComparer.OrdinalIgnoreCase);
            _name.Text = away ? Loc.T($"{_tile.Letter} 未连接", $"{_tile.Letter} disconnected") : GridTileName(_tile); Opacity = away ? .55 : 1;
            bool wide = _tile.Columns > 1;
            string key = string.Join("|", _tile.Rows, wide, look.Generation, PanelTheme.Generation, s.MonitorPalette, s.MonitorPalette == MonitorPalette.Custom ? s.MonitorCustomColors.Key : "",
                s.CompactWarningColor, s.CompactCriticalColor, s.MonitorLimits.Key, s.MonitorTemperatures, s.MonitorShowFree, s.CoreDisplay, s.CoreMatrixColumns, s.MonitorTrafficPeriod, string.Join(" ", drives));
            if (key == _key) return;
            _key = key;
            var colors = MonitorThemeColors.For(s).Map(color => look.Readable(color)); bool battery = Native.BatteryProvider.SystemHasBattery;
            // The page's own sizes at a small height, the figure a little smaller: a tile here is as high as two of its lines.
            var layout = MonitorLayout.For(400, 150, processes: false) with { Figure = 16 };
            var view = new MonitorView(_tile, layout, colors, s.MonitorTemperatures, new PowerOptions(PowerStyle.For(colors, look), BatteryModel.LowPercent, battery), s.CoreDisplay, s.MonitorShowFree, s.CoreMatrixColumns);
            PanelLook.Set(view, look); _room.Child = view;
            view.Update(_owner.SampleSnapshot(drives.Length > 0 ? drives : _tile.Letter is { } letter ? [letter] : ["C:", "D:"], battery), motion: false);
        }
    }

    // A quiet moment of a computer with this one's cores and drives.
    private MonitorSnapshot SampleSnapshot(IReadOnlyList<string> letters, bool battery)
    {
        const ulong GB = 1UL << 30, MB = 1UL << 20;
        double[] loads = [.40, .72, .30, .55, .81, .46, .62, .24, .35, .58, .44, .66];
        double[] Wave(double middle, double swing) => [.. Enumerable.Range(0, 60).Select(i => middle * (1 + swing * (Math.Sin(i * .45) * .6 + Math.Sin(i * 1.3 + 1) * .4)))];
        IReadOnlyList<CoreSample> own = _app.Monitor?.Latest?.Cpu.OrDefault?.Cores is { Count: > 0 } read ? read
            : [.. Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount)).Select(i => new CoreSample(i, 0, CoreTier.Unknown, i + 1, 0, 3600, 5000))];
        CoreSample[] cores = [.. own.Select((core, i) => core with { Usage = loads[i % loads.Length] * (core.Group == 0 ? 1 : .5) })];
        ProcessSample App(int id, string name, double cpu, double memory) => new(id, name, cpu * cores.Length, (ulong)(memory * MB), name) { GpuPercent = cpu / 2 };
        ProcessSample[] apps = [App(1, "Google Chrome", 6.1, 1240), App(2, "Visual Studio Code", 3.4, 980), App(3, "Microsoft Edge", 2, 620), App(4, "BrimDeck", .4, 130), App(5, Loc.T("资源管理器", "Explorer"), .3, 210),
            App(6, "Windows Terminal", .3, 90), App(7, "Spotify", .2, 310), App(8, "OneDrive", .1, 120), App(9, "Steam", .1, 260), App(10, "OBS Studio", 0, 240)];
        var gpu = new GpuSample(.36, (ulong)(3.4 * GB))
        {
            Name = "GPU", DedicatedTotal = 12 * GB, SharedBytes = (ulong)(.4 * GB), Temperature = 57,
            Engines = [new("3D", .36), new("Copy", .08), new("VideoDecode", .21), new("VideoEncode", .05), new("Compute", .03)]
        };
        double[] watts = Wave(64, .15);
        return new(DateTimeOffset.Now, cores.Length, new CpuSample(cores, 4300) { Temperature = 62 }, new MemorySample(32 * GB, (ulong)(19.5 * GB), (ulong)(24.6 * GB), (ulong)(37.8 * GB), (ulong)(6.2 * GB)),
            new NetworkSample(1_200_000, 86_000) { DownTotalBytes = 3.2e9, UpTotalBytes = 4.1e8, TotalPeriod = S.MonitorTrafficPeriod }, gpu,
            new ProcessList([.. apps.OrderByDescending(app => app.CpuPercent)], [.. apps.OrderByDescending(app => app.MemoryBytes)], apps))
        {
            Gpus = [gpu], CpuHistory = Wave(.4, .5), GpuHistory = Wave(.33, .4), DownHistory = Wave(1_000_000, .7), UpHistory = Wave(80_000, .6),
            Storage = [.. letters.Select((letter, i) => new StorageDrive(i, "", [new StorageVolume(letter, "", 512 * GB, (ulong)((i % 2 == 0 ? .52 : .31) * 512) * GB)])
                { SolidState = true, Temperature = new DiskTemperature("", 41 + i * 3), Activity = new DiskActivity(i % 2 == 0 ? .12 : .03, i % 2 == 0 ? 4_200_000 : 120_000, i % 2 == 0 ? 1_800_000 : 0) })],
            Power = new PowerSample(64, PowerOrigin.Estimated, PowerSource.Components, []), PowerHistory = watts, PowerSummary = new(watts.Max(), watts.Average(), watts.Length, 60),
            Battery = battery ? new BatterySample(82, BatteryState.Discharging, 1) : Reading<BatterySample>.Unavailable(""),
            Frames = new FrameSample(144, Loc.T("游戏", "Game")) { Refresh = 165, History = Wave(140, .08) }
        };
    }
}
