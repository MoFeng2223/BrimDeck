using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// QWeather on the weather page: the state of its key at the right of its row, and the window that takes the API host and key.
public sealed partial class SettingsWindow
{
    private (FrameworkElement, Action?) QWeatherState()
    {
        var dot = new Ellipse { Width = 7, Height = 7 }; var words = TextLine("", 12, TextSecondary);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new MarkedLine(dot, words, 6) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        var open = ActionButton(Loc.T("设置…", "Set up…"), ShowHeFengDialog); open.Style = (Style)FindResource("SettingsOutlineButton"); open.FontSize = 12.5; open.MinHeight = 30; open.Padding = new Thickness(13, 0, 13, 0);
        AutomationProperties.SetName(open, WeatherSources.Name(HeFengSource.Id) + " · " + Loc.T("设置", "Set up")); line.Children.Add(open);
        return (line, () => (words.Text, dot.Fill) = !QWeatherReady ? (Loc.T("未设置", "Not set up"), UI.Brush(TextTertiary)) : _qweatherKey is null ? ("", Brushes.Transparent) : HeFengMonitor.Current.State switch
        {
            HeFengState.Connected => (Loc.T("连接正常", "Connected"), UI.Brush(_palette.Positive)),
            HeFengState.Failed => (Loc.T("连接失败", "Connection failed"), UI.Brush(_palette.Negative)),
            _ => (Loc.T("已设置", "Set up"), UI.Brush(TextTertiary))
        });
    }

    // The window for QWeather's API host and key, with the test of the connection.
    private void ShowHeFengDialog()
    {
        var shell = SyncDialog(WeatherSources.Name(HeFengSource.Id), 460);
        var closed = FillHeFeng(shell.Body, shell.Window.Close, shell.Window);
        shell.Window.Closed += (_, _) => closed();
        shell.Window.ShowModal();
    }

