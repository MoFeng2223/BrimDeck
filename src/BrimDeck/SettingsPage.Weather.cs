using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// "天气": the current location and the saved cities, the collapsed part, the looks, the units, the alerts and the source. The window
// that adds a city is in SettingsPage.Weather.AddCity.cs, QWeather's in SettingsPage.Weather.QWeather.cs.
public sealed partial class SettingsWindow
{
    private PageSpec WeatherPage()
    {
        // The place, the source and the style are read by the panels' weather itself, after the settings are written.
        void Reads() { foreach (var deck in _app.Decks) deck.WeatherSelectionChanged(); }
        RowSpec InBar(RowSpec row) => NeedsBar(row, CompactPart.Weather);
        RowSpec Alert(RowSpec row) => row.Refresh(DeckRefresh.None).After(Reads).Need(s => s.NoticesEnabled, InPanel(DeckPage.Notices), Loc.T("通知已关闭", "Notices are off"));
        string automatic = Loc.T("自动", "Automatic"), qweather = WeatherSources.Name(HeFengSource.Id);
        return new()
        {
            Id = SettingsPage.Weather, Title = Loc.T("天气", "Weather"), Group = FeaturesGroup,
            Icon = "M11.7 12.7H6A4.7 4.7 0 1 1 10.5 6.7H11.7A3 3 0 1 1 11.7 12.7Z",
            Words = ["城市", "下雨", "温度", "预警", "city", "rain", "temperature", "forecast"],
            Feature = SettingsPage.Weather, Entered = EnterWeather, Left = LeaveWeather,
            Keeps = Loc.T("恢复默认不会删除已添加的城市，也不会清除和风天气的密钥。", "The cities you added and the QWeather key are kept."),
            Sections =
            [
                new()
                {
                    Id = "cities", Title = Loc.T("城市", "Cities"), Words = ["定位", "位置", "地点", "location", "place"],
                    Rows =
                    [
                        SwitchRow("wLocate", Loc.T("使用当前位置", "Use current location"), s => s.Weather.UseLocation, (s, v) =>
                            {
                                s.Weather.UseLocation = v;
                                if (!v && s.WeatherSelected < 0 && s.WeatherCities.Count > 0) s.WeatherSelected = 0;
                            }).Refresh(DeckRefresh.None).After(() => { Reads(); _ = LocateWeather(); }).Message(LocatedMessage).Words("定位", "locate", "GPS"),
                        ButtonRow("wCities", Loc.T("其他城市", "Other cities"), new RowButton(Loc.T("添加城市", "Add city"), ShowAddCity, Enabled: () => S.WeatherCities.Count < DeckSettings.MaxWeatherCities))
                            .Words("添加城市", "城市列表", "删除城市", "add city")
                            .Message(() => S.WeatherCities.Count >= DeckSettings.MaxWeatherCities ? new(CitiesFull) : null).Body(CityList, follows: true)
                    ]
                },
                new()
                {
                    Id = "bar", Title = Loc.T("收起时", "Collapsed"), Top = WeatherBarPreview, Words = ["收起外观", "collapsed view"],
                    Rows =
                    [
                        InBar(SwitchRow("wCity", Loc.T("显示位置名称", "Show place name"), s => s.Weather.CompactCity, (s, v) => s.Weather.CompactCity = v)).Words("城市名称", "地名"),
                        InBar(SwitchRow("wName", Loc.T("显示天气名称", "Show condition"), s => s.Weather.CompactCondition, (s, v) => s.Weather.CompactCondition = v)).Words("晴", "多云", "weather name"),
                        InBar(ChoiceRow("wFeels", Loc.T("温度", "Temperature"), [(false, Loc.T("实际温度", "Actual")), (true, Loc.T("体感温度", "Feels like"))], s => s.Weather.CompactFeelsLike, (s, v) => s.Weather.CompactFeelsLike = v))
                    ]
                },
                new()
                {
                    Id = "look", Title = Loc.T("样式", "Style"), Words = ["显示", "外观", "appearance"],
                    Rows =
                    [
                        ChoiceRow("wStyle", Loc.T("外观样式", "View style"), [(WeatherViewStyle.Standard, Loc.T("经典", "Classic")), (WeatherViewStyle.DotMatrix, Loc.T("点阵天空", "Dot matrix"))],
                            s => s.Weather.Style, (s, v) => s.Weather.Style = v).After(Reads)
                            .Help(Loc.T("展开的天气页和收起时的天气图标都使用这个样式。两种样式的面板尺寸分别保存。", "Used by the weather page and by the icon on the collapsed island. Each style keeps a panel size of its own.")),
                        NeedsPanel(ListRow("wBack", Loc.T("点阵天空的背景", "Dot-matrix backdrop"), Backdrops(), s => s.Weather.DotBackdrop, (s, v) => s.Weather.DotBackdrop = v), DeckPage.Weather).After(Reads).Under()
                            .Need(s => s.Weather.Style == WeatherViewStyle.DotMatrix, "wStyle", Loc.T("只用于“点阵天空”样式", "Only for the Dot matrix style")).Words("点阵天空背景", "地形", "horizon", "sky")
                            .Help(Loc.T("“自动”按所在位置的海拔和周边地形选择地平线的样式。", "Automatic picks the horizon by the elevation and terrain around the place."))
                    ]
                },
                new()
                {
                    Id = "unit", Title = Loc.T("单位", "Units"),
                    Rows =
                    [
                        ChoiceRow("wTemp", Loc.T("温度单位", "Temperature unit"), [(TemperatureUnit.Celsius, Loc.T("摄氏度 °C", "Celsius °C")), (TemperatureUnit.Fahrenheit, Loc.T("华氏度 °F", "Fahrenheit °F"))],
                            s => s.Weather.Temperature, (s, v) => s.Weather.Temperature = v),
                        ListRow("wWind", Loc.T("风速单位", "Wind speed unit"), [(WindUnit.Scale, Loc.T("风力等级", "Beaufort scale")), (WindUnit.Kmh, "km/h"), (WindUnit.Ms, "m/s"), (WindUnit.Mph, "mph")],
                            s => s.Weather.Wind, (s, v) => s.Weather.Wind = v)
                    ]
                },
                new()
                {
                    Id = "tips", Title = Loc.T("提醒", "Alerts"), Words = ["下雨", "台风", "暴雨", "storm"],
                    Rows =
                    [
                        Alert(SwitchRow("wWarn", Loc.T("气象预警", "Weather warnings"), s => s.Weather.Warnings, (s, v) => s.Weather.Warnings = v))
                            .Help(Loc.T("面板上显示的位置发布新的预警时提醒。", "When a new warning is issued for the place the panel shows.")),
                        Alert(SwitchRow("wRain", Loc.T("降雨提醒", "Rain alerts"), s => s.Weather.RainAlerts, (s, v) => s.Weather.RainAlerts = v)).Words("下雪", "snow")
                            .Help(Loc.T("两小时内将要下雨或下雪时提醒一次。", "Once when rain or snow is to start within two hours."))
                    ]
                },
                new()
                {
                    Id = "source", Title = Loc.T("数据来源", "Data source"), Words = ["天气服务", "weather service"],
                    Rows =
                    [
                        // The panels read again by themselves (Reads), so the change does not build the collapsed row first.
                        ListRow<string>("wSource", Loc.T("来源", "Source"), () => [(WeatherSettings.AutoSource, automatic), (HeFengSource.Id, qweather)], Bind(s => s.Weather.Source, (s, v) => s.Weather.Source = v),
                            blocked: source => source == HeFengSource.Id && !QWeatherReady ? NoQWeatherKey : null).Refresh(DeckRefresh.None).After(Reads)
                            .Help(Loc.T("自动：根据地点所在的地区，选用合适的天气服务。\n和风天气：需要先在下面填写自己的 API Host 与 API Key。",
                                "Automatic: picks a suitable weather service for the region of each place.\nQWeather: needs your own API Host and API Key, filled in below."))
                            .Message(() => S.Weather.Source == HeFengSource.Id && !QWeatherReady ? new(Loc.T("还没有填写和风天气的密钥，无法读取天气。", "The QWeather key is not filled in, so no weather can be read."), MessageKind.Caution) : null),
                        CustomRow("wHefeng", Loc.T("和风天气的密钥", "QWeather key"), QWeatherState).Words("API Key", "API Host", "和风天气")
                            .Help(Loc.T("可选。填写自己的 API Host 与 API Key 后，可以在“来源”中选择和风天气。", "Optional. With your own API Host and API Key, QWeather can be chosen as the source."))
                            .Message(() => QWeatherReady && HeFengMonitor.Current is { State: HeFengState.Failed or HeFengState.NotSent } check ? new(check.Detail, check.State == HeFengState.Failed ? MessageKind.Bad : MessageKind.Plain) : null)
                    ]
                },
                PanelSize(DeckPage.Weather, Loc.T("“经典”与“点阵天空”的尺寸分别保存。", "Classic and Dot matrix each keep their own size."))
            ]
        };
    }
    private static string CitiesFull => Loc.T($"最多保存 {DeckSettings.MaxWeatherCities} 个城市，请先删除一个。", $"At most {DeckSettings.MaxWeatherCities} cities can be saved. Remove one first.");
    private static string NoQWeatherKey => Loc.T("需要先填写和风天气的密钥", "Fill in the QWeather key first");

