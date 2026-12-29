using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;

namespace BrimDeck;

// BrimDeck's queue pane: a fixed current-song header above a scrolling list. Cover lookups start only for rows near
// the viewport, so opening a hundred-song queue does not fetch a hundred images at once.
internal sealed class QueueMenu : ContextMenu
{
    private sealed class CoverSlot(int order, ContentControl host, MediaQueueItem item, double size)
    {
        public int Order { get; } = order;
        public ContentControl Host { get; } = host;
        public MediaQueueItem Item { get; } = item;
        public double Size { get; } = size;
        public bool Requested { get; set; }
    }
    // 44 DIP item + 1 DIP Margin above and below. The scroll offsets include both margins, so the visible range must too.
    private const double RowHeight = 46;
    public const double CoverCorner = 8;
    private readonly List<CoverSlot> _slots = [];
    private ScrollViewer? _scroll;
    private Func<MediaQueueItem, Task<BitmapSource?>>? _loadCover;
    private PanelLook _look = PanelTheme.Main;
    public FrameworkElement? HeaderView { get; set; }
    // The playing song's row. The list opens there, with the song before it above.
    public int CurrentRow { get; set; }
    private bool _placed;
    // Standard brushes drawn as rounded Border backgrounds inside the menu template. A custom FrameworkElement here did
    // not receive a usable arrange size from the template's ContentPresenter, so the theme showed alone.
    public Brush? BackdropBrush { get; private set; }
    public Brush? BackdropScrim { get; private set; }

    public void SetBackdrop(Brush? backdrop, Brush? scrim)
    {
        BackdropBrush = backdrop; BackdropScrim = scrim;
    }
    public void RegisterCover(int order, ContentControl host, MediaQueueItem item, double size)
    {
        host.Width = host.Height = size;
        _slots.Add(new(order, host, item, size));
    }
    public void UseCoverLoader(PanelLook look, Func<MediaQueueItem, Task<BitmapSource?>> loadCover)
    {
        _look = look; _loadCover = loadCover;
    }
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_scroll is not null) _scroll.ScrollChanged -= OnScrollChanged;
        _scroll = GetTemplateChild("PART_QueueScroll") as ScrollViewer;
        if (_scroll is not null) _scroll.ScrollChanged += OnScrollChanged;
    }
    protected override void OnOpened(RoutedEventArgs e)
    {
        base.OnOpened(e);
        UpdateLayout();
        // The song before it stays above only where two whole rows fit (a panel at its lowest shows little more than one).
        if (_scroll is not null) _scroll.ScrollToVerticalOffset(Math.Max(0, _scroll.ViewportHeight >= 2 * RowHeight ? CurrentRow - 1 : CurrentRow) * RowHeight);
        UpdateLayout(); _placed = true;
        // Let the template measure the viewport first; ScrollChanged also brings new rows in as the list moves.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(LoadVisibleCovers));
    }
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => LoadVisibleCovers();
    private void LoadVisibleCovers()
    {
        // Not before the list stands at the playing song: the first layout, at the top, would ask for the first songs' covers.
        if (_scroll is null || _loadCover is null || !IsOpen || !_placed) return;
        int first = Math.Max(0, (int)Math.Floor(_scroll.VerticalOffset / RowHeight));
        int count = Math.Max(1, (int)Math.Ceiling(_scroll.ViewportHeight / RowHeight)) + 4;
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (slot.Requested || slot.Order < first || slot.Order >= first + count) continue;
            slot.Requested = true;
            _ = LoadCoverAsync(slot, _loadCover);
        }
    }
    private async Task LoadCoverAsync(CoverSlot slot, Func<MediaQueueItem, Task<BitmapSource?>> loadCover)
    {
        try
        {
            var loading = loadCover(slot.Item);
            bool late = !loading.IsCompleted;
            var image = await loading.ConfigureAwait(true);
            if (image is null || !IsOpen) return;
            slot.Host.Content = MusicVisuals.Cover(image, slot.Size, CoverCorner, look: _look);
            // One that comes once the list is on screen fades in; those kept from an earlier opening are there at once.
            if (!late || !Soft.At(this)) return;
            var fade = Soft.FadeOpacity(0, 1, Soft.Short); fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            slot.Host.BeginAnimation(OpacityProperty, fade);
        }
        catch { /* A row keeps its music-note placeholder when a cover cannot be loaded. */ }
    }
}
