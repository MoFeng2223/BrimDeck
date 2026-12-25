using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    // What a gesture on the music page does (MusicGestures), as its settings and the panel's hint name it.
    internal static string GestureName(MusicGestureAction action) => action switch
    {
        MusicGestureAction.NextTrack => Loc.T("下一首", "Next song"),
        MusicGestureAction.PreviousTrack => Loc.T("上一首", "Previous song"),
        MusicGestureAction.NextPlayer => Loc.T("下一个播放器", "Next player"),
        MusicGestureAction.PreviousPlayer => Loc.T("上一个播放器", "Previous player"),
        MusicGestureAction.PlayPause => Loc.T("播放/暂停", "Play/pause"),
        MusicGestureAction.VolumeUp => Loc.T("增大音量", "Volume up"),
        MusicGestureAction.VolumeDown => Loc.T("减小音量", "Volume down"),
        MusicGestureAction.PlayerVolumeUp => Loc.T("增大播放器音量", "Player volume up"),
        MusicGestureAction.PlayerVolumeDown => Loc.T("减小播放器音量", "Player volume down"),
        _ => Loc.T("无操作", "No action")
    };
}