    // The window's body; what it returns runs as the window closes.
    private Action FillHeFeng(StackPanel body, Action close, Window? window = null)
    {
        // The steps in the console, by the names QWeather's own documents give its pages.
        string[] steps = Loc.IsEnglish
            ? ["Sign in to the QWeather console (console.qweather.com). Under Project Management, open a project (create one if there is none), choose Create credential in its credentials, pick API KEY as the authentication method and create it. Copy the API key it shows.",
               "On the console's Settings page, copy your API host. It looks like h2a9cf3mhs.xy.qweatherapi.com.",
               "Paste both below. They are saved when this window closes; the key is stored encrypted on this PC."]
            : ["登录和风天气控制台（console.qweather.com），在“项目管理”中打开一个项目（没有时先创建），在凭据设置区域单击“创建凭据”，身份认证方式选“API KEY”后创建，复制显示的 API KEY。",
               "在控制台的“设置”页复制 API Host，形如 h2a9cf3mhs.xy.qweatherapi.com。",
               "把两项粘贴到下面。关闭窗口时保存，密钥加密保存在本机。"];
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        for (int i = 0; i < steps.Length; i++)
        {
            var step = new Grid { Margin = new Thickness(0, i > 0 ? 6 : 0, 0, 0) };
            step.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            step.ColumnDefinitions.Add(new ColumnDefinition());
            step.Children.Add(TextLine((i + 1) + ".", 12, TextSecondary));
            var words = TextLine(steps[i], 12, TextSecondary); words.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(words, 1); step.Children.Add(words);
            list.Children.Add(step);
        }
        body.Children.Add(list);
        FrameworkElement Field(string label, Control input)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var caption = TextLine(label, 12, TextSecondary); caption.Margin = new Thickness(0, 0, 0, 6);
            cell.Children.Add(caption); cell.Children.Add(input);
            return cell;
        }
        var host = new TextBox { Style = (Style)FindResource("SettingsField"), Text = S.Weather.HeFengHost };
        body.Children.Add(Field("API Host", host));
        var key = new PasswordBox { Style = (Style)FindResource("SettingsPassword"), MaxLength = 4096 };
        // The key is read and written off the window's thread; until it is read the field waits.
        string? saved = null; bool unreadable = false;
        key.IsEnabled = false;
        // Saved once, when the window closes or before a test, and only what changed; the panels read again then.
        // One save at a time, so the window closing during a test's save waits for it. False when the key could not be written.
        var saving = Task.FromResult(true);
        Task<bool> Save() => saving = SaveAfter(saving);
        // The key file alone, off the window's thread.
        async Task<bool> WriteKey(string typed) { await Task.Run(() => WeatherSecrets.Write(typed)); return true; }
        async Task<bool> SaveAfter(Task before)
        {
            await before;
            bool changed = false, written = true; string typed = key.Password;
            if (host.Text.Trim() != S.Weather.HeFengHost) { S.Weather.HeFengHost = host.Text.Trim(); changed = true; }
            if (saved is not null && typed != saved)
            {
                try { await WriteKey(typed); saved = typed; _qweatherKey = typed.Trim().Length > 0; changed = true; }
                catch
                {
                    written = false;
                    string failed = Loc.T("密钥保存失败。请检查写入权限后重试。", "The key could not be saved. Check the write permissions and try again.");
                    MessageBox.Show(window is { IsVisible: true } ? window : this, failed);
                }
            }
            if (!changed) return written;
            _app.QueueSave(); HeFengMonitor.Invalidate();
            foreach (var deck in _app.Decks) deck.WeatherSelectionChanged();
            return written;
        }
        body.Children.Add(Field("API Key", key));
        var lost = TextLine(Loc.T("无法读取已保存的密钥。请检查密钥文件后重新打开设置。", "The saved key cannot be read. Check the key file, then open the settings again."), 11, TextSecondary);
        lost.TextWrapping = TextWrapping.Wrap; lost.Margin = new Thickness(0, -6, 0, 10); lost.Visibility = Visibility.Collapsed; body.Children.Add(lost);
        var result = TextLine("", 12, TextSecondary); result.TextWrapping = TextWrapping.Wrap; result.MinHeight = 18; AutomationProperties.SetLiveSetting(result, AutomationLiveSetting.Polite);
        body.Children.Add(result);
        var test = ActionButton(Loc.T("测试连接", "Test connection"), () => { }); test.Style = (Style)FindResource("SettingsOutlineButton");
        bool testing = false;
        void Ready() => test.IsEnabled = !testing && host.Text.Trim().Length > 0 && (key.Password.Trim().Length > 0 || unreadable);
        // What a test said is about the words as they were.
        void Edited() { result.Text = ""; Ready(); }
        host.TextChanged += (_, _) => Edited(); key.PasswordChanged += (_, _) => Edited(); Ready();
        async Task ReadKey()
        {
            try { string read = await Task.Run(() => WeatherSecrets.Key); key.Password = read; saved = read; key.IsEnabled = true; }
            catch { unreadable = true; lost.Visibility = Visibility.Visible; Ready(); }
        }
        _ = ReadKey();
        test.Click += async (_, _) =>
        {
            // The words as they are now are saved and tested. A key that could not be saved is not: the box over the window has said so.
            string asked = host.Text + "\n" + key.Password, typed = key.Password; var weather = S.Weather.Copy(); weather.HeFengHost = host.Text.Trim();
            testing = true; Ready(); result.Text = Loc.T("正在测试…", "Testing…"); result.Foreground = UI.Brush(TextSecondary);
            if (!await Save()) { testing = false; Edited(); return; }
            HeFengCheck check;
            // A saved key that could not be read when the window opened is tried once more.
            try { check = await Task.Run(() => HeFengSource.ProbeAsync(weather, unreadable ? WeatherSecrets.Key : typed, _app.Lifetime.Token)); }
            catch { check = new(HeFengState.Failed, Loc.T("无法完成测试", "The test could not complete"), default); }
            testing = false; Ready();
            if (asked != host.Text + "\n" + key.Password) return;
            (result.Text, result.Foreground) = check.State == HeFengState.Connected
                ? (Loc.T("连接正常", "Connected"), UI.Brush(_palette.Positive))
                : (check.Detail, UI.Brush(check.State == HeFengState.Failed ? _palette.Negative : TextSecondary));
        };
        var done = ActionButton(Loc.T("完成", "Done"), close, true); done.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(test); buttons.Children.Add(done); body.Children.Add(buttons);
        async Task Closed()
        {
            await Save();
            // QWeather without its key reads nothing. A key that cannot be read may still be there, and the choice stays.
            if (!unreadable && S.Weather.Source == HeFengSource.Id && !QWeatherReady)
            {
                Change(s => s.Weather.Source = WeatherSettings.AutoSource, DeckRefresh.None);
                foreach (var deck in _app.Decks) deck.WeatherSelectionChanged();
                Toast(Loc.T("密钥不完整，来源已改回“自动”", "The key is incomplete, so the source is Automatic again"));
            }
            else RefreshRows();
        }
        return () => _ = Closed();
    }
}
