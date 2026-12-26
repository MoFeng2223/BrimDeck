using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The free arrangement of the expanded monitor: the page's tiles, drawn as the page draws them, on a board of four columns. A tile
// follows the pointer while it is dragged and the others glide out of its way at once (ExpandedGrid.Place); let go, it glides into the
// dashed frame that shows where it lands. Its edges and corners resize it the same way. Readings not on the board wait above it and are
// dragged in, or clicked to go at the end. A tile keeps its view through every change, so nothing is built again under the pointer.
public sealed partial class SettingsWindow
{
    private const double GridRowHeight = 52, GridGap = 6, GridEdge = 7;

    private static string GridTileName(ExpandedGridTile tile) => tile.Letter ?? ExpandedName(tile.Item);

    private string[] GridDriveLetters() => [.. (_app.Monitor?.Latest?.Storage ?? [])
        .SelectMany(drive => drive.Volumes).Select(volume => volume.Letter)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    // The tiles as saved, or the first arrangement.
    private List<ExpandedGridTile> GridTiles() => S.ExpandedGridTiles ?? ExpandedGrid.Seed(S, GridDriveLetters());

    [Flags]
    private enum GridEdges { None = 0, Left = 1, Right = 2, Bottom = 4, Top = 8 }

    // A tile on the board: its place as saved (Tile), and where its view stands or is gliding to (Place).
    private sealed class GridTileView : Border
    {
        public required ExpandedGridTile Tile { get; set; }
        public required ReadingFace Face { get; init; }
        public List<FrameworkElement> Handles { get; } = [];
        public Rect Place { get; set; } = Rect.Empty;
    }

    // The editor on screen, which keeps the drives read (App.WatchMonitorGridDrives) while the monitor itself is not shown.
    private FrameworkElement? _board;
    private FrameworkElement MonitorGridEditor()
    {
        var waiting = new WrapPanel();
        var waitingLabel = TextLine(Loc.T("可添加项目", "To add"), 12.5, TextSecondary);
        waitingLabel.Margin = new Thickness(0, 0, 10, 8); waitingLabel.VerticalAlignment = VerticalAlignment.Center;
        var above = new DockPanel(); DockPanel.SetDock(waitingLabel, Dock.Left); above.Children.Add(waitingLabel); above.Children.Add(waiting);
        var cells = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var ghost = new Rectangle { RadiusX = 8, RadiusY = 8, StrokeThickness = 1.5, StrokeDashArray = [4, 3], IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        ghost.SetResourceReference(Shape.StrokeProperty, "SettingsAccentText"); ghost.SetResourceReference(Shape.FillProperty, "SettingsAccentTint");
        var tiles = new Canvas(); tiles.Children.Add(ghost);
        var board = new Grid { Background = Brushes.Transparent, Children = { cells, tiles } };
        AutomationProperties.SetName(board, Loc.T("展开页排布网格", "Expanded page layout grid"));
        var host = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = UI.Brush(_palette.CardLine), Background = UI.Brush(Inset), Padding = new Thickness(8), Child = board };
        var root = new StackPanel { Margin = new Thickness(0, 4, 0, 6), Children = { above, host } };

        var views = new List<GridTileView>(); string[] drives = []; string waitingKey = "";
        int rows = 0, drawnRows = -1; double drawnWidth = -1; Rect ghostPlace = Rect.Empty;
        GridTileView? hovered = null;
        // A press on a tile, which becomes a drag once the pointer has moved a little: the edges pressed and where.
        (GridTileView View, GridEdges Edges, Point At)? press = null;

        // A drag in progress: a tile of the board moved or resized, or a waiting reading brought in (entering).
        GridTileView? dragged = null; bool entering = false; Button? source = null;
        var dragEdges = GridEdges.None;             // None: moving
        ExpandedGridTile? candidate = null;         // where the tile would land; none away from the board, or where the others have no room
        ExpandedGridTile? asked = null;             // where it was last asked to land
        Point grab = default, start = default; Rect startRect = default;
        var scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };

        void Save(List<ExpandedGridTile> next)
        {
            bool frames = next.Any(tile => tile.Item == ExpandedItem.Frames) && !GridTiles().Any(tile => tile.Item == ExpandedItem.Frames);
            Change(s => s.ExpandedGridTiles = next); ShowMonitorPage();
            if (frames) AskFrameAccess();
        }
        // What a drag shows and what letting go saves: null where the grid has no room for every tile, which leaves it as it is.
        List<ExpandedGridTile>? Placed(ExpandedGridTile tile) => ExpandedGrid.Place(GridTiles(), tile);
        void NoRoom() => Toast(Loc.T($"放不下：网格最多 {ExpandedGrid.MaxRows} 行，请先移出或缩小其他方块", $"No room: the grid has at most {ExpandedGrid.MaxRows} rows. Remove or shrink another tile first"));
        void Place(ExpandedGridTile tile)
        {
            var old = GridTiles();
            if (Placed(tile) is not { } next) { NoRoom(); Sync(); return; }
            if (old.SequenceEqual(next)) Sync(); else Save(next);
        }
        void Remove(ExpandedGridTile tile)
        {
            Save([.. GridTiles().Where(current => !ExpandedGrid.SameReading(current, tile))]);
            waiting.Children.OfType<Button>().FirstOrDefault(button => button.Tag is ExpandedGridTile reading && ExpandedGrid.SameReading(reading, tile))?.Focus();
        }

        // Geometry: the board's width shared by the columns, rows of a fixed height, the same gap between both.
        double ColumnWidth() => Math.Max(1, (board.ActualWidth - GridGap * (ExpandedGrid.ColumnCount - 1)) / ExpandedGrid.ColumnCount);
        Rect RectOf(ExpandedGridTile tile) => new(tile.Column * (ColumnWidth() + GridGap), tile.Row * (GridRowHeight + GridGap),
            tile.Columns * ColumnWidth() + (tile.Columns - 1) * GridGap, tile.Rows * GridRowHeight + (tile.Rows - 1) * GridGap);
        static int Bottom(IEnumerable<ExpandedGridTile> list) => list.Select(tile => tile.Row + tile.Rows).DefaultIfEmpty(0).Max();

        // Sets a size or a place, gliding there when asked to.
        static void Glide(FrameworkElement element, DependencyProperty property, double value, bool animate)
        {
            double from = (double)element.GetValue(property);
            if (!animate || !Soft.Enabled || double.IsNaN(from) || Math.Abs(from - value) < .5) { element.BeginAnimation(property, null); element.SetValue(property, value); return; }
            element.BeginAnimation(property, new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(Soft.Choose)) { EasingFunction = Soft.Out });
        }
        static void Move(FrameworkElement element, Rect rect, bool animate)
        {
            Glide(element, Canvas.LeftProperty, rect.X, animate); Glide(element, Canvas.TopProperty, rect.Y, animate);
            Glide(element, WidthProperty, rect.Width, animate); Glide(element, HeightProperty, rect.Height, animate);
        }
        void Put(GridTileView view, Rect rect, bool animate)
        {
            if (animate && view.Place == rect) return;
            bool first = view.Place.IsEmpty; view.Place = rect; Move(view, rect, animate && !first);
        }
        void SetRows(int count, bool animate)
        {
            count = Math.Clamp(count, 3, ExpandedGrid.MaxRows);
            if (count == rows) return;
            rows = count; Glide(board, HeightProperty, rows * GridRowHeight + (rows - 1) * GridGap, animate); DrawCells();
        }
        void DrawCells()
        {
            if (board.ActualWidth <= 0 || rows == drawnRows && Math.Abs(board.ActualWidth - drawnWidth) < .5) return;
            drawnRows = rows; drawnWidth = board.ActualWidth; cells.Children.Clear();
            for (int row = 0; row < rows; row++)
                for (int column = 0; column < ExpandedGrid.ColumnCount; column++)
                {
                    var cell = new Rectangle { RadiusX = 8, RadiusY = 8, StrokeThickness = 1, StrokeDashArray = [4, 3], Stroke = UI.Brush(_palette.InputBorder) };
                    Move(cell, Rect.Inflate(RectOf(new ExpandedGridTile(ExpandedItem.Memory, null, column, row, 1, 1)), -1, -1), animate: false); cells.Children.Add(cell);
                }
        }
        void ShowGhost(ExpandedGridTile? tile)
        {
            if (tile is null) { ghost.Visibility = Visibility.Collapsed; return; }
            bool shown = ghost.Visibility == Visibility.Visible; var place = RectOf(tile);
            if (shown && place == ghostPlace) return;
            ghostPlace = place; ghost.Visibility = Visibility.Visible; Move(ghost, place, animate: shown);
        }