    private static (WeatherDotBackdropMode, string)[] Backdrops() =>
    [
        (WeatherDotBackdropMode.Auto, Loc.T("自动（按位置地貌推断）", "Automatic (by location)")), (WeatherDotBackdropMode.Classic, Loc.T("经典双丘", "Classic hills")),
        (WeatherDotBackdropMode.Alpine, Loc.T("高山雪峰", "Alpine peaks")), (WeatherDotBackdropMode.KarstHills, Loc.T("峰林丘陵", "Karst hills")),
        (WeatherDotBackdropMode.Coastal, Loc.T("海滨港湾", "Coastal bay")), (WeatherDotBackdropMode.LakeRiver, Loc.T("江河湖畔", "Riverside & lake")),
        (WeatherDotBackdropMode.Skyline, Loc.T("都市天际线", "City skyline")), (WeatherDotBackdropMode.Forest, Loc.T("林海松坡", "Pine ridge")),
        (WeatherDotBackdropMode.Desert, Loc.T("沙丘戈壁", "Desert dunes")), (WeatherDotBackdropMode.Plain, Loc.T("平原旷野", "Open plain")),
        (WeatherDotBackdropMode.Volcanic, Loc.T("火山孤峰", "Volcanic cone")), (WeatherDotBackdropMode.TropicalIsland, Loc.T("热带椰湾", "Tropical bay")),
        (WeatherDotBackdropMode.OldTown, Loc.T("古城檐脊", "Historic roofs")), (WeatherDotBackdropMode.CanyonMesa, Loc.T("丹霞台地", "Canyon mesa")),
        (WeatherDotBackdropMode.Savanna, Loc.T("疏林草原", "Savanna steppe")), (WeatherDotBackdropMode.PolarTundra, Loc.T("极地冰原", "Polar icefield"))
    ];

