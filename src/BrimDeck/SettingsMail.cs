using System.IO;
using Path = System.Windows.Shapes.Path;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The mailboxes whose new mail comes as notices ("通知 › 邮箱"). Each one's line holds the service's icon, the address, which opens
// where it connects and who signs in, a line on its connection, and its island and receive switches. "添加邮箱" opens a window that
// recognizes the service from the address or offers the services to choose from, then says what to do on the service's website and
// takes the authorization code (or signs in to the Microsoft account). A mailbox is saved only once it has connected.
public sealed partial class SettingsWindow
{
    // The mailboxes whose lines are open, by id.
    private readonly HashSet<Guid> _mailOpen = [];
    // Each mailbox's line on the page, by its notices' key.
    private readonly Dictionary<string, Border> _mailLines = new(StringComparer.Ordinal);

    // The window that adds a mailbox or connects one again: its title row, which each step fills (back, icon, title), and its body.
    private sealed record MailDialogShell(Window Window, DockPanel Heading, StackPanel Body);

    private SectionSpec MailSection() => new()
    {
        Id = "mail", Title = Loc.T("邮箱", "Mailboxes"), Words = ["邮件", "Gmail", "Outlook", "QQ 邮箱", "网易邮箱", "iCloud", "验证码", "email", "mail"],
        Help = () => Loc.T("连接邮箱后，新邮件显示在通知页和岛上，邮件里的验证码可以直接复制。邮件客户端或网页邮箱已经发出 Windows 通知的，不需要再连接。",
            "Once a mailbox is connected, its new mail shows on the notices page and the island, and a verification code in it can be copied at once. Where a mail app or webmail already sends Windows notifications, no connection is needed."),
        Action = () => GuideLink("mail.md", Loc.T("邮箱使用说明", "How mailboxes work")),
        Rows =
        [
            ButtonRow("mails", Loc.T("已连接的邮箱", "Connected mailboxes"), new RowButton(Loc.T("添加邮箱", "Add mailbox"), () => ShowMailDialog(null))).Words("添加邮箱", "IMAP", "授权码", "add mailbox")
                .Help(Loc.T("只读取收件箱里新到的邮件，不改变已读状态，不发送也不删除邮件。授权码或登录凭据加密保存在本机，只发往邮箱服务商的服务器。",
                    "Only mail new to the inbox is read; nothing is marked read, sent or deleted. The authorization code or sign-in credential is stored encrypted on this PC and sent only to the mail provider's servers."))
                .Body(MailList, () => string.Join('|', S.MailAccounts.Select(account => $"{account.Id} {account.Address} {account.Provider} {account.Host} {account.UserName}"))),
            ChoiceRow("mailRich", Loc.T("邮件正文的显示方式", "Message format"), [(true, Loc.T("富文本", "Rich text")), (false, Loc.T("纯文本", "Plain text"))], s => s.MailPreferRichText, (s, v) => s.MailPreferRichText = v).Refresh(DeckRefresh.Notices).Words("首选显示方式", "HTML", "preferred format")
                .Help(Loc.T("在通知页右键单击正文，可以单独切换这封邮件的显示方式。", "Right-click a message's body on the notices page to change the format for that message.")),
            SwitchRow("mailImages", Loc.T("加载邮件中的图片", "Load images in mail"), s => s.MailLoadImages, (s, v) => s.MailLoadImages = v).Refresh(DeckRefresh.Notices).Words("加载邮件图片", "远程图片", "隐私", "remote images")
                .Help(Loc.T("用于以富文本显示的邮件，包括单独切换为富文本的邮件。关闭后用“[图片]”标出图片位置。", "For mail shown as rich text, a message switched to it on its own included. When off, “[Image]” marks each picture's place."))
                .Note(Loc.T("发件人可能通过远程图片得知你打开了邮件。", "Remote images may tell the sender that you opened the message."))
        ]
    };

    // What the search finds of the mailboxes: those connected, then every service without one.
    private IEnumerable<Findable> FindableMailboxes()
    {
        string place = Loc.T("邮箱", "Mailboxes"); string? unused = Features.IsOn(S, SettingsPage.Notices) ? null : OffWords(SettingsPage.Notices);
        foreach (var account in S.MailAccounts)
        {
            var provider = MailProviders.Find(account.Provider); string key = account.AppKey;
            yield return new(account.Address, SettingsPage.Notices, FoundKind.Thing, place, () => { Go(new(SettingsPage.Notices, "mail")); RevealMailbox(key); })
            { Id = key, Words = [provider.NameZh, provider.NameEn, .. provider.Domains], Icon = () => MailIcon(provider, 24), State = () => unused ?? provider.Name, More = 2 };
        }
        foreach (var provider in MailProviders.Listed.Where(provider => S.MailAccounts.All(account => account.Provider != provider.Id)))
            yield return new(provider.Name, SettingsPage.Notices, FoundKind.Thing, place, () => Go(new(SettingsPage.Notices, Row: "mails")))
            {
                Words = [provider.NameZh, provider.NameEn, .. provider.Domains], Icon = () => MailIcon(provider, 24), State = () => Loc.T("未连接", "Not connected") + (unused is null ? "" : Loc.T("，", ", ") + unused),
                Button = unused is not null ? null : (Loc.T("连接", "Connect"), () => { Go(new(SettingsPage.Notices, "mail")); Reach("mails", () => { RevealRow("mails"); ShowMailDialog(null, provider); }); })
            };
    }

