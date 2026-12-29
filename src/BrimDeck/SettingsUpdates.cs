using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private Window? _updateDialog;
    private int _updateOpenGeneration;

    internal async Task CheckUpdatesOnOpenAsync()
    {
        int generation = ++_updateOpenGeneration;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        await _app.Updates.CheckAsync(false, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        if (_app.Updates.ShouldPrompt(IsLoaded && IsVisible && WindowState != WindowState.Minimized, IsActive)) ShowUpdateDialog();
    }

    // The panel's update dot opens the About page and shows the update dialog, fetching the release details first if needed.
    internal async Task ShowUpdateNoticeAsync()
    {
        int generation = ++_updateOpenGeneration;
        Go(new(SettingsPage.About, "update"));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        if (!_app.Updates.HasUpdate) await _app.Updates.CheckAsync(true, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        ShowUpdateDialog();
    }

    private void UpdatesChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(UpdatesChanged); return; }
        if (_at.Page == SettingsPage.About) RefreshRows(); else RefreshNavigation();
    }

    internal void ShowUpdateDialog()
    {
        if (_updateDialog is not null || !_app.Updates.HasUpdate || !IsVisible) return;
        var dialog = new Window { Title = Loc.T("BrimDeck 更新", "BrimDeck Update"), Owner = this, Width = 510, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 24) };
        var title = TextLine(Loc.T("软件更新", "Software update"), 21, TextPrimary, FontWeights.SemiBold); title.Margin = new Thickness(0, 0, 0, 22); panel.Children.Add(title);
        var view = CreateUpdateView(true); panel.Children.Add(view.Root);
        var close = ActionButton(Loc.T("稍后", "Later"), dialog.Close); close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0); close.IsCancel = true; panel.Children.Add(close);
        void Refresh() { if (!dialog.Dispatcher.HasShutdownStarted) dialog.Dispatcher.InvokeAsync(view.Refresh); }
        void Theme()
        {
            _palette.Apply(dialog.Resources); dialog.Background = UI.Brush(Surface); dialog.Foreground = UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        }
        _app.Updates.Changed += Refresh; PaletteChanged += Theme;
        dialog.Closed += (_, _) => { _app.Updates.Changed -= Refresh; PaletteChanged -= Theme; _updateDialog = null; };
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface"); dialog.Content = frame;
        _updateDialog = dialog; _app.Updates.MarkPromptShown(); dialog.ShowModal();
    }

    private sealed record UpdateView(FrameworkElement Root, Action Refresh);
    // The state of the updates with what can be done about it beside it, the download's progress and what the new version brings: a row
    // of the About page, and the update dialog, which also takes the download route. The parts keep their places from one state to the
    // next: what is found stays on screen while it is checked again, and the space above the notes holds the progress or what went wrong.
    private UpdateView CreateUpdateView(bool dialog)
    {
        var updates = _app.Updates;
        var title = TextLine("", 14); AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        var detail = TextLine("", 12, TextSecondary); detail.TextWrapping = TextWrapping.Wrap; detail.LineHeight = 18;
        TextBlock Wrong()
        {
            var words = TextLine("", 12, _palette.Dark ? "#F0A6AA" : "#B12E3A"); words.TextWrapping = TextWrapping.Wrap; words.LineHeight = 18;
            AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Assertive); return words;
        }
        // A check that failed says so in the line's place, a download below it across the whole width.
        TextBlock checkError = Wrong(), error = Wrong();
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        labels.Children.Add(title); labels.Children.Add(detail); labels.Children.Add(checkError);

        Button Action(string text, Action act, bool filled = false)
        {
            // A filled button has no outline and is as large as one that has.
            int line = filled ? 0 : 1;
            var button = ActionButton(text, act, filled); if (!filled) button.Style = (Style)FindResource("SettingsOutlineButton");
            button.FontSize = 12.5; button.MinHeight = 30; button.Margin = new Thickness(8, 0, 0, 0); button.BorderThickness = new Thickness(line); button.Padding = new Thickness(14 - line, 0, 14 - line, 0);
            return button;
        }
        var check = Action(Loc.T("检查更新", "Check for updates"), () => { _ = updates.CheckAsync(true, _app.Lifetime.Token); }, true);
        var skip = Action(Loc.T("跳过此版本", "Skip this version"), updates.SkipVersion);
        var cancel = Action(Loc.T("取消下载", "Cancel download"), updates.CancelDownload);
        var primary = Action("", () =>
        {
            if (updates.Stage == AppUpdateStage.Ready) _app.InstallUpdate();
            else _ = updates.DownloadAsync(_app.Lifetime.Token);
        }, true);
        // A copy that cannot update itself is sent to the web page, by a link like every other that leaves for the web.
        var page = WebLink(Loc.T("前往下载页面", "Open download page"), Updates.GitHubUpdates.RepositoryUrl + "/releases/latest"); page.Margin = new Thickness(12, 0, 0, 0); page.VerticalAlignment = VerticalAlignment.Center;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { check, skip, cancel, primary, page }) actions.Children.Add(button);
        var header = new Grid { MinHeight = 40 }; header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(labels); Grid.SetColumn(actions, 1); header.Children.Add(actions);

        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 4, VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("SettingsUpdateProgress") };
        AutomationProperties.SetName(progress, Loc.T("更新下载进度", "Update download progress"));
        var elsewhere = TextLine(Loc.T("当前程序不是通过安装包或免安装压缩包获得的，无法在应用内更新。请前往下载页面下载新版本。",
            "This copy did not come from the installer or the portable package and cannot update itself. Download the new version from the download page."), 12, TextSecondary);
        elsewhere.TextWrapping = TextWrapping.Wrap; elsewhere.LineHeight = 18; elsewhere.Margin = error.Margin = new Thickness(0, 0, 0, 6);
        var between = new Grid { MinHeight = 24 }; foreach (var part in new FrameworkElement[] { progress, error, elsewhere }) between.Children.Add(part);
        var notesTitle = TextLine("", 12.5, TextPrimary, FontWeights.SemiBold); notesTitle.Margin = new Thickness(0, 0, 0, 8);
        var notes = new StackPanel(); string? notesText = null;
        var words = new StackPanel { Margin = new Thickness(14, 10, 14, 12) }; words.Children.Add(notesTitle); words.Children.Add(notes);
        var notesBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 2, 2, 2), Child = new ScrollViewer { Content = words, MaxHeight = 168, Style = (Style)FindResource("SettingsScrollViewer"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        notesBox.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        root.Children.Add(header); root.Children.Add(between); root.Children.Add(notesBox);
        // The route sits by the download it changes.
        (Border Element, Action Refresh)? route = null;
        if (dialog && updates.CanInstall && updates.Routes is { } routes)
        {
            var (box, show) = RouteBox(updates, routes); var name = TextLine(RouteTitle, 13);
            var line = new Grid(); line.Children.Add(new HelpHeading(name, HelpIcon(RouteTitle, () => RouteHelp, 14)) { HorizontalAlignment = HorizontalAlignment.Left });
            box.HorizontalAlignment = HorizontalAlignment.Right; line.Children.Add(box);
            route = (new Border { Child = line, Margin = new Thickness(0, 14, 0, 0) }, show); root.Children.Add(route.Value.Element);
        }

        void Refresh()
        {
            var stage = updates.Stage; var release = updates.Release; bool skipped = updates.IsSkipped(release?.Version);
            title.Text = stage switch
            {
                AppUpdateStage.Checking => Loc.T("正在检查更新…", "Checking for updates…"), AppUpdateStage.Downloading => Loc.T($"正在下载 {release?.Version}", $"Downloading {release?.Version}"),
                AppUpdateStage.Ready => Loc.T("更新已准备就绪", "The update is ready"), AppUpdateStage.Installing => Loc.T("正在安装更新…", "Installing the update…"),
                _ when release is not null => Loc.T($"发现新版本 {release.Version}", $"Version {release.Version} is available"),
                _ when updates.LastChecked is not null && updates.Error is null && updates.NoticeVersion is null => Loc.T("已是最新版本", "BrimDeck is up to date"), _ => Loc.T("保持 BrimDeck 为最新版本", "Keep BrimDeck up to date")
            };
            var transfer = stage == AppUpdateStage.Downloading ? updates.Transfer : null;
            detail.Text = stage switch
            {
                AppUpdateStage.Checking => Loc.T("正在连接…", "Connecting…"),
                AppUpdateStage.Downloading => transfer is null ? Loc.T("正在连接…", "Connecting…") : TransferText.Rest(transfer),
                AppUpdateStage.Ready => Loc.T($"{updates.CurrentVersion} → {release?.Version} · 重启后生效，现有设置将保留。", $"{updates.CurrentVersion} → {release?.Version} · Takes effect after a restart. Your settings are kept."),
                AppUpdateStage.Installing => Loc.T("正在退出 BrimDeck，完成后将重新打开。", "BrimDeck is closing and will open again when the update is done."),
                _ when release is not null && skipped => Loc.T("已跳过此版本，不再提示；仍可手动下载。", "This version is skipped and will not be announced again. You can still download it."),
                _ when release is not null => Loc.T($"{updates.CurrentVersion} → {release.Version} · 约 {release.Size / 1048576d:0.#} MB", $"{updates.CurrentVersion} → {release.Version} · About {release.Size / 1048576d:0.#} MB"),
                _ when updates.LastChecked is { } time => Loc.T("上次检查：", "Last checked: ") + time.Here().ToString("MM-dd HH:mm"),
                _ => Loc.T("还没有检查过更新", "Not checked yet")
            };
            // The speed stands out before the rest of the line.
            if (transfer?.Speed is { } speed)
            {
                var fast = new Run(TransferText.Speed(speed)); fast.SetResourceReference(TextElement.ForegroundProperty, "SettingsTextPrimary");
                var rest = detail.Text; detail.Text = ""; detail.Inlines.Add(fast); detail.Inlines.Add(new Run(" · " + rest));
            }
            bool found = release is not null, waiting = stage is AppUpdateStage.Downloading or AppUpdateStage.Ready or AppUpdateStage.Installing;
            string wrong = updates.IsBusy ? "" : updates.Error ?? "";
            void Say(TextBlock line, string text) { if (line.Text != text) line.Text = text; line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
            Say(checkError, found ? "" : wrong); Say(error, found ? wrong : "");
            detail.Visibility = !found && wrong.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            elsewhere.Visibility = found && wrong.Length == 0 && !updates.CanInstall ? Visibility.Visible : Visibility.Collapsed;

            // Release notes laid out as in the What's new window (FillNotes), only as text: remote release content cannot run
            // HTML or scripts. Rebuilt only when the notes change, not on every download progress report.
            var text = release?.Notes.For(Loc.Language) ?? "";
            if (text != notesText) { notesText = text; FillNotes(notes, text); }
            notesTitle.Text = Loc.T($"{release?.Version} 的更新内容", $"What's new in {release?.Version}");
            notesBox.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = updates.Progress;
            progress.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            between.Visibility = found ? Visibility.Visible : Visibility.Collapsed;

            // While checking, the buttons of the state before stay where they were and wait.
            bool offered = found && stage is not (AppUpdateStage.Downloading or AppUpdateStage.Installing), here = stage == AppUpdateStage.Ready || updates.CanInstall;
            primary.Content = stage == AppUpdateStage.Ready ? Loc.T("安装并重启", "Install and restart") : Loc.T("下载更新", "Download update");
            AutomationProperties.SetName(primary, (string)primary.Content);
            primary.Visibility = offered && here ? Visibility.Visible : Visibility.Collapsed;
            page.Visibility = offered && !here ? Visibility.Visible : Visibility.Collapsed;
            // Checking is the main action until a release that is found hands that role to the download (CheckAgain).
            check.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
            cancel.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            skip.Visibility = found && !waiting && !skipped ? Visibility.Visible : Visibility.Collapsed;
            primary.IsEnabled = page.IsEnabled = check.IsEnabled = skip.IsEnabled = !updates.IsBusy;
            if (route is { } shown) { shown.Element.Visibility = RouteShown(updates) ? Visibility.Visible : Visibility.Collapsed; shown.Refresh(); }
        }
        Refresh(); return new UpdateView(root, Refresh);
    }

    // Beside the section's title while the row offers what was found.
    private FrameworkElement CheckAgain()
    {
        var updates = _app.Updates;
        var again = ActionButton(Loc.T("重新检查", "Check again"), () => { _ = updates.CheckAsync(true, _app.Lifetime.Token); }); again.FontSize = 12.5; again.Margin = new Thickness(0, 0, -11, 0);
        _live.Add(() =>
        {
            again.Visibility = updates.HasUpdate && updates.Stage is AppUpdateStage.Checking or AppUpdateStage.Available ? Visibility.Visible : Visibility.Collapsed;
            again.IsEnabled = !updates.IsBusy;
        });
        return again;
    }

    private static string RouteTitle => Loc.T("下载线路", "Download route");
    private static string RouteHelp => Loc.T("自动选择会同时请求 GitHub 和各镜像，使用最先传回首段数据的线路。\n下载过程中可以更换线路，已下载的部分会保留。",
        "Automatic tries GitHub and all mirrors at once and keeps the first to deliver the initial data.\nYou can change routes during the download and keep your progress.");
    private static string RouteAutomatic => Loc.T("自动选择", "Automatic");
    // The download route: chosen automatically, GitHub or one of its mirrors. There only while there is something to download by it.
    private RowSpec RouteRow() => new RowSpec("route", RouteTitle)
    {
        Value = Outside(() => _app.Updates.Route?.Id ?? "", id => _app.Updates.Route = _app.Updates.Routes?.Find(id), UpdateDefaults.Route),
        OptionText = id => _app.Updates.Routes?.Find(id as string ?? "")?.Name ?? RouteAutomatic,
        Control = _ =>
        {
            if (_app.Updates.Routes is not { } routes) return new(new Border(), () => { });
            var (box, show) = RouteBox(_app.Updates, routes); return new(box, show);
        }
    }.ShowIf(_ => RouteShown(_app.Updates), reason: Loc.T("有新版本可以下载时才能选择", "It can be chosen once there is a new version to download")).Words("下载慢", "加速", "镜像", "GitHub", "slow download", "mirror").Help(RouteHelp)
        .Message(() => UpdateNotSaved(file => file.Route != (_app.Updates.Route?.Id ?? "")));

    // The route's drop-down box. Its list tests how fast each route is while it is open; choosing one moves a running download there.
    private (FrameworkElement Element, Action Refresh) RouteBox(AppUpdates updates, DownloadRoutes routes)
    {
        var words = TextLine("", 12.5); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        var select = PickButton(RouteTitle, words, RouteBoxWidth); AutomationProperties.SetAutomationId(select, "download-route");
        // In the update dialog the window's colors can change under it.
        select.SetResourceReference(BackgroundProperty, "SettingsInput"); select.SetResourceReference(BorderBrushProperty, "SettingsInputBorder");

        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        RouteList? list = null;
        // Built each time it opens, so that the choice made last is the one marked.
        select.Click += (_, _) => { if (!menu.IsOpen) using (OwnFonts()) { list = RouteMenu(updates, routes, () => menu.IsOpen = false); menu.Child = list.Root; } };
        TogglePopup(select, menu);
        menu.Opened += (_, _) =>
        {
            select.CloseMenu = () => menu.IsOpen = false;
            _ = updates.MeasureRoutesAsync(false);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (menu.IsOpen) list?.Current.Focus(); });
        };
        // Closed with the keyboard, the box has the focus again.
        menu.Closed += (_, _) => { if (list?.Root.IsKeyboardFocusWithin == true) select.Focus(); select.CloseMenu = null; updates.StopMeasuring(); };
        void Shut() => menu.IsOpen = false;
        select.Unloaded += (_, _) => Shut();
        // The list keeps the colors it was built with.
        menu.Opened += (_, _) => PaletteChanged += Shut;
        menu.Closed += (_, _) => PaletteChanged -= Shut;

        void Refresh()
        {
            var transfer = updates.Transfer;
            words.Text = updates.Route is { } chosen ? chosen.Name
                : transfer is null ? RouteAutomatic
                : transfer.Testing ? Loc.T("自动选择（正在测速…）", "Automatic (testing speeds…)")
                : routes.Find(transfer.Route) is { } used ? Loc.T($"自动选择（{used.Name}）", $"Automatic ({used.Name})") : RouteAutomatic;
            if (menu.IsOpen) list?.Refresh();
        }
        // The download ended with the list open: the box is gone, and the tests with it.
        select.IsVisibleChanged += (_, _) => { if (!select.IsVisible) Shut(); };
        return (select, Refresh);
    }
    private const double RouteBoxWidth = 220;
    // Kept while a version that was found is checked again.
    private static bool RouteShown(AppUpdates updates) => updates.CanInstall && updates.Routes is not null && updates.HasUpdate && updates.Stage is AppUpdateStage.Checking or AppUpdateStage.Available or AppUpdateStage.Downloading;

    private sealed record RouteList(Border Root, Button Current, Action Refresh);
    private RouteList RouteMenu(AppUpdates updates, DownloadRoutes routes, Action close)
    {
        var speeds = new List<(DownloadRoute Route, TextBlock Text)>();
        var items = new StackPanel { Width = RouteBoxWidth - 12 };
        Button Add(DownloadRoute? route)
        {
            var name = route?.Name ?? RouteAutomatic;
            var item = MenuEntry(name, route is null ? "" : " ", true, updates.Route == route);
            if (route is not null) speeds.Add((route, ((InkCentredText)((DockPanel)item.Content).Children[0]).Text));
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) => { close(); updates.Route = route; };
            items.Children.Add(item);
            return item;
        }
        var current = Add(null);
        foreach (var route in routes.All)
            if (Add(route) is var item && updates.Route == route) current = item;
        items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.Divider), Margin = new Thickness(9, 4, 9, 4) });
        var again = MenuEntry(Loc.T("重新测速", "Test speeds again"), "", true, false);
        AutomationProperties.SetName(again, Loc.T("重新测速", "Test speeds again"));
        again.Click += (_, _) => { _ = updates.MeasureRoutesAsync(true); };
        items.Children.Add(again);
        items.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { close(); e.Handled = true; return; }
            if (e.Key is not (Key.Down or Key.Up)) return;
            var buttons = items.Children.OfType<Button>().ToList();
            int at = buttons.FindIndex(button => button.IsKeyboardFocused);
            buttons[at < 0 ? 0 : (at + (e.Key == Key.Down ? 1 : buttons.Count - 1)) % buttons.Count].Focus();
            e.Handled = true;
        };
        void Refresh()
        {
            foreach (var (route, text) in speeds)
            {
                // The route in use shows the speed of the download itself.
                var measured = routes.SpeedOf(route.Id);
                bool testing = routes.IsTesting(route.Id) || updates.Transfer is { Testing: true, Route: "" };
                double? speed = updates.Transfer is { } transfer && transfer.Route == route.Id ? transfer.Speed : measured?.BytesPerSecond;
                bool unreachable = !testing && speed is null && measured is { BytesPerSecond: null };
                text.Text = testing ? Loc.T("正在测速…", "Testing…") : unreachable ? Loc.T("无法连接", "Can’t connect") : speed is { } known ? TransferText.Speed(known) : "";
                text.Foreground = UI.Brush(unreachable ? _palette.Negative : TextTertiary);
            }
        }
        Refresh();
        return new RouteList(new Border { Child = items, Background = UI.Brush(_palette.Popup), BorderBrush = UI.Brush(_palette.Border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5) }, current, Refresh);
    }
}
