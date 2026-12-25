using BrimDeck.Core;

namespace BrimDeck;

// Notices.
public sealed partial class SettingsWindow
{
    private PageSpec NoticePage() => new()
    {
        Id = SettingsPage.Notices, Title = Loc.T("通知", "Notices"), Group = FeaturesGroup,
        Icon = "M2.3 12.3H13.7M3.5 12.3V6A4.5 4.5 0 0 1 12.5 6V12.3M6.4 13A1.6 1.6 0 0 0 9.6 13",
        Feature = SettingsPage.Notices,
        Sections =
        [
            Legacy("apps", Loc.T("应用", "Apps"), NoticeAppsPage),
            Legacy("mail", Loc.T("邮箱", "Mailboxes"), MailSettings),
            Legacy("style", Loc.T("提示方式", "Notice styles"), NoticesPage),
            PanelSize(DeckPage.Notices),
        ]
    };
}