        static Cursor CursorFor(GridEdges edges) => edges switch
        {
            GridEdges.Left or GridEdges.Right => Cursors.SizeWE,
            GridEdges.Bottom or GridEdges.Top => Cursors.SizeNS,
            GridEdges.Bottom | GridEdges.Right or GridEdges.Top | GridEdges.Left => Cursors.SizeNWSE,
            GridEdges.Bottom | GridEdges.Left or GridEdges.Top | GridEdges.Right => Cursors.SizeNESW,
            _ => Cursors.SizeAll
        };
        Border Pill(GridEdges edge)
        {
            bool across = edge is GridEdges.Bottom or GridEdges.Top;
            var pill = new Border
            {
                Width = across ? 28 : 4, Height = across ? 4 : 18, CornerRadius = new CornerRadius(2), IsHitTestVisible = false, Visibility = Visibility.Hidden, Tag = edge,
                HorizontalAlignment = edge switch { GridEdges.Left => HorizontalAlignment.Left, GridEdges.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center },
                VerticalAlignment = edge switch { GridEdges.Bottom => VerticalAlignment.Bottom, GridEdges.Top => VerticalAlignment.Top, _ => VerticalAlignment.Center },
                Margin = edge switch
                {
                    GridEdges.Left => new Thickness(-3, 0, 0, 0), GridEdges.Right => new Thickness(0, 0, -3, 0),
                    GridEdges.Top => new Thickness(0, -3, 0, 0), _ => new Thickness(0, 0, 0, -3)
                }
            };
            return pill;
        }
        // Which edges of a tile resize it. The right and the bottom are its own: the right while it can be narrower or wider, the
        // bottom for a reading that may be more than one row high (ExpandedGrid.RowRange). The left and the top only where there is
        // room to grow that way: an edge against the board's left or top shows no handle.
        static GridEdges Resizable(ExpandedGridTile tile)
        {
            var allowed = GridEdges.None;
            var (least, most) = ExpandedGrid.RowRange(tile.Item);
            if (most > least) { allowed |= GridEdges.Bottom; if (tile.Row > 0) allowed |= GridEdges.Top; }
            if (tile.Column > 0) allowed |= GridEdges.Left;
            if (tile.Columns > 1 || tile.Column + tile.Columns < ExpandedGrid.ColumnCount) allowed |= GridEdges.Right;
            return allowed;
        }