    // The panel's first-use "选择城市" (App.OpenWeatherAddCity, once this page is shown): the add-city window over it, and the city
    // added there is the one the panel shows. A window already open over the settings is brought forward instead, and nothing is
    // left to open later.
    internal void OpenWeatherAddCity()
    {
        if (FrontDialog() || _at.Page != SettingsPage.Weather) return;
        Dispatcher.BeginInvoke(() => ShowAddCity(true), DispatcherPriority.Loaded);
    }

    // ---- The current location ----
    // While the page is open: what locating found, and whether it failed or still runs.
    private CancellationTokenSource? _weatherStop, _weatherLocate;
    private City? _weatherHere;
    private bool _weatherMissed, _weatherLocating;
    // Read from files off the window's thread each time the page opens, and kept for the next time: the place of an earlier run, and
    // whether QWeather's key is there (null until that is known, which counts as there).
    private static string? _weatherBefore;
    private static bool? _qweatherKey;
    // Located only while the current location is used and the weather is on in some panel (App.FeatureOn).
    private bool LocatesWeather => S.Weather.UseLocation && _app.FeatureOn(SettingsPage.Weather) && !WeatherData.Offline;
    private bool QWeatherReady => S.Weather.HeFengHost.Trim().Length > 0 && _qweatherKey != false;

