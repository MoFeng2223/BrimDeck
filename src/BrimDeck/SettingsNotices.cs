using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// Parts of the notices' settings that the notices page and the coding agents' page share: a look's motion, glow, color and sound
// as controls of a form, importing a sound, a source's icon and a switch in a table's column.
public sealed partial class SettingsWindow
{
    // The list of a look's sounds, for the coding agents' moments; label names it for screen readers. An imported file added to the
    // folder meanwhile shows when the list opens.
    private ComboBox SoundCombo(NoticeLevel level, NoticeStyle style, Action<Action<NoticeStyle>> edit, string label, double width = 200)
    {
        if (_app.Notices is not { } center) return new ComboBox { Width = width, Style = (Style)FindResource("SettingsCombo"), IsEnabled = false };
        var kind = NoticeSounds.KindOf(level) ?? NoticeSoundKind.Short;
        string chosen = NoticeSounds.Of(style.Sound, level);
        var choices = new List<(string Sound, string Label)>();
        var combo = new ComboBox { Width = width, Style = (Style)FindResource("SettingsCombo") };
        AutomationProperties.SetName(combo, label);
        bool filling = false; int picks = 0;
        int Shown() => Math.Max(0, choices.FindIndex(choice => string.Equals(choice.Sound, chosen, StringComparison.OrdinalIgnoreCase)));
        void Show() { filling = true; combo.SelectedIndex = Shown(); filling = false; }
        void Fill()
        {
            var next = SoundChoices(kind, chosen);
            if (next.SequenceEqual(choices)) return;
            choices.Clear(); choices.AddRange(next);
            var labels = choices.Select(choice => choice.Label).ToList();
            labels.Add(Loc.T("导入文件…", "Import a file…"));
            filling = true; combo.ItemsSource = labels; filling = false;
            Show();
        }
        Fill();
        // The folder is read in the background: the list opens with what was known last.
        if (s_noticeFacts is null) ReadNoticeFacts();
        combo.DropDownOpened += (_, _) => { Fill(); ReadNoticeFacts(); };
        combo.SelectionChanged += async (_, _) =>
        {
            int picked = combo.SelectedIndex;
            if (filling || picked < 0) return;
            int pick = ++picks;
            if (picked < choices.Count)
            {
                string sound = choices[picked].Sound;
                if (string.Equals(sound, chosen, StringComparison.OrdinalIgnoreCase)) return;
                chosen = sound;
                center.Sounds.Once(sound);
                edit(s => s.Sound = sound);
                return;
            }
            // "Import a file…" is not a choice to keep: the row shows the saved sound again while the file is picked.
            Show();
            // One chosen meanwhile stays.
            if (await ImportSoundAsync(center, kind) is not { } imported || pick != picks) return;
            chosen = imported;
            center.Sounds.Once(imported);
            edit(s => s.Sound = imported);
            Fill();
            Show();
        };
        return combo;
    }

