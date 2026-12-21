using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace NaturalLifeWallpaper;

public partial class LiveTile : System.Windows.Controls.UserControl
{
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(600) };
    public event EventHandler? Expanded, Collapsed, FavoriteRequested, SaveRequested, ApplyRequested, PlaylistRequested;
    public event EventHandler? SelectionRequested;
    private bool _expanded;
    private bool _playlistSelected;
    internal bool CanExpand { get; set; } = true;
    internal bool IsPinned { get; private set; }
    private const double ExpandedWidth = 276;

    public LiveTile()
    {
        InitializeComponent();
        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            if (IsMouseOver) Expand();
        };
        MouseEnter += (_, _) =>
        {
            if (_expanded) return;
            Animate(Frame, OpacityProperty, .92);
            if (CanExpand) _delay.Start();
        };
        MouseLeave += (_, _) => CheckPointer();
        Frame.MouseLeave += (_, _) => CheckPointer();
        Frame.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Collapse(); };
        Unloaded += (_, _) => Collapse();
        LostKeyboardFocus += (_, _) => { if (!IsKeyboardFocusWithin && !IsMouseOver && !Frame.IsMouseOver && !Frame.IsKeyboardFocusWithin) CheckPointer(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Collapse(); };
    }

    private void CheckPointer()
    {
        _delay.Stop();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (IsPinned || _playlistSelected || IsMouseOver || Frame.IsMouseOver) return;
            if (_expanded) Collapse();
            else Animate(Frame, OpacityProperty, .78);
        }));
    }

    internal void SetPlaylistSelected(bool selected)
    {
        if (_playlistSelected == selected) return;
        _playlistSelected = selected;
        Frame.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, selected ? "Accent" : "Line");
        Animate(Frame, OpacityProperty, selected || IsMouseOver || Frame.IsMouseOver ? .92 : .78);
    }

    internal void ShowOverlay(System.Windows.Controls.Canvas layer)
    {
        var origin = TranslatePoint(new System.Windows.Point(), layer);
        Details.Measure(new System.Windows.Size(264, double.PositiveInfinity));
        double expandedHeight = 149 + 39 + 12 + Details.DesiredSize.Height;
        double centeredLeft = origin.X - (ExpandedWidth - ActualWidth) / 2;
        double centeredTop = origin.Y - (expandedHeight - ActualHeight) / 2;
        Frame.Width = ActualWidth;
        Frame.DataContext = DataContext;
        Content = null;
        layer.Children.Add(Frame);
        System.Windows.Controls.Canvas.SetLeft(Frame, origin.X);
        System.Windows.Controls.Canvas.SetTop(Frame, origin.Y);
        Animate(Frame, System.Windows.Controls.Canvas.LeftProperty, Math.Clamp(centeredLeft, 0, Math.Max(0, layer.ActualWidth - ExpandedWidth)));
        Animate(Frame, System.Windows.Controls.Canvas.TopProperty, Math.Clamp(centeredTop, 0, Math.Max(0, layer.ActualHeight - expandedHeight)));
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        IsPinned = CanExpand;
        SelectionRequested?.Invoke(this, EventArgs.Empty);
        if (CanExpand) Expand();
    }
    private void Favorite_Click(object sender, RoutedEventArgs e) => FavoriteRequested?.Invoke(this, EventArgs.Empty);
    private void Save_Click(object sender, RoutedEventArgs e) => SaveRequested?.Invoke(this, EventArgs.Empty);
    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyRequested?.Invoke(this, EventArgs.Empty);
    private void Playlist_Click(object sender, RoutedEventArgs e) => PlaylistRequested?.Invoke(this, EventArgs.Empty);

    private void Expand()
    {
        _delay.Stop();
        if (!CanExpand || _expanded) return;
        _expanded = true;
        Expanded?.Invoke(this, EventArgs.Empty);
        if (!_expanded) return;
        Reveal.IsEnabled = true;
        Frame.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Accent");
        Details.Measure(new System.Windows.Size(264, double.PositiveInfinity));
        Animate(Frame, WidthProperty, ExpandedWidth);
        Animate(Frame, OpacityProperty, 1);
        Animate(Photo, HeightProperty, 149);
        Animate(Reveal, HeightProperty, Details.DesiredSize.Height);
    }

    internal void Collapse()
    {
        _delay.Stop();
        IsPinned = false;
        if (!_expanded) return;
        _expanded = false;
        Collapsed?.Invoke(this, EventArgs.Empty);
        Reveal.IsEnabled = false;
        Frame.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Line");
        if (Frame.Parent is System.Windows.Controls.Canvas layer)
        {
            layer.Children.Remove(Frame);
            Frame.ClearValue(DataContextProperty);
            Content = Frame;
        }
        Frame.BeginAnimation(WidthProperty, null);
        Frame.ClearValue(WidthProperty);
        Frame.BeginAnimation(System.Windows.Controls.Canvas.LeftProperty, null);
        Frame.BeginAnimation(System.Windows.Controls.Canvas.TopProperty, null);
        Photo.BeginAnimation(HeightProperty, null);
        Reveal.BeginAnimation(HeightProperty, null);
        Photo.Height = 117;
        Reveal.Height = 0;
        Animate(Frame, OpacityProperty, IsMouseOver ? .92 : .78);
    }

    private static void Animate(FrameworkElement element, DependencyProperty property, double target)
    {
        double current = (double)element.GetValue(property);
        element.SetValue(property, target);
        element.BeginAnimation(property, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(200))
        { FillBehavior = FillBehavior.Stop });
    }
}