    private void EnterWeather()
    {
        // Built again in place, the page keeps what it knows.
        if (_weatherStop is not null) return;
        _weatherStop = new(); _weatherHere = null; _weatherMissed = false; _weatherAsked = null;
        HeFengMonitor.Changed += QWeatherChecked;
        _ = ReadWeather(_weatherStop.Token);
    }
    private async Task ReadWeather(CancellationToken token)
    {
        // Said from the start, as locating follows.
        bool locate = _weatherLocating = LocatesWeather; var settings = S;
        var (before, key) = await Task.Run(() =>
        {
            var state = WeatherData.Load(() => settings);
            return (state.TrySnapshot(state.AutoKey, out var cached) ? cached.Name : null, WeatherSecrets.HasKey);
        });
        if (token.IsCancellationRequested) return;
        (_weatherBefore, _qweatherKey) = (before, key);
        if (locate) { _weatherLocating = false; _ = LocateWeather(); }
        RefreshRows();
    }
    private void LeaveWeather()
    {
        HeFengMonitor.Changed -= QWeatherChecked;
        _weatherStop?.Cancel(); _weatherStop?.Dispose(); _weatherStop = null; _weatherLocate = null; _weatherLocating = false;
    }
    // Run with every refresh of the page: locating ends as soon as nothing asks for it any more.
    private void StopUnwantedLocating()
    {
        if (_weatherLocate is not { } locate || LocatesWeather) return;
        _weatherLocate = null; _weatherLocating = false; locate.Cancel();
    }
    private void QWeatherChecked(HeFengCheck _) => Dispatcher.BeginInvoke(RefreshRows);

    private async Task LocateWeather()
    {
        if (_weatherStop is not { } stop || _weatherLocating || !LocatesWeather) return;
        using var locate = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var token = locate.Token; var weather = S.Weather; _weatherLocate = locate;
        _weatherLocating = true; _weatherMissed = false;
        _ = Dispatcher.BeginInvoke(RefreshRows);
        City? city = null;
        try { city = await Task.Run(() => WeatherData.LocateAsync(weather, token), token); }
        catch (Exception) { }
        if (ReferenceEquals(_weatherLocate, locate)) StopUnwantedLocating();
        if (token.IsCancellationRequested) return;
        _weatherLocate = null; _weatherLocating = false; _weatherMissed = city is null;
        if (city is not null) { _weatherHere = city; WeatherLive.Located(city); _weatherAsked = null; }
        RefreshRows();
    }