        // Where the tile being dragged would land: the others make way for it.
        void Arrange(ExpandedGridTile? target)
        {
            asked = target; var placed = target is null ? null : Placed(target); candidate = target = placed is null ? null : target;
            var arranged = placed ?? GridTiles();
            SetRows(Math.Max(rows, Bottom(arranged) + 1), animate: false);
            foreach (var view in views)
                if (view != dragged) Put(view, RectOf(arranged.FirstOrDefault(tile => ExpandedGrid.SameReading(tile, view.Tile)) ?? view.Tile), animate: true);
            if (dragEdges != GridEdges.None && target is not null) dragged!.Face.Show(target);
            ShowGhost(target);
        }
        void Follow()
        {
            if (dragged is not { } view) return;
            var tile = view.Tile; var at = Mouse.GetPosition(board);
            if (dragEdges == GridEdges.None)
            {
                var place = new Rect(new Point(at.X - grab.X, at.Y - grab.Y), startRect.Size); Put(view, place, animate: false);
                // Away from the board nothing makes way, and letting go puts the tile back where it was.
                if (at.X < -24 || at.X > board.ActualWidth + 24 || at.Y < -24 || at.Y > board.ActualHeight + 24) { if (asked is not null) Arrange(null); return; }
                var target = ExpandedGrid.Constrain(tile with
                {
                    Column = Math.Clamp((int)Math.Round(place.X / (ColumnWidth() + GridGap)), 0, ExpandedGrid.ColumnCount - tile.Columns),
                    Row = Math.Clamp((int)Math.Round(place.Y / (GridRowHeight + GridGap)), 0, Math.Max(0, rows - 1))
                });
                if (target != asked) Arrange(target);
                return;
            }

            // Resizing: the edge follows the pointer, the frame shows the size it settles to.
            double dx = at.X - start.X, dy = at.Y - start.Y, least = ColumnWidth() / 2; var rect = startRect;
            if (dragEdges.HasFlag(GridEdges.Right)) rect.Width = Math.Clamp(startRect.Width + dx, least, Math.Max(least, board.ActualWidth - startRect.X));
            if (dragEdges.HasFlag(GridEdges.Left)) { rect.Width = Math.Clamp(startRect.Width - dx, least, startRect.Right); rect.X = startRect.Right - rect.Width; }
            if (dragEdges.HasFlag(GridEdges.Bottom)) rect.Height = Math.Max(GridRowHeight / 2, startRect.Height + dy);
            if (dragEdges.HasFlag(GridEdges.Top)) { rect.Height = Math.Clamp(startRect.Height - dy, GridRowHeight / 2, startRect.Bottom); rect.Y = startRect.Bottom - rect.Height; }
            Put(view, rect, animate: false);
            int right = tile.Column + tile.Columns, bottom = tile.Row + tile.Rows;
            int columns = Math.Clamp((int)Math.Round((rect.Width + GridGap) / (ColumnWidth() + GridGap)), 1, dragEdges.HasFlag(GridEdges.Left) ? right : ExpandedGrid.ColumnCount - tile.Column);
            int high = Math.Max(1, (int)Math.Round((rect.Height + GridGap) / (GridRowHeight + GridGap)));
            if (dragEdges.HasFlag(GridEdges.Top)) high = Math.Min(high, bottom);
            var sized = ExpandedGrid.Constrain(tile with { Column = dragEdges.HasFlag(GridEdges.Left) ? right - columns : tile.Column, Columns = columns, Rows = high });
            // From the top edge the bottom stays where it was.
            if (dragEdges.HasFlag(GridEdges.Top)) sized = sized with { Row = Math.Max(0, bottom - sized.Rows) };
            if (sized != asked) Arrange(sized);
        }