    private FrameworkElement MailList()
    {
        _mailLines.Clear();
        if (S.MailAccounts.Count == 0)
        {
            var none = TextLine(Loc.T("还没有连接邮箱。支持 QQ、网易、Gmail、Outlook、iCloud 等邮箱，以及任何提供 IMAP 的公司或学校邮箱。",
                "No mailbox is connected yet. QQ, NetEase, Gmail, Outlook, iCloud and other mail services are supported, and any work or school mailbox that offers IMAP."), 12, TextSecondary);
            none.TextWrapping = TextWrapping.Wrap; none.LineHeight = 18; none.Margin = new Thickness(0, 0, 0, 3); return none;
        }
        var list = new StackPanel();
        foreach (var account in S.MailAccounts)
        {
            var line = new Border { Child = MailLine(account.Id, account.AppKey, account.Address, MailProviders.Find(account.Provider)), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, account == S.MailAccounts[^1] ? 0 : 1), Background = Brushes.Transparent };
            _mailLines[account.AppKey] = line; list.Children.Add(line);
        }
        return list;
    }

    // Brings a mailbox's line into view and marks it for a moment (a notice's menu leads here).
    internal void RevealMailbox(string key) => Reach("mails", () => ShowMailbox(key));
    private void ShowMailbox(string key)
    {
        RefreshRows();
        if (!_mailLines.TryGetValue(key, out var line)) return;
        _scroll.UpdateLayout(); StopScroll(); _pinned = "mail";
        _scroll.ScrollToVerticalOffset(Math.Max(0, line.TranslatePoint(new Point(), _content).Y + _content.Margin.Top - _scroll.ViewportHeight / 3));
        _pinnedAt = _scroll.VerticalOffset; FlashRow(line); Land(line);
    }

    // A stroked icon that takes its button's color, so that it follows the button's hover.
    private Path MailGlyph(string data, double width, double height, double thickness = 1.4)
    {
        var path = Stroke(data, width, height, TextSecondary); path.StrokeThickness = thickness;
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return path;
    }

    // A service's icon as the service gives it, in a square of that size; a mailbox with its own server has BrimDeck's envelope on a
    // plate of the inset's color.
    private FrameworkElement MailIcon(MailProvider provider, double size)
    {
        if (MailProviders.IconRef(provider).StartsWith("brand:", StringComparison.Ordinal))
        {
            var picture = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            ShowMailIcon(picture, provider);
            return picture;
        }
        var glyph = NoticeBadges.Glyph(NoticeGlyph.Mail, Math.Round(size * .62), (Color)ColorConverter.ConvertFromString(TextSecondary));
        glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
        var plate = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(Math.Round(size * .28)), Child = glyph };
        plate.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        return plate;
    }

    private static readonly Dictionary<string, ImageSource?> s_mailIcons = new(StringComparer.Ordinal);

    // The service's built-in icon (AppBrandIcons), decoded once, away from the UI thread.
    private static async void ShowMailIcon(Image picture, MailProvider provider)
    {
        if (!s_mailIcons.TryGetValue(provider.Id, out var image))
        {
            image = await Task.Run(() =>
            {
                try
                {
                    if (AppBrandIcons.Read(MailProviders.IconRef(provider)[6..]) is not { } bytes) return null;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = new MemoryStream(bytes); bitmap.EndInit();
                    bitmap.Freeze();
                    return (ImageSource)bitmap;
                }
                catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or ArgumentException) { return null; }
            });
            s_mailIcons[provider.Id] = image;
            Soft.Enter(picture, 0);
        }
        picture.Source = image;
    }

    // Which service a mailbox is with, as its row says it: the service's name, or a mailbox's own server by its host name.
    private static string MailService(MailProvider provider, MailAccount account)
        => provider.Id == MailProviders.Custom ? account.Host : provider.Name;

    // A mailbox named as the windows about it show it: icon, address, and a line under it.
    private FrameworkElement MailIdentity(MailProvider provider, string address, string line)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = MailIcon(provider, 32); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = TextLine(address, 13, TextPrimary, FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis; title.ToolTip = address;
        var under = TextLine(line, 11.5, TextSecondary); under.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(title); names.Children.Add(under);
        Grid.SetColumn(names, 1); grid.Children.Add(names);
        return grid;
    }

    // What a mailbox's row says of its connection, and the dot before it. Refused: the sign-in was refused (or there is no server),
    // so the line offers to enter the code again.
    private (NoteDot Dot, string Text, bool Refused) MailStateLine(MailAccount account)
    {
        if (!account.Enabled) return (NoteDot.Waiting, Loc.T("已关闭接收", "Receiving is off"), false);
        if (!S.NoticesEnabled) return (NoteDot.Waiting, Loc.T("未连接", "Not connected"), false);
        return _app.Mail?.Status(account.Id) switch
        {
            { State: MailState.Watching } => (NoteDot.Good, Loc.T("已连接", "Connected"), false),
            { State: MailState.Retrying } => (NoteDot.Caution, Loc.T("连接中断，稍后自动重连", "Connection lost; trying again shortly"), false),
            { State: MailState.Refused } => (NoteDot.Problem, Loc.T("登录被拒绝", "Sign-in refused"), true),
            null => (NoteDot.Problem, Loc.T("没有填写服务器地址", "No server given"), true),
            _ => (NoteDot.Waiting, Loc.T("正在连接…", "Connecting…"), false)
        };
    }

    // When the mailbox's last mail came, from the notices' record of their sources; null before any.
    private DateTimeOffset? MailLastSeen(MailAccount account)
        => _app.Notices?.Hub.KnownApps.FirstOrDefault(app => app.Key == account.AppKey)?.LastSeen;

    // One mailbox. Its state: the connection, then the service (or its own server) and when mail last came; when the sign-in was
    // refused, the links that enter the code again and try once more. Opened: the server, the sign-in name and "重新连接".
    private FrameworkElement MailLine(Guid id, string key, string address, MailProvider provider)
    {
        // The settings' copy, which the switches change.
        MailAccount? Now() => S.MailAccounts.FirstOrDefault(account => account.Id == id);
        void Again() => ShowMailDialog(Now());
        var icon = MailIcon(provider, 24); icon.Margin = new Thickness(0, 0, 11, 0); icon.VerticalAlignment = VerticalAlignment.Center;

        var arrow = Stroke("M 1,1 L 5,5 L 9,1", 10, 6, TextSecondary); arrow.Margin = new Thickness(7, 0, 0, 0); arrow.VerticalAlignment = VerticalAlignment.Center;
        var name = TextLine(address, 14); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var title = new DockPanel { LastChildFill = true }; DockPanel.SetDock(arrow, Dock.Right); title.Children.Add(arrow); title.Children.Add(Inked(name));
        var open = ActionButton("", () => { if (!_mailOpen.Remove(id)) _mailOpen.Add(id); RefreshRows(); }); Lined(open, title); open.Padding = new Thickness(6, 1, 6, 1); open.Margin = new Thickness(-7, 0, 0, 0); open.HorizontalAlignment = HorizontalAlignment.Left; open.ToolTip = address;
        AutomationProperties.SetName(open, address);

        var state = StateLine(() =>
        {
            if (Now() is not { } account) return (NoteDot.Waiting, "");
            var (dot, text, refused) = MailStateLine(account);
            if (refused) return (dot, text);
            return (dot, text + (MailService(provider, account) is { Length: > 0 } service ? " · " + service : "") + (MailLastSeen(account) is { } seen ? " · " + Loc.T("最近收到：", "Last mail: ") + NoticeText.Relative(seen, DateTimeOffset.UtcNow) : ""));
        });
        var again = TextLink(provider.SignIn == MailSignIn.Microsoft ? Loc.T("重新登录", "Sign in again") : Loc.T("重新填写", "Enter again"), Again, 12); var retry = TextLink(Loc.T("重试", "Retry"), () => _app.Mail?.Retry(id), 12);
        foreach (var link in new[] { again, retry }) { link.Margin = new Thickness(10, 0, 0, 0); AutomationProperties.SetName(link, AutomationProperties.GetName(link) + " " + address); }
        var under = new WrapPanel { Margin = new Thickness(0, 1, 0, 0) }; under.Children.Add(state); under.Children.Add(again); under.Children.Add(retry);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 14, 8) }; labels.Children.Add(open); labels.Children.Add(under);

        string source = MailProviders.SourceName(provider, address);
        var switches = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Labelled(string words, string help, Func<bool> get, Func<bool>? usable, Action<bool> set)
        {
            var toggle = TableSwitch(address + " · " + words, get, usable, set); toggle.HorizontalAlignment = HorizontalAlignment.Left; toggle.Margin = new Thickness(7, 0, 12, 0); toggle.ToolTip = help;
            switches.Children.Add(TextLine(words, 12, TextSecondary)); ((FrameworkElement)switches.Children[^1]).VerticalAlignment = VerticalAlignment.Center; switches.Children.Add(toggle);
        }
        Labelled(Loc.T("岛上提示", "On the island"), Loc.T("关闭后，新邮件只进入通知页，不在岛上提示。", "When off, new mail only goes to the notices page and does not show on the island."),
            () => NoticeSourceRules.OnIsland(S, key), () => Now()?.Enabled == true, on => ChangeRule(s => NoticeSourceRules.SetOnIsland(s, key, source, on)));
        Labelled(Loc.T("接收", "Receive"), Loc.T("关闭后断开这个邮箱，不再收取新邮件。凭据仍保存在本机，重新打开即可恢复。", "When off, the mailbox is disconnected and no new mail comes in. Its credential stays on this PC; turning it on again connects it."),
            () => Now()?.Enabled == true, null, on => Change(s => { if (s.MailAccounts.FirstOrDefault(account => account.Id == id) is { } saved) saved.Enabled = on; }, DeckRefresh.None));
        var cross = RemoveButton(address, () =>
        {
            if (Now() is not { } account) return;
            string secret = MailProviders.SecretName(provider);
            if (!Confirm(Loc.T("移除这个邮箱？", "Remove this mailbox?"),
                Loc.Joined(Loc.T($"同时删除保存在本机的 {secret}。邮箱里的邮件不受影响。", $"This also deletes its {secret.ToLowerInvariant()} saved on this PC. The mail in the mailbox is not touched.")),
                Loc.T("移除", "Remove"), subject: MailIdentity(provider, address, MailService(provider, account)))) return;
            Change(s => { s.MailAccounts.RemoveAll(one => one.Id == id); s.NoticeApps.RemoveAll(rule => rule.Key == key); });
            _mailOpen.Remove(id); RefreshRows();
        });
        cross.VerticalAlignment = VerticalAlignment.Center; cross.Margin = new Thickness(0, 0, -7, 0); switches.Children.Add(cross);

        var line = new DockPanel { MinHeight = 50 }; DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(switches, Dock.Right); line.Children.Add(icon); line.Children.Add(switches); line.Children.Add(labels);
        var details = MailDetails(Now()!, Again);
        var stack = new StackPanel(); stack.Children.Add(line); stack.Children.Add(details);
        _live.Add(() =>
        {
            var account = Now(); bool opened = _mailOpen.Contains(id), refused = account is not null && MailStateLine(account).Refused; var status = _app.Mail?.Status(id);
            details.Visibility = opened ? Visibility.Visible : Visibility.Collapsed; arrow.RenderTransformOrigin = new Point(.5, .5); arrow.RenderTransform = opened ? new ScaleTransform(1, -1) : Transform.Identity;
            AutomationProperties.SetItemStatus(open, opened ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
            again.Visibility = refused ? Visibility.Visible : Visibility.Collapsed; retry.Visibility = refused && status is not null ? Visibility.Visible : Visibility.Collapsed;
            // The server's own words, where it gave any, for whoever wants them.
            state.ToolTip = account?.Enabled == true && status is { Detail.Length: > 0 } ? status.Detail : null;
        });
        return stack;
    }

    // Where an opened mailbox connects and who signs in, with the button that connects it again, whatever its state.
    private FrameworkElement MailDetails(MailAccount account, Action connect)
    {
        var list = new Grid { VerticalAlignment = VerticalAlignment.Center };
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); list.ColumnDefinitions.Add(new ColumnDefinition());
        var endpoint = account.Endpoint();
        void Item(string label, string value)
        {
            int at = list.RowDefinitions.Count;
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = TextLine(label, 12.5, TextSecondary); name.Margin = new Thickness(0, at == 0 ? 0 : 5, 16, 0);
            var text = TextLine(value, 12.5, TextPrimary); text.Margin = new Thickness(0, at == 0 ? 0 : 5, 0, 0); text.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(name, at); Grid.SetRow(text, at); Grid.SetColumn(text, 1);
            list.Children.Add(name); list.Children.Add(text);
        }
        string host = endpoint?.Host ?? account.Host;
        Item(Loc.T("IMAP 服务器", "IMAP server"), host.Length > 0 ? Loc.T($"{host}，{MailProviders.Port} 端口", $"{host}, port {MailProviders.Port}") : Loc.T("未填写", "Not given"));
        Item(Loc.T("登录名", "Sign-in name"), endpoint?.UserName ?? account.Address);
        var again = ActionButton(Loc.T("重新连接…", "Connect again…"), connect);
        again.Style = (Style)FindResource("SettingsOutlineButton"); again.FontSize = 12.5; again.VerticalAlignment = VerticalAlignment.Center; again.Margin = new Thickness(16, 0, 0, 0);
        AutomationProperties.SetName(again, Loc.T("重新连接 ", "Connect again: ") + account.Address);
        var content = new DockPanel(); DockPanel.SetDock(again, Dock.Right); content.Children.Add(again); content.Children.Add(list);
        return new Border { Child = content, Padding = new Thickness(0, 2, 0, 12), Margin = new Thickness(35, 0, 0, 0) };
    }

    // A text input of the window that adds a mailbox: its font and colors, drawn on the frame around it (MailInputFrame).
    private void MailInput(Control input)
    {
        input.FontSize = 12.5; input.VerticalAlignment = VerticalAlignment.Center; input.VerticalContentAlignment = VerticalAlignment.Center;
        input.Padding = new Thickness(0); input.BorderThickness = new Thickness(0); input.Background = Brushes.Transparent;
        input.Foreground = UI.Brush(TextPrimary); input.FontFamily = SettingsFont(UiFontRole.Panel);
        if (input is TextBox box) { box.CaretBrush = UI.Brush(_palette.Accent); box.Style = (Style)FindResource("SettingsNumber"); box.TextAlignment = TextAlignment.Left; }
        if (input is PasswordBox password) password.CaretBrush = UI.Brush(_palette.Accent);
    }

    // The frame around a text input, holding the input with anything laid over it.
    private Border MailInputFrame(UIElement content)
    {
        var frame = new Border { Child = content, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 10, 0),
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
        FieldFocus(frame, content, () => UI.Brush(_palette.InputBorder));
        return frame;
    }

    // Gray words in an empty input, saying what to put there; shown is asked again whenever the input changes.
    private TextBlock MailPlaceholder(string text)
    {
        var words = TextLine(text, 12.5, TextTertiary);
        words.IsHitTestVisible = false; words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        return words;
    }

    // A field of the window that adds a mailbox: its caption above a framed input, with a note at the caption's right ("选填") and
    // words in the input while it is empty, where given.
    private FrameworkElement MailField(string caption, TextBox input, string? note = null, string? placeholder = null)
    {
        var label = new DockPanel { Margin = new Thickness(0, 14, 0, 6) };
        if (note is not null)
        {
            var aside = TextLine(note, 12, TextTertiary); DockPanel.SetDock(aside, Dock.Right); aside.Margin = new Thickness(12, 0, 0, 0);
            label.Children.Add(aside);
        }
        label.Children.Add(TextLine(caption, 12, TextSecondary));
        AutomationProperties.SetName(input, caption);
        if (placeholder is not null) AutomationProperties.SetHelpText(input, placeholder);
        var content = new Grid();
        content.Children.Add(input);
        if (placeholder is not null)
        {
            var words = MailPlaceholder(placeholder);
            void Follow() => words.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (_, _) => Follow(); Follow();
            content.Children.Insert(0, Inked(words));
        }
        MailInput(input);
        var field = new StackPanel(); field.Children.Add(label); field.Children.Add(MailInputFrame(content));
        return field;
    }

    // The code or password: hidden as typed, with a button that shows it. Read gives what was typed, either way.
    private sealed record MailSecretInput(FrameworkElement Field, Func<string> Read, Action Focus, Action<Action> Changed);

    private MailSecretInput MailSecretField(string caption, string? placeholder)
    {
        var hidden = new PasswordBox { MaxLength = 1024 };
        var plain = new TextBox { MaxLength = 1024, Visibility = Visibility.Collapsed };
        bool shown = false;
        string Read() => shown ? plain.Text : hidden.Password;
        var words = placeholder is null ? null : MailPlaceholder(placeholder);
        void Follow() { if (words is not null) words.Visibility = Read().Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
        // Lucide's eye and eye-off (ISC) on their 24 unit box, drawn at 16 DIP: the pupil is a circle at the box's centre.
        const string Eye = "M 2.062,12.348 A 1,1 0 0 1 2.062,11.652 A 10.75,10.75 0 0 1 21.938,11.652 A 1,1 0 0 1 21.938,12.348 A 10.75,10.75 0 0 1 2.062,12.348 Z " +
            "M 15,12 A 3,3 0 1 1 9,12 A 3,3 0 1 1 15,12 Z";
        const string Shut = "M 10.733,5.076 A 10.744,10.744 0 0 1 21.938,11.651 A 1,1 0 0 1 21.938,12.347 A 10.8,10.8 0 0 1 20.494,14.837 " +
            "M 14.084,14.158 A 3,3 0 0 1 9.842,9.916 " +
            "M 17.479,17.499 A 10.75,10.75 0 0 1 2.062,12.348 A 1,1 0 0 1 2.062,11.652 A 10.75,10.75 0 0 1 6.508,6.509 " +
            "M 2,2 L 22,22";
        var glyph = new Path { Data = Geometry.Parse(Eye), Width = 24, Height = 24, Stretch = Stretch.None, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        glyph.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var icon = new Viewbox { Width = 16, Height = 16, Stretch = Stretch.Uniform, Child = glyph, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        string Show() => Loc.Joined(Loc.T($"显示 {caption}", $"Show {caption.ToLowerInvariant()}"));
        string Hide() => Loc.Joined(Loc.T($"隐藏 {caption}", $"Hide {caption.ToLowerInvariant()}"));
        var eye = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 28, Height = 28, Margin = new Thickness(4, 0, -6, 0), Content = icon, ToolTip = Show() };
        AutomationProperties.SetName(eye, Show());
        eye.Click += (_, _) =>
        {
            shown = !shown;
            if (shown) { plain.Text = hidden.Password; plain.Visibility = Visibility.Visible; hidden.Visibility = Visibility.Collapsed; }
            else { hidden.Password = plain.Text; hidden.Visibility = Visibility.Visible; plain.Visibility = Visibility.Collapsed; }
            glyph.Data = Geometry.Parse(shown ? Shut : Eye);
            eye.ToolTip = shown ? Hide() : Show(); AutomationProperties.SetName(eye, (string)eye.ToolTip);
        };
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (words is not null) content.Children.Add(words);
        content.Children.Add(hidden); content.Children.Add(plain);
        Grid.SetColumn(eye, 1); content.Children.Add(eye);
        var frame = MailInputFrame(content);
        foreach (var input in new Control[] { hidden, plain })
        {
            MailInput(input);
            AutomationProperties.SetName(input, caption);
            if (placeholder is not null) AutomationProperties.SetHelpText(input, placeholder);
        }
        hidden.PasswordChanged += (_, _) => Follow(); plain.TextChanged += (_, _) => Follow();
        Follow();
        var label = TextLine(caption, 12, TextSecondary); label.Margin = new Thickness(0, 14, 0, 6);
        var field = new StackPanel(); field.Children.Add(label); field.Children.Add(frame);
        return new(field, Read, () => { if (shown) plain.Focus(); else hidden.Focus(); },
            changed => { hidden.PasswordChanged += (_, _) => changed(); plain.TextChanged += (_, _) => changed(); });
    }

    // The window that adds a mailbox, or connects a mailbox again (existing): first the address or the service, then the chosen
    // service's steps and fields. The mailbox is saved once the server has let it in. chosen: the service, where it is known already.
    private void ShowMailDialog(MailAccount? existing, MailProvider? chosen = null)
    {
        // The row holds the account as it was when built; the dialog works on the settings' current copy, so it shows the state now.
        if (existing is { } account) existing = S.MailAccounts.FirstOrDefault(a => a.Id == account.Id) ?? account;
        var heading = new DockPanel();
        var sync = SyncDialog(existing is null ? Loc.T("添加邮箱", "Add mailbox") : Loc.T("重新连接邮箱", "Connect the mailbox again"), 460, heading);
        var shell = new MailDialogShell(sync.Window, heading, sync.Body);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
        shell.Window.Closed += (_, _) => stop.Cancel();
        if (chosen is not null) ShowMailForm(shell, chosen, null, stop.Token, "", ""); else if (existing is null) ShowMailProviders(shell, stop.Token); else ShowMailForm(shell, MailProviders.Find(existing.Provider), existing, stop.Token);
        shell.Window.ShowModal();
        RefreshRows();
    }

    // The title row of a step: the back button (with back), the service's icon (with provider) and the title, which is also the window's.
    private void MailHeading(MailDialogShell shell, string title, MailProvider? provider = null, Action? back = null)
    {
        shell.Heading.Children.Clear();
        shell.Window.Title = title;
        // The back button mirrors the close button: the same 32 box, 10 from the window's edge, centred on the same line. The row
        // lies in the window's caption, so the button has to take its clicks from the caption (as the close button does).
        shell.Heading.Margin = new Thickness(back is null ? 24 : 10, 9, 56, 0);
        if (back is not null)
        {
            string label = Loc.T("返回选择服务", "Back to the services");
            var button = new Button { Style = (Style)FindResource("SettingsButton"), Width = 32, Height = 32, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, Content = MailGlyph("M 6,1.5 L 1.5,6 L 6,10.5 M 1.5,6 H 10.5", 12, 12), ToolTip = label,
                VerticalAlignment = VerticalAlignment.Center };
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => back();
            shell.Heading.Children.Add(button);
        }
        if (provider is not null)
        {
            var icon = MailIcon(provider, 28); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
            shell.Heading.Children.Add(icon);
        }
        var text = TextLine(title, 16, TextPrimary, FontWeights.SemiBold); text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis;
        shell.Heading.Children.Add(Inked(text));
    }

    // The first step: one box for the address, which recognizes the service from it, or for words that find a service in the list
    // under it; the mailbox with its own server stays below the list. typed: what the box held when the user came back to it.
    private void ShowMailProviders(MailDialogShell shell, CancellationToken stop, string typed = "")
    {
        MailHeading(shell, Loc.T("添加邮箱", "Add mailbox"));
        shell.Body.Children.Clear();
        var custom = MailProviders.Find(MailProviders.Custom);
        var pick = MailProviders.Choose(typed);
        var box = new TextBox { MaxLength = 254, Text = typed };
        var field = (StackPanel)MailField(Loc.T("邮箱地址", "Email address"), box, placeholder: Loc.T("输入邮箱地址，或搜索邮箱服务", "Enter your email address, or search for a service"));
        ((FrameworkElement)field.Children[0]).Margin = new Thickness(0, 0, 0, 6);
        shell.Body.Children.Add(field);
        var hint = TextLine("", 11.5, TextSecondary); hint.TextWrapping = TextWrapping.Wrap; hint.MinHeight = 17; hint.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
        shell.Body.Children.Add(hint);
        var listCaption = TextLine("", 11, TextSecondary); listCaption.Margin = new Thickness(0, 12, 0, 8);
        shell.Body.Children.Add(listCaption);
        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition()); tiles.ColumnDefinitions.Add(new ColumnDefinition());
        var list = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = tiles, Focusable = false, MaxHeight = 4 * 52 + 3 * 8,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        shell.Body.Children.Add(list);
        var other = MailTile(custom, () => Open(custom), wide: true); other.Margin = new Thickness(0, 10, 0, 0);
        void Follow() => other.Margin = new Thickness(0, list.Visibility == Visibility.Visible ? 10 : 12, 0, 0);
        shell.Body.Children.Add(other);

        string Address() => pick.Address ? box.Text.Trim() : "";
        void Open(MailProvider provider) => ShowMailForm(shell, provider, null, stop, Address(), box.Text);
        void Fill()
        {
            pick = MailProviders.Choose(box.Text);
            string filter = box.Text.Trim();
            tiles.Children.Clear(); tiles.RowDefinitions.Clear();
            for (int i = 0; i < pick.Shown.Count; i++)
            {
                var provider = pick.Shown[i];
                int column = i % 2, line = i / 2;
                if (column == 0) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var tile = MailTile(provider, () => Open(provider));
                tile.Margin = new Thickness(column == 0 ? 0 : 4, line == 0 ? 0 : 8, column == 0 ? 4 : 0, 0);
                if (pick.Match is { } match) MarkTile(tile, provider == match);
                Grid.SetRow(tile, line); Grid.SetColumn(tile, column); tiles.Children.Add(tile);
            }
            list.Visibility = listCaption.Visibility = pick.Shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (pick.Address && pick.Match is null) MarkTile(other, true); else ClearTile(other);
            Follow();
            hint.Inlines.Clear();
            if (pick.Address && pick.Match is { } found)
            {
                hint.Inlines.Add(new Run(Loc.T("识别为 ", "Recognized as ")));
                var name = new Run(found.Name) { FontWeight = FontWeights.SemiBold }; name.SetResourceReference(TextElement.ForegroundProperty, "SettingsTextPrimary");
                hint.Inlines.Add(name);
                hint.Inlines.Add(new Run(Loc.T("，按 Enter 继续。", ". Press Enter to continue.")));
            }
            else if (pick.Address)
                hint.Inlines.Add(new Run(Loc.T($"没有认出 {pick.Domain} 属于哪个服务。公司或学校邮箱请选“其他邮箱”，或在列表中选择它使用的服务。",
                    $"{pick.Domain} is not a listed service. For a work or school mailbox choose Other mailbox, or choose the service it uses from the list.")));
            else if (pick.Shown.Count == 0)
                hint.Inlines.Add(new Run(Loc.T("没有找到这个服务。提供 IMAP 的邮箱可以选“其他邮箱”连接。", "No service by that name. A mailbox that offers IMAP can be connected under Other mailbox.")));
            listCaption.Text = pick.Match is not null || filter.Length > 0 && !filter.Contains('@') ? Loc.T("邮箱服务", "Mail services") : Loc.T("或选择邮箱服务", "Or choose your mail service");
        }
        box.TextChanged += (_, _) => Fill();
        // Enter goes on with the service recognized from the address: the listed one, or the mailbox with its own server.
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (pick.Match is { } match) Open(match);
            else if (pick.Address) Open(custom);
            else return;
            e.Handled = true;
        };
        Fill();
        shell.Window.Dispatcher.BeginInvoke(() => { box.Focus(); box.CaretIndex = box.Text.Length; }, System.Windows.Threading.DispatcherPriority.Input);
    }

    // A service in the first step's list: its icon, its name and the endings of its addresses; wide, it takes the whole row and has an
    // arrow at its right (the mailbox with its own server).
    private Button MailTile(MailProvider provider, Action open, bool wide = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = MailIcon(provider, 28); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = TextLine(provider.Name, 13, TextPrimary); name.TextTrimming = TextTrimming.CharacterEllipsis;
        string domains = MailProviders.DomainNote(provider);
        var note = TextLine(domains, 11, TextTertiary); note.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(name); names.Children.Add(note);
        Grid.SetColumn(names, 1); grid.Children.Add(names);
        if (wide)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var arrow = Stroke("M 4.5,2.5 L 8,6 L 4.5,9.5", 12, 12, TextTertiary); arrow.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(arrow, 2); grid.Children.Add(arrow);
        }
        var tile = new Button { Style = (Style)FindResource("SettingsOutlineButton"), Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Padding = new Thickness(10, 0, 10, 0), MinHeight = 52 };
        AutomationProperties.SetName(tile, provider.Name); AutomationProperties.SetHelpText(tile, domains);
        tile.Click += (_, _) => open();
        return tile;
    }

    // A tile the address was recognized as (hit), or one of the others beside it.
    private static void MarkTile(Button tile, bool hit)
    {
        tile.Opacity = hit ? 1 : .45;
        if (!hit) { tile.ClearValue(Control.BackgroundProperty); tile.ClearValue(Control.BorderBrushProperty); return; }
        tile.SetResourceReference(Control.BackgroundProperty, "SettingsAccentTint");
        tile.SetResourceReference(Control.BorderBrushProperty, "SettingsAccent");
    }

    private static void ClearTile(Button tile)
    {
        tile.Opacity = 1;
        tile.ClearValue(Control.BackgroundProperty); tile.ClearValue(Control.BorderBrushProperty);
    }

    // The steps on the service's website, in an inset block: what they lead to, the numbered steps and the button that opens the site.
    private FrameworkElement MailSteps(MailProvider provider)
    {
        var panel = new StackPanel();
        var heading = TextLine(MailProviders.StepsHeading(provider), 12, TextPrimary, FontWeights.SemiBold); heading.TextWrapping = TextWrapping.Wrap; heading.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(heading);
        panel.Children.Add(SyncSteps(MailProviders.Steps(provider)));
        if (provider.CodePage.Length > 0)
        {
            string host = new Uri(provider.CodePage).Host;
            var open = ActionButton(Loc.T($"打开 {host} ↗", $"Open {host} ↗"), () => UI.OpenUrl(provider.CodePage));
            open.Style = (Style)FindResource("SettingsOutlineButton"); open.HorizontalAlignment = HorizontalAlignment.Left; open.Margin = new Thickness(0, 10, 0, 0);
            open.ToolTip = provider.CodePage; AutomationProperties.SetName(open, Loc.T($"打开 {host}", $"Open {host}"));
            panel.Children.Add(open);
        }
        var block = new Border { Child = panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12) };
        block.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        return block;
    }

    // The line beside the window's buttons: nothing, progress (with a turning ring) or an error (with its mark). The rendering of
    // this window for checking finds it by its automation id and sets it through its Tag (text, error, busy).
    private FrameworkElement MailFormStatus(out Action<string, bool, bool> say)
    {
        var ring = new Grid { Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        var track = new Ellipse { StrokeThickness = 1.5 }; track.SetResourceReference(Shape.StrokeProperty, "SettingsBorder");
        var arc = new Path { Data = Geometry.Parse("M 6,0.75 A 5.25,5.25 0 0 1 11.25,6"), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        arc.SetResourceReference(Shape.StrokeProperty, "SettingsAccent");
        ring.Children.Add(track); ring.Children.Add(arc);
        var turn = new RotateTransform(0, 6, 6); ring.RenderTransform = turn;
        var mark = Stroke("M 7,1.4 A 5.6,5.6 0 1 1 6.99,1.4 M 7,4 V 7.6 M 7,9.8 V 9.9", 14, 14, TextSecondary);
        mark.StrokeThickness = 1.3; mark.SetResourceReference(Shape.StrokeProperty, "SettingsError");
        mark.Margin = new Thickness(0, 1, 8, 0); mark.VerticalAlignment = VerticalAlignment.Top; mark.Visibility = Visibility.Collapsed;
        var text = TextLine("", 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap; text.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(ring, Dock.Left); DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(ring); line.Children.Add(mark); line.Children.Add(text);
        say = (words, error, busy) =>
        {
            text.Text = words; text.ToolTip = null;
            text.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsError" : "SettingsTextSecondary");
            text.VerticalAlignment = error ? VerticalAlignment.Top : VerticalAlignment.Center;
            mark.Visibility = error && words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ring.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (busy && Soft.Enabled) turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(.8)) { RepeatBehavior = RepeatBehavior.Forever });
            else turn.BeginAnimation(RotateTransform.AngleProperty, null);
        };
        AutomationProperties.SetAutomationId(line, "mail-status");
        return line;
    }

    // The second step, and the window that connects a mailbox again (existing): the title with the service's icon (and the back
    // button when adding), the mailbox when connecting again, the steps on the service's website, the fields, the status beside the
    // button, and a line on where the credential is kept. address: an address typed in the first step; typed: that step's text.
    private void ShowMailForm(MailDialogShell shell, MailProvider provider, MailAccount? existing, CancellationToken stop, string address = "", string typed = "")
    {
        shell.Body.Children.Clear();
        bool microsoft = provider.SignIn == MailSignIn.Microsoft, custom = provider.Id == MailProviders.Custom;
        var addressBox = new TextBox { MaxLength = 254, Text = existing?.Address ?? address };
        // The connection being tried, if any: Cancel ends it, and so does going back, so that it cannot save the mailbox and close
        // the window once the user has left this step.
        CancellationTokenSource? attempt = null;
        if (existing is null)
            MailHeading(shell, Loc.Joined(Loc.T($"连接 {provider.Name}", $"Connect {provider.Name}")), provider, () => { attempt?.Cancel(); ShowMailProviders(shell, stop, addressBox.Text.Length > 0 ? addressBox.Text : typed); });
        else
        {
            MailHeading(shell, Loc.T("重新连接邮箱", "Connect the mailbox again"));
            var mailbox = MailIdentity(provider, existing.Address, MailService(provider, existing) + " · " + MailStateLine(existing).Text);
            mailbox.Margin = new Thickness(0, 0, 0, 14);
            shell.Body.Children.Add(mailbox);
        }
        shell.Body.Children.Add(MailSteps(provider));
        // A Microsoft mailbox is the account signed in to on Microsoft's page, so there is no address to type; connected again, the
        // address is the mailbox's and is not changed.
        if (!microsoft && existing is null) shell.Body.Children.Add(MailField(Loc.T("邮箱地址", "Email address"), addressBox));
        else if (microsoft && existing is not null)
        {
            var mailbox = TextLine(Loc.T($"请在浏览器中登录 {existing.Address}。", $"Sign in to {existing.Address} in the browser."), 12.5, TextSecondary);
            mailbox.TextWrapping = TextWrapping.Wrap; mailbox.Margin = new Thickness(0, 14, 0, 0);
            shell.Body.Children.Add(mailbox);
        }
        var host = new TextBox { MaxLength = 253, Text = existing?.Host ?? "" };
        if (custom) shell.Body.Children.Add(MailField(Loc.T("IMAP 服务器", "IMAP server"), host, Loc.T("只填主机名", "Host name only")));
        // A mailbox with its own server may sign in with a name that is not the address (a company's employee ID); empty uses the address.
        var user = new TextBox { MaxLength = 254, Text = existing?.UserName ?? "" };
        if (custom) shell.Body.Children.Add(MailField(Loc.T("用户名", "User name"), user, Loc.T("选填", "Optional"), Loc.T("不填时使用邮箱地址", "The email address when empty")));
        string secretName = MailProviders.SecretName(provider);
        var code = MailSecretField(secretName, existing is null ? null : Loc.Joined(Loc.T($"填写新的 {secretName}", $"Enter the new {secretName.ToLowerInvariant()}")));
        if (!microsoft) shell.Body.Children.Add(code.Field);

        var status = MailFormStatus(out var showStatus);
        var cancel = ActionButton(Loc.T("取消", "Cancel"), () => { });
        cancel.Style = (Style)FindResource("SettingsOutlineButton"); cancel.MinWidth = 72; cancel.Padding = new Thickness(14, 6, 14, 6); cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.Visibility = Visibility.Collapsed;
        var connect = ActionButton(microsoft ? Loc.T("在浏览器中登录", "Sign in in the browser") : Loc.T("连接", "Connect"), () => { }, true);
        connect.MinWidth = 84; connect.Padding = new Thickness(14, 6, 14, 6); connect.IsDefault = true;
        var foot = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition()); foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.Children.Add(status);
        foreach (var (button, column) in new[] { (cancel, 1), (connect, 2) }) { button.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(button, column); foot.Children.Add(button); }
        shell.Body.Children.Add(foot);

        var privacy = TextLine("", 11.5, TextTertiary); privacy.TextWrapping = TextWrapping.Wrap;
        var lockMark = Stroke("M 3.6,5.4 H 8.4 A 1.2,1.2 0 0 1 9.6,6.6 V 9.2 A 1.2,1.2 0 0 1 8.4,10.4 H 3.6 A 1.2,1.2 0 0 1 2.4,9.2 V 6.6 A 1.2,1.2 0 0 1 3.6,5.4 Z M 4,5.4 V 4 A 2,2 0 0 1 8,4 V 5.4", 12, 12, TextTertiary);
        lockMark.StrokeThickness = 1.2; lockMark.VerticalAlignment = VerticalAlignment.Top; lockMark.Margin = new Thickness(0, 2, 6, 0);
        var privacyLine = new DockPanel(); DockPanel.SetDock(lockMark, Dock.Left); privacyLine.Children.Add(lockMark); privacyLine.Children.Add(privacy);
        shell.Body.Children.Add(new Border { Child = privacyLine, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 16, 0, 0) });
        // Where the code goes: the server of the address as typed (NetEase and Sina have one per domain; NetEase's business mail
        // has two that are both tried), or the one the user gives.
        void Privacy()
        {
            const string zhRead = "只读取新到的邮件，不改变已读状态。", enRead = " Only new mail is read, and nothing is marked as read.";
            if (microsoft) { privacy.Text = Loc.T("只保存 Microsoft 给出的登录凭据，不保存账户密码。" + zhRead, "Only the sign-in credential Microsoft gives is saved, never the account password." + enRead); return; }
            string server = string.Join(Loc.T(" 或 ", " or "), MailProviders.HostsFor(provider, addressBox.Text));
            privacy.Text = custom
                ? Loc.Joined(Loc.T($"{secretName}加密保存在本机，只发往你填写的服务器。" + zhRead, $"The {secretName.ToLowerInvariant()} is stored encrypted on this PC and sent only to the server you enter." + enRead))
                : Loc.T($"{secretName}加密保存在本机，只发往 {server}。" + zhRead, $"The {secretName.ToLowerInvariant()} is stored encrypted on this PC and sent only to {server}." + enRead);
        }
        Privacy();

        bool busy = false;
        cancel.Click += (_, _) => attempt?.Cancel();
        void Say(string text, bool error = false) { showStatus(text, error, false); status.ToolTip = null; cancel.Visibility = Visibility.Collapsed; }
        void Wait(string text) { showStatus(text, false, true); status.ToolTip = null; cancel.Visibility = Visibility.Visible; }
        // The rendering for checking shows the waiting with its button too.
        status.Tag = (Action<string, bool, bool>)((text, error, waiting) => { if (waiting) { Wait(text); connect.IsEnabled = false; } else Say(text, error); });
        void Ready() => connect.IsEnabled = !busy && (microsoft || addressBox.Text.Trim().Length > 0 && code.Read().Length > 0 && (!custom || host.Text.Trim().Length > 0));
        addressBox.TextChanged += (_, _) => { Ready(); Privacy(); }; host.TextChanged += (_, _) => Ready(); code.Changed(Ready);
        Ready();
        if (!microsoft) shell.Window.Dispatcher.BeginInvoke(() => { if (existing is null && addressBox.Text.Length == 0) addressBox.Focus(); else code.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);

        connect.Click += async (_, _) =>
        {
            if (busy) return;
            bool Added(string mail) => existing is null && S.MailAccounts.Any(a => string.Equals(a.Address, mail, StringComparison.OrdinalIgnoreCase));
            // Connected again, a service with several servers starts with the one that let the mailbox in before.
            var draft = new MailAccount { Id = existing?.Id ?? Guid.NewGuid(), Provider = provider.Id, Address = addressBox.Text.Trim(), Enabled = true, Secret = Guid.NewGuid(),
                Host = custom ? "" : existing?.Host ?? "" };
            if (!microsoft)
            {
                if (MailProviders.Domain(draft.Address) is null) { Say(Loc.T("请填写完整的邮箱地址，例如 name@example.com。", "Enter the whole address, such as name@example.com."), true); return; }
                if (MailProviders.ForAddress(draft.Address) is { SignIn: MailSignIn.Microsoft })
                { Say(Loc.T("Outlook、Hotmail 邮箱需要登录 Microsoft 账户，请返回选择 Outlook。", "Outlook and Hotmail mailboxes need the Microsoft sign-in. Go back and choose Outlook."), true); return; }
                if (Added(draft.Address)) { Say(Loc.T("这个邮箱已经添加。", "This mailbox is already added."), true); return; }
            }
            if (custom)
            {
                if (MailProviders.Host(host.Text) is not { } server) { Say(Loc.T("服务器地址只填主机名，例如 imap.example.com。", "Enter the server's host name only, such as imap.example.com."), true); return; }
                draft.Host = server;
                draft.UserName = user.Text.Trim();
            }
            busy = true; connect.IsEnabled = false;
            using var trying = CancellationTokenSource.CreateLinkedTokenSource(stop);
            attempt = trying;
            var token = trying.Token;
            try
            {
                string saved;
                (bool Refused, string Detail)? failed;
                if (microsoft)
                {
                    Wait(Loc.T("等待在浏览器中登录…", "Waiting for the sign-in in the browser…"));
                    var tokens = await _app.Mail.SignInMicrosoftAsync(existing?.Address, url => { try { UI.OpenUrl(url); return true; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } }, token);
                    if (tokens is null) { Say(Loc.T("登录没有完成，请重试。", "The sign-in was not completed. Try again."), true); return; }
                    if (tokens.Address is not { } signedIn)
                    { Say(Loc.T("没有读到这个账户的邮箱地址。请登录一个有 Outlook 邮箱的账户。", "This account's email address could not be read. Sign in to an account that has an Outlook mailbox."), true); return; }
                    if (existing is not null && !string.Equals(signedIn, existing.Address, StringComparison.OrdinalIgnoreCase))
                    { Say(Loc.T($"登录的是 {signedIn}，请改为登录 {existing.Address}。", $"You signed in to {signedIn}. Sign in to {existing.Address} instead."), true); return; }
                    if (Added(signedIn)) { Say(Loc.T($"{signedIn} 已经添加。", $"{signedIn} is already added."), true); return; }
                    draft.Address = signedIn;
                    Wait(Loc.T($"正在连接 {draft.Endpoint()!.Host}…", $"Connecting to {draft.Endpoint()!.Host}…"));
                    saved = tokens.Refresh;
                    failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(null, tokens.Access), token);
                }
                else
                {
                    Wait(Loc.T($"正在连接 {draft.Endpoint()!.Host}…", $"Connecting to {draft.Endpoint()!.Host}…"));
                    saved = code.Read().Trim();
                    failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                    // Apple and Yandex name the part before "@" as the sign-in name; the whole address is the one to try next.
                    if (failed is { Refused: true } && provider.LocalUser)
                    {
                        draft.UserName = draft.Address;
                        failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                    }
                    // A service with several servers: a mailbox on another one is refused by this one, so the others are tried.
                    // When none lets it in, the first one's answer is the one shown.
                    if (failed is { Refused: true } first && MailProviders.HostsFor(provider, draft.Address) is { Count: > 1 } hosts)
                    {
                        string tried = draft.Endpoint()!.Host;
                        foreach (string other in hosts.Where(other => other != tried))
                        {
                            draft.Host = other;
                            Wait(Loc.T($"正在连接 {other}…", $"Connecting to {other}…"));
                            failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                            if (failed is null) break;
                        }
                        if (failed is not null) { failed = first; draft.Host = tried; }
                    }
                }
                if (token.IsCancellationRequested) { if (!stop.IsCancellationRequested) Say(""); return; }
                if (failed is { } problem)
                {
                    Say(problem.Refused
                        ? microsoft ? Loc.T("登录被拒绝。请确认已按第 1 步打开 IMAP；工作或学校账户请联系单位管理员。", "The mail server refused the sign-in. Make sure IMAP is on (step 1). For a work or school account, ask its administrator.")
                            : Loc.Joined(Loc.T($"登录被拒绝。请确认 {secretName} 正确，并且已开启 IMAP 服务。", $"The mail server refused the sign-in. Check the {secretName.ToLowerInvariant()} and that IMAP is turned on."))
                        : Loc.T($"无法连接 {draft.Endpoint()!.Host}，请检查网络{(custom ? "和服务器地址" : "")}。",
                            $"Cannot reach {draft.Endpoint()!.Host}. Check the network{(custom ? " and the server name" : "")}."), true);
                    status.ToolTip = problem.Detail.Length > 0 ? problem.Detail : null;
                    return;
                }
                // The mailbox is added only once what signs it in is on the disk. The writing itself is not cancelled: when the step was left
                // meanwhile, a new mailbox is not added and its code is deleted again; one connected again keeps the code that has just worked.
                showStatus(Loc.T("正在保存…", "Saving…"), false, true); cancel.Visibility = Visibility.Collapsed;
                bool added;
                try
                {
                    added = await _app.Saves.Turn(async () =>
                    {
                        await Task.Run(() => _app.Secrets.Write(draft.Id, saved));
                        if (existing is null && token.IsCancellationRequested) { _ = _app.Saves.DropKeys([draft.Id]); return false; }
                        // A mailbox connected again keeps its place and its switch.
                        Change(s =>
                        {
                            int at = s.MailAccounts.FindIndex(a => a.Id == draft.Id);
                            if (at < 0) s.MailAccounts.Add(draft); else { draft.Enabled = s.MailAccounts[at].Enabled; s.MailAccounts[at] = draft; }
                        });
                        return true;
                    });
                }
                catch (Exception ex) when (SaveQueue.IsFault(ex))
                { Say(Loc.T("无法保存到本机，请检查本机设置目录后重试。", "It could not be saved on this PC. Check the local settings folder and try again."), true); return; }
                if (!added) { if (!stop.IsCancellationRequested) Say(""); return; }
                shell.Window.Close();
                Toast(Loc.T($"已连接 {draft.Address}", $"{draft.Address} connected"));
            }
            // Cancelled by the button: the window stays, with nothing to say; closed, there is nothing left to show.
            catch (OperationCanceledException) { if (!stop.IsCancellationRequested) Say(""); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException or MailSecretException or System.Net.Sockets.SocketException)
            { Say(Loc.T("登录没有完成，请检查网络后重试。", "The sign-in was not completed. Check the network and try again."), true); }
            finally { attempt = null; busy = false; if (shell.Window.IsLoaded) Ready(); }
        };
    }
}