    // The place and how it was found. Before a location is found while BrimDeck runs, how is not known: the last place alone.
    private RowMessage? LocatedMessage()
    {
        if (!S.Weather.UseLocation) return null;
        if (_weatherMissed) return new(Loc.T("无法确定当前位置", "The current location could not be found"), MessageKind.Bad, (Loc.T("重试", "Try again"), () => _ = LocateWeather()));
        string how = WeatherData.LocatedByWindows ? Loc.T("由 Windows 定位确定", "Found by Windows location") : Loc.T("按网络地址估计", "Estimated from the network address");
        string full = _weatherHere?.Name ?? _weatherBefore ?? "";
        if (City.FirstOf(full) is "" or "当前位置")
            return new(_weatherHere is not null ? Loc.T("当前位置", "Current location") + " · " + how : _weatherLocating ? Loc.T("正在定位…", "Finding the location…") : Loc.T("尚未定位", "Not located yet"));
        var (name, parent) = WeatherView.PlaceNames(full);
        string place = parent.Length == 0 ? name : Loc.T(parent + " " + name, name + ", " + parent);
        return new(_weatherHere is not null || WeatherData.Located ? place + " · " + how : place);
    }

    // ---- The saved cities ----
    private const double CityRowHeight = 48;
    // The rows stand as long as they show the cities in their order, so a row dropped in its new place glides there.
    private FrameworkElement CityList()
    {
        var rows = new StackPanel();
        void Write(List<City> cities, int selected) { Change(s => { s.WeatherCities = cities; s.WeatherSelected = selected; }, DeckRefresh.None); foreach (var deck in _app.Decks) deck.WeatherSelectionChanged(); }
        void Remove(City city, bool keyboard)
        {
            var before = S.WeatherCities.ToList(); int selected = S.WeatherSelected, at = before.IndexOf(city);
            if (at < 0) return;
            var left = before.ToList(); left.RemoveAt(at);
            Write(left, selected == at ? S.Weather.UseLocation || left.Count == 0 ? -1 : 0 : selected > at ? selected - 1 : selected);
            string name = City.FirstOf(city.Name);
            Toast(Loc.T($"已删除“{name}”", $"{name} removed"), () => Write(before, selected));
            // The keyboard goes on from the row that took its place.
            if (keyboard && rows.Children.Count > 0) ((Grid)((Border)rows.Children[Math.Min(at, rows.Children.Count - 1)]).Child).Children.OfType<Button>().First().Focus();
        }
        void Fill()
        {
            if (_appDrag is not null || rows.Children.OfType<Border>().Select(row => (City)row.Tag).SequenceEqual(S.WeatherCities)) return;
            rows.Children.Clear();
            foreach (var city in S.WeatherCities)
            {
                var line = new Grid { Height = CityRowHeight, Background = Brushes.Transparent };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) }); line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var grip = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-6, 0, 0, 0), Child = Grip(TextTertiary) };
                line.Children.Add(grip);
                string above = City.AboveOf(city.Name);
                var words = TwoLines(TextLine(City.FirstOf(city.Name), 14), above.Length > 0 ? TextLine(above, 12, TextSecondary) : null);
                Grid.SetColumn(words, 1); line.Children.Add(words);
                Button remove = null!;
                remove = GlyphButton("M 0,0 L 9,9 M 9,0 L 0,9", 9, 9, Loc.T("删除", "Remove"), () => Remove(city, remove.IsKeyboardFocused));
                AutomationProperties.SetName(remove, Loc.T("删除 ", "Remove ") + city.Name);
                remove.Width = 28; remove.Height = 28; remove.Padding = new Thickness(0); remove.Margin = new Thickness(8, 0, -9, 0); remove.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(remove, 2); line.Children.Add(remove);
                rows.Children.Add(new Border { Child = line, Tag = city, RenderTransform = new TranslateTransform(), BorderBrush = UI.Brush(_palette.RowDivider), Background = Brushes.Transparent });
                AttachDrag(grip, city.Name, () => rows, CityRowHeight, list =>
                {
                    var current = S.WeatherCities.ElementAtOrDefault(S.WeatherSelected); var order = SettingsSorting.Reorder(S.WeatherCities, one => one, list);
                    Write(order, current is null ? -1 : order.IndexOf(current));
                });
            }
            UpdateDividers(rows);
            rows.Margin = new Thickness(0, rows.Children.Count > 0 ? 4 : 0, 0, 0);
        }
        Fill(); _live.Add(Fill); _live.Add(StopUnwantedLocating);
        return rows;
    }

    // ---- The preview ----
    // One part of the collapsed island by itself, drawn as the island draws it, or words in its place. key: what it is drawn from; it
    // is drawn again when that changes, and appears once there is one (null while it is still read).
    private FrameworkElement AlonePreview(Func<object?> key, Func<(FrameworkElement? Part, string Words)> build)
    {
        var frame = PreviewFrame(new Border()); object? drawn = null; bool built = false, waited = false;
        AutomationProperties.SetName(frame, Loc.T("收起时的预览", "Preview of the island"));
        _live.Add(() =>
        {
            if (key() is not { } from) { waited = !built; return; }
            object now = (PanelTheme.Generation, Fonts.Version, from);
            if (built && now.Equals(drawn)) return;
            built = true; drawn = now;
            var (part, words) = build(); var look = PanelTheme.Main;
            var line = new Grid { IsHitTestVisible = false };
            if (words.Length > 0)
            {
                var said = TextLine(words, 12, TextTertiary); said.VerticalAlignment = VerticalAlignment.Center; said.HorizontalAlignment = part is null ? HorizontalAlignment.Center : HorizontalAlignment.Right; said.Margin = new Thickness(14, 0, 14, 0);
                line.Children.Add(said);
            }
            if (part is not null)
            {
                part.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(new Border { Child = part, Height = 30, Padding = new Thickness(13, 0, 13, 0), CornerRadius = new CornerRadius(15), Background = UI.Brush(look.Hex("surface")), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            frame.Child = line;
            if (waited) { waited = false; Soft.Enter(line, 0); }
        });
        return frame;
    }

    // The last reading of the place the panel shows; without one, an example that says so. It is read off the window's thread, once a
    // minute at most while the place stays the same, and kept for the next time the page opens.
    private static (WeatherLive.Selection Place, WeatherLive.Reading? Reading)? _weatherShown;
    private (WeatherLive.Selection Place, long Minute)? _weatherAsked;
    private async Task AskReading(WeatherLive.Selection place, CancellationToken token)
    {
        var reading = await WeatherLive.ForPreviewAsync(place);
        if (token.IsCancellationRequested || _weatherAsked?.Place != place) return;
        _weatherShown = (place, reading); RefreshRows();
    }
    private FrameworkElement WeatherBarPreview() => AlonePreview(() =>
    {
        var looks = (S.Weather.CompactCity, S.Weather.CompactCondition, S.Weather.CompactFeelsLike, S.Weather.Temperature, S.Weather.Style);
        if (MainWindow.WeatherSelection(S) is not { } place) return (looks, (WeatherLive.Reading?)null, false);
        var ask = (place, Environment.TickCount64 / 60_000);
        if (_weatherAsked != ask && _weatherStop is { } stop) { _weatherAsked = ask; _ = AskReading(place, stop.Token); }
        return _weatherShown is { } shown && shown.Place == place ? (looks, shown.Reading, true) : null;
    }, () =>
    {
        if (MainWindow.WeatherSelection(S) is null) return (null, Loc.T("没有可以显示的城市，收起时不显示天气", "No place to show, so the island shows no weather"));
        var look = PanelTheme.Main; var reading = _weatherShown?.Reading; double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var shown = reading ?? new(Loc.T("五常街道 · 余杭区", "San Francisco · California"), 21, 19, 2, true, default);
        var part = CompactWeatherBadge.Build(shown.Name, shown.Temperature, shown.Feels, shown.Code, shown.Day, S.Weather, 1, look.Primary, look.Secondary, WeatherInks.For(look), dpi, look, shown.Warning,
            WeatherPhenomenon.Resolve(shown.Code, windKmh: shown.WindKmh, tempC: shown.Temperature, feelsLikeC: shown.Feels));
        return (part, reading is null ? Loc.T("还没有天气数据，此处为示例", "No reading yet; an example") : "");
    });
}