        // from: where on the board the press was, so an edge does not jump by the distance moved before the drag began.
        void Begin(GridTileView view, GridEdges edges, Point from)
        {
            dragged = view; dragEdges = edges; candidate = asked = null; start = from; startRect = view.Place; grab = new Point(from.X - startRect.X, from.Y - startRect.Y);
            foreach (var other in views) Panel.SetZIndex(other, 0);
            Panel.SetZIndex(view, 2);
            if (edges == GridEdges.None) view.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = _palette.Dark ? .5 : .22 };
            // Under the capture the pointer takes the editor's cursor, so it keeps the shape it had over the tile or its edge.
            root.Cursor = CursorFor(edges); root.CaptureMouse(); scroll.Start(); Follow();
        }
        void End(bool commit)
        {
            if (dragged is not { } view) return;
            var target = commit ? candidate : null; bool came = entering, full = commit && candidate is null && asked is not null;
            dragged = null; candidate = asked = null; entering = false; scroll.Stop(); root.Cursor = null; ShowGhost(null); ShowHandles(null, GridEdges.None);
            if (source is not null) { source.Opacity = 1; source = null; }
            // It stays above the others until it is in place.
            Panel.SetZIndex(view, 1);
            if (view.Effect is DropShadowEffect shadow)
            {
                if (!Soft.Enabled) view.Effect = null;
                else
                {
                    var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Soft.Choose)); fade.Completed += (_, _) => { if (view.Effect == shadow) view.Effect = null; };
                    shadow.BeginAnimation(DropShadowEffect.OpacityProperty, fade);
                }
            }
            if (root.IsMouseCaptured) root.ReleaseMouseCapture();
            if (full) NoRoom();
            if (target is null) { if (came) { views.Remove(view); tiles.Children.Remove(view); } Sync(); return; }
            Place(target);
            if (came) view.Focus();
        }
        root.MouseMove += (_, _) => { if (dragged is not null && root.IsMouseCaptured) Follow(); };
        root.MouseLeftButtonUp += (_, e) => { if (dragged is not null) { e.Handled = true; End(commit: true); } };
        // LostMouseCapture bubbles: the board or a waiting reading handing the pointer on to the editor must not end the drag, only
        // the editor's own loss of it (another window, a click elsewhere).
        root.LostMouseCapture += (_, e) => { if (e.OriginalSource == root) End(commit: false); };
        root.PreviewKeyDown += (_, e) => { if (dragged is not null) { e.Handled = true; if (e.Key == Key.Escape) End(commit: false); } };
        // Near the top or the bottom of the settings page while dragging, the page scrolls on.
        scroll.Tick += (_, _) =>
        {
            double y = Mouse.GetPosition(_scroll).Y, step = y < 28 ? -10 : y > _scroll.ViewportHeight - 28 ? 10 : 0;
            if (dragged is null || step == 0) return;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + step); Follow();
        };
        static bool Moved(Point from, Point to) => Math.Abs(to.X - from.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(to.Y - from.Y) >= SystemParameters.MinimumVerticalDragDistance;

        // What the pointer is at on the board: an edge within GridEdge of it on either side (the nearest one, and not reaching into
        // another tile), else the tile under it.
        (GridTileView View, GridEdges Edges)? Hit(Point at)
        {
            var inside = views.FirstOrDefault(view => view.Place.Contains(at));
            (GridTileView, GridEdges)? best = null; double nearest = double.MaxValue;
            foreach (var view in views)
            {
                if (inside is not null && inside != view || view.Place.IsEmpty) continue;
                var rect = view.Place; var allowed = Resizable(view.Tile); var edges = GridEdges.None; double distance = double.MaxValue;
                bool besideRows = at.Y >= rect.Top - (allowed.HasFlag(GridEdges.Top) ? GridEdge : 0) && at.Y <= rect.Bottom + (allowed.HasFlag(GridEdges.Bottom) ? GridEdge : 0);
                bool besideColumns = at.X >= rect.Left - GridEdge && at.X <= rect.Right + GridEdge;
                double left = Math.Abs(at.X - rect.Left), right = Math.Abs(at.X - rect.Right), bottom = Math.Abs(at.Y - rect.Bottom), top = Math.Abs(at.Y - rect.Top);
                if (besideRows && allowed.HasFlag(GridEdges.Left) && left <= GridEdge && left <= right) { edges |= GridEdges.Left; distance = left; }
                else if (besideRows && allowed.HasFlag(GridEdges.Right) && right <= GridEdge) { edges |= GridEdges.Right; distance = right; }
                if (besideColumns && allowed.HasFlag(GridEdges.Top) && top <= GridEdge && top <= bottom) { edges |= GridEdges.Top; distance = Math.Min(distance, top); }
                else if (besideColumns && allowed.HasFlag(GridEdges.Bottom) && bottom <= GridEdge) { edges |= GridEdges.Bottom; distance = Math.Min(distance, bottom); }
                if (edges != GridEdges.None && distance < nearest) { best = (view, edges); nearest = distance; }
            }
            return best ?? (inside is not null ? (inside, GridEdges.None) : null);
        }
        // The handles and the remove button of the tile under the pointer, the handle at its edge darker.
        void ShowHandles(GridTileView? view, GridEdges edges)
        {
            if (hovered is not null && hovered != view) { foreach (var handle in hovered.Handles) handle.Visibility = Visibility.Hidden; Outline(hovered, false); }
            hovered = view;
            if (view is null) return;
            Outline(view, true); var allowed = Resizable(view.Tile);
            foreach (var handle in view.Handles)
            {
                handle.Visibility = handle.Tag is not GridEdges edge || allowed.HasFlag(edge) ? Visibility.Visible : Visibility.Hidden;
                if (handle is Border pill && pill.Tag is GridEdges own) pill.SetResourceReference(Border.BackgroundProperty, edges.HasFlag(own) ? "SettingsTextPrimary" : "SettingsAccentText");
            }
        }
        void Outline(GridTileView view, bool over)
        {
            if (view.IsKeyboardFocused) view.SetResourceReference(Border.BorderBrushProperty, "SettingsAccentText");
            else view.BorderBrush = UI.Brush(over ? _palette.InputBorder : _palette.CardLine);
        }
        board.MouseMove += (_, e) =>
        {
            if (dragged is not null || press is not null) return;
            var hit = Hit(e.GetPosition(board)); board.Cursor = hit is { } over ? CursorFor(over.Edges) : null; ShowHandles(hit?.View, hit?.Edges ?? GridEdges.None);
        };
        board.MouseLeave += (_, _) => { if (dragged is null && press is null) { board.Cursor = null; ShowHandles(null, GridEdges.None); } };
        board.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (dragged is not null) return;
            // The remove button takes its own click.
            for (var element = e.OriginalSource as DependencyObject; element is not null && element != board; element = VisualTreeHelper.GetParent(element))
                if (element is Button) return;
            var at = e.GetPosition(board);
            if (Hit(at) is not { } hit) return;
            press = (hit.View, hit.Edges, at); hit.View.Focus(); board.CaptureMouse(); e.Handled = true;
        };
        board.PreviewMouseMove += (_, e) =>
        {
            if (press is not { } down || dragged is not null) return;
            if (e.LeftButton == MouseButtonState.Pressed && !Moved(down.At, e.GetPosition(board))) return;
            press = null;
            if (e.LeftButton != MouseButtonState.Pressed) { if (board.IsMouseCaptured) board.ReleaseMouseCapture(); return; }
            Begin(down.View, down.Edges, down.At); e.Handled = true;
        };
        board.PreviewMouseLeftButtonUp += (_, _) => { if (press is not null) { press = null; if (board.IsMouseCaptured) board.ReleaseMouseCapture(); } };

        GridTileView TileView(ExpandedGridTile tile)
        {
            string name = GridTileName(tile); var face = new ReadingFace(this, tile) { Margin = new Thickness(11, 6, 11, 5) };
            var content = new Grid { Children = { face } };
            var view = new GridTileView
            {
                Tile = tile, Face = face, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Background = UI.Brush(_palette.Card), BorderBrush = UI.Brush(_palette.CardLine),
                Child = content, Focusable = true, FocusVisualStyle = (Style)FindResource("SettingsFocus")
            };
            AutomationProperties.SetHelpText(view, Loc.T("方向键移动，Shift 加方向键调整大小，Delete 移出网格。", "Arrow keys move it, Shift with the arrow keys resizes it, Delete removes it."));
            // The board finds which tile and edge the pointer is at (Hit) and starts the drag; the tile only shows its handles.
            foreach (var edge in new[] { GridEdges.Left, GridEdges.Right, GridEdges.Top, GridEdges.Bottom }) { var pill = Pill(edge); view.Handles.Add(pill); content.Children.Add(pill); }
            var remove = RemoveCross(Loc.T($"将{name}移出网格", $"Remove {name} from the grid"), () => Remove(view.Tile)); view.Handles.Add(remove); content.Children.Add(remove);
            view.IsKeyboardFocusedChanged += (_, _) => Outline(view, view == hovered);
            view.KeyDown += (_, e) =>
            {
                var now = view.Tile;
                if (e.Key == Key.Delete) { Remove(now); e.Handled = true; return; }
                int x = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, y = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
                if (x == 0 && y == 0) return;
                e.Handled = true;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                    Place(ExpandedGrid.Constrain(now with { Columns = Math.Clamp(now.Columns + x, 1, ExpandedGrid.ColumnCount - now.Column), Rows = Math.Max(1, now.Rows + y) }));
                else Place(now with { Column = Math.Clamp(now.Column + x, 0, ExpandedGrid.ColumnCount - now.Columns), Row = Math.Clamp(now.Row + y, 0, Math.Max(0, rows - 1)) });
            };
            return view;
        }

        // The board as the settings have it: tiles still there glide to their places, new ones fade in, and the rest leave.
        void Sync()
        {
            if (!S.ExpandedCustomCards || dragged is not null || press is not null) return;
            var now = GridTiles(); drives = GridDriveLetters(); bool settled = views.Count > 0;
            foreach (var gone in views.Where(view => !now.Any(tile => ExpandedGrid.SameReading(tile, view.Tile))).ToList())
            {
                if (gone == hovered) hovered = null;
                views.Remove(gone); tiles.Children.Remove(gone);
            }
            SetRows(Bottom(now) + 1, animate: settled);
            foreach (var tile in now)
            {
                var view = views.FirstOrDefault(view => ExpandedGrid.SameReading(view.Tile, tile));
                if (view is null)
                {
                    view = TileView(tile); views.Add(view); tiles.Children.Add(view);
                    if (settled && Soft.Enabled) view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Soft.Choose)) { FillBehavior = FillBehavior.Stop });
                }
                view.Tile = tile; view.Face.Show(tile, later: true);
                string name = GridTileName(tile);
                AutomationProperties.SetName(view, Loc.T($"{name}，第 {tile.Row + 1} 行第 {tile.Column + 1} 列，{tile.Columns} 列 × {tile.Rows} 行",
                    $"{name}, row {tile.Row + 1}, column {tile.Column + 1}, {tile.Columns} × {tile.Rows}"));
                if (board.ActualWidth > 0) Put(view, RectOf(tile), animate: true);
            }
            Waiting(now);
        }
        // The readings not on the board, each to be dragged in or clicked.
        void Waiting(List<ExpandedGridTile> now)
        {
            int bottom = Bottom(now);
            var list = ExpandedMonitor.Order.SelectMany(item => item == ExpandedItem.Storage
                ? drives.Select(letter => new ExpandedGridTile(item, letter, 0, bottom, 1, 1))
                : [new ExpandedGridTile(item, null, 0, bottom,
                    item is ExpandedItem.Cpu or ExpandedItem.Gpu or ExpandedItem.Power or ExpandedItem.Frames or ExpandedItem.Processes ? ExpandedGrid.ColumnCount : ExpandedGrid.ColumnCount / 2,
                    item is ExpandedItem.Cpu or ExpandedItem.Gpu or ExpandedItem.Processes ? 2 : 1)])
                .Where(reading => !now.Any(tile => ExpandedGrid.SameReading(tile, reading))).ToList();
            string key = string.Join("|", list);
            if (key == waitingKey) return;
            waitingKey = key; waiting.Children.Clear(); above.Visibility = list.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var reading in list)
            {
                string name = GridTileName(reading); var words = TextLine(name, 12.5);
                var button = new Button
                {
                    Style = (Style)FindResource("SettingsOutlineButton"), Content = new MarkedLine(Grip(TextTertiary), words, 7), Tag = reading, Margin = new Thickness(0, 0, 6, 8), Cursor = Cursors.SizeAll,
                    ToolTip = Loc.T("拖入网格，或单击添加到末尾", "Drag it into the grid, or click to add it at the end")
                };
                AutomationProperties.SetName(button, Loc.T($"添加{name}", $"Add {name}"));
                button.Click += (_, _) =>
                {
                    Place(reading); views.FirstOrDefault(view => ExpandedGrid.SameReading(view.Tile, reading))?.Focus();
                };
                Point? down = null;
                button.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(button);
                button.PreviewMouseLeftButtonUp += (_, _) => down = null;
                button.PreviewMouseMove += (_, e) =>
                {
                    if (down is not { } from || e.LeftButton != MouseButtonState.Pressed || dragged is not null) { down = null; return; }
                    if (!Moved(from, e.GetPosition(button))) return;
                    down = null; e.Handled = true;
                    // The tile appears under the pointer, held by its middle, at the size it takes on the board.
                    var view = TileView(reading); var at = e.GetPosition(board); var size = RectOf(reading).Size;
                    view.Place = new Rect(new Point(at.X - size.Width / 2, at.Y - size.Height / 2), size);
                    views.Add(view); tiles.Children.Add(view); view.Face.Show(); entering = true; source = button; button.Opacity = .45;
                    Begin(view, GridEdges.None, at);
                };
                waiting.Children.Add(button);
            }
        }

        board.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            DrawCells();
            foreach (var view in views) if (view != dragged) Put(view, RectOf(view.Tile), animate: false);
        };
        void OnReading(MonitorSnapshot _) { if (!GridDriveLetters().SequenceEqual(drives)) Sync(); }
        // Built again, the page's old board may leave after the new one has come.
        void WatchDrives() { if (_board == root) _app.WatchMonitorGridDrives(root.IsLoaded && root.IsVisible && S.ExpandedCustomCards && S.MonitorPage); }
        root.Loaded += (_, _) => { _board = root; _app.MonitorUpdated -= OnReading; _app.MonitorUpdated += OnReading; Sync(); WatchDrives(); };
        root.IsVisibleChanged += (_, _) => WatchDrives();
        root.Unloaded += (_, _) => { _app.MonitorUpdated -= OnReading; if (_board == root) { _board = null; _app.WatchMonitorGridDrives(false); } press = null; End(commit: false); };
        _live.Add(Sync);
        return KeepPreview(root);
    }

    // A small cross in a tile's top right corner, shown while the pointer is on the tile.
    private Button RemoveCross(string name, Action remove)
    {
        var cross = new Path { Data = Geometry.Parse("M 1,1 L 9,9 M 9,1 L 1,9"), StrokeThickness = 1.3, Width = 10, Height = 10 };
        cross.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button
        {
            Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 20, Height = 20, Margin = new Thickness(0, 3, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden,
            ToolTip = Loc.T("移出网格", "Remove from the grid")
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => remove();
        return button;
    }
}