    // Lets the user pick an audio file and copies it into the folder of the group the sound is for; the sound that names the
    // copy, or null when nothing was imported (a message says why). A file that is in the group's folder already, or was
    // imported into the group before, is not copied again.
    private async Task<string?> ImportSoundAsync(NoticeCenter center, NoticeSoundKind group)
    {
        string kinds = string.Join(';', NoticeSounds.FileExtensions.Select(extension => "*" + extension));
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("导入提示音", "Import a sound"), Filter = Loc.T("音频文件", "Audio files") + $" ({kinds})|{kinds}", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return null;
        string source = dialog.FileName, folder = NoticeSounds.GroupFolder(center.SoundFolder, group);
        try
        {
            long length = await Task.Run(() => new FileInfo(source).Length);
            if (length > NoticeSounds.MaxFileBytes) { Toast(Loc.T("文件超过 50 MB，无法导入。", "The file is larger than 50 MB and cannot be imported.")); return null; }
            if (!NoticeSounds.FileExtensions.Contains(Path.GetExtension(source).ToLowerInvariant()) || !await NoticeSoundPlayer.PlayableAsync(source))
            {
                Toast(Loc.T("无法播放这个文件。支持 WAV、MP3、M4A、AAC、FLAC、WMA。", "This file cannot be played. WAV, MP3, M4A, AAC, FLAC and WMA are supported."));
                return null;
            }
            string sound = await Task.Run(() =>
            {
                string name = NoticeSounds.ImportName(source, []), target = Path.Combine(folder, name);
                bool inFolder = string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);
                if (inFolder || File.Exists(target) && new FileInfo(target).Length == length) return NoticeSounds.ForFile(group, name);
                Directory.CreateDirectory(folder);
                name = NoticeSounds.ImportName(source, NoticeSounds.Files(folder));
                File.Copy(source, Path.Combine(folder, name));
                return NoticeSounds.ForFile(group, name);
            });
            // Listed at once, before the folder is read again.
            if (s_noticeFacts is { } facts && NoticeSounds.Imported(sound) is { } file)
            {
                IReadOnlyList<string> With(IReadOnlyList<string> files) => files.Contains(file.Name, StringComparer.OrdinalIgnoreCase) ? files : [.. files, file.Name];
                s_noticeFacts = group == NoticeSoundKind.Short ? facts with { Short = With(facts.Short) } : facts with { Loop = With(facts.Loop) };
            }
            return sound;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast(Loc.T("无法导入这个文件。", "The file could not be imported."));
            return null;
        }
    }

    // The application's color, which differs from one application to the next: the swatches' blue, purple, red and amber across
    // the dot, corner to corner.
    private static LinearGradientBrush AppColorBrush()
    {
        string[] colors = [NoticeStyle.Swatches[0], NoticeStyle.Swatches[4], NoticeStyle.Swatches[3], NoticeStyle.Swatches[2]];
        double[] offsets = [.08, .36, .64, .92];
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), offsets[i]));
        brush.Freeze();
        return brush;
    }

    // The swatches' names, in NoticeStyle.Swatches' order.
    private static string ColorWord(string color) => Array.IndexOf(NoticeStyle.Swatches, color) switch
    {
        0 => Loc.T("蓝色", "Blue"), 1 => Loc.T("绿色", "Green"), 2 => Loc.T("琥珀色", "Amber"), 3 => Loc.T("红色", "Red"), _ => Loc.T("紫色", "Purple")
    };

    private CheckBox NoticeToggle(string name, bool value, Action<bool> changed, bool enabled = true)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, name);
        toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    // A switch alone in a table column, centered under the column's heading. The style leaves 16 DIP at the switch's left for a
    // label; without one, that room put the switch 8 DIP right of the column's middle.
    private static void CenterInColumn(CheckBox toggle)
    {
        toggle.HorizontalAlignment = HorizontalAlignment.Center;
        toggle.Padding = new Thickness(0);
    }

    // The icon a row shows: the application's own, read from its notices, else the one AppBrandIcons gives (a watched chat's
    // program, a common chat's built-in icon, a Windows application's Start menu entry), else its first letter on a plate. An icon still being read leaves
    // its place empty until it, or the letter, comes.
    private FrameworkElement NoticeAppIcon(string name, string? iconRef, double size, NoticeCenter center)
    {
        Image Picture(System.Windows.Media.Imaging.BitmapSource image)
        {
            var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            return picture;
        }
        if (center.Icons.Get(iconRef, out _) is { } image) return Picture(image);
        FrameworkElement Plate() => NoticeLetter.Plate(name, size, (Color)ColorConverter.ConvertFromString(_palette.Accent), iconRef: iconRef);
        if (!center.Icons.IsLoading(iconRef)) return Plate();
        var holder = new Border { Width = size, Height = size };
        void Arrived(string loaded)
        {
            if (loaded != iconRef) return;
            center.Icons.Loaded -= Arrived;
            holder.Child = center.Icons.Get(iconRef, out _) is { } icon ? Picture(icon) : Plate();
            Soft.Enter(holder, 0);
        }
        center.Icons.Loaded += Arrived;
        return holder;
    }
}
