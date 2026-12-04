namespace BrimDeck.Core.Notices;

// What a notice shows as while it breaks through a panel that is hidden or is the indicator (DeckSettings.NoticeWhileHidden).
public static class NoticeBreakthrough
{
    // The profile's own notch or capsule; where the profile itself is the indicator, the notch, which has room for the notice's words.
    public static CompactStyle Style(CompactStyle profile) => profile == CompactStyle.Line ? CompactStyle.Notch : profile;
}
