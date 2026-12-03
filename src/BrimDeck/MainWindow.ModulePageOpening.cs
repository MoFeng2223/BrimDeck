using BrimDeck.Modules;

namespace BrimDeck;

public partial class MainWindow
{
    // A handler may cancel the request, unregister its page or replace it with another contribution of the same ID.
    private bool CanOpenExplicitPage(string id)
    {
        if (_transient is not null || _moduleOpening) return false;
        var directory = PageDirectory;
        if (directory.Find(id) is not { } page || !directory.Shown(page)) return false;
        if (page.BuiltIn is not null) return true;

        var pages = _app.Modules.Registry;
        var requested = pages.List<ModulePage>().FirstOrDefault(entry => entry.Id == id);
        if (requested is null || !AllowModuleOpening(new ModulePageOpening(id))
            || !pages.List<ModulePage>().Any(entry => ReferenceEquals(entry, requested))) return false;

        directory = PageDirectory;
        return directory.Find(id) is { } current && directory.Shown(current);
    }

    private void OpenOnSelectedPage(Action open)
    {
        bool wasKept = _keepPageOnOpen;
        _keepPageOnOpen = true;
        try { open(); }
        finally { _keepPageOnOpen = wasKept; }
    }

    private void ClearModuleControlsForPage()
    {
        if (!_moduleControls && !_moduleClosing) return;
        _modulePresentationEnd?.Stop();
        ++_modulePresentationVersion;
        _moduleControls = _moduleClosing = false;
        _moduleHandover?.Drop();
    }
}
