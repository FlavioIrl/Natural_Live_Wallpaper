using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private sealed record PlaylistEntry(string LiveId);
    private sealed record PlaylistTiming(int Value, bool InHours)
    {
        public TimeSpan? GetDuration() => Value is >= 1 and <= 9999
            ? InHours ? TimeSpan.FromHours(Value) : TimeSpan.FromMinutes(Value)
            : null;
    }
    private sealed record HomePlaylist(Guid Id, string Name, PlaylistEntry[] Entries, PlaylistTiming? Timing = null);
    private List<HomePlaylist> _homePlaylists = [];
    private PlaylistTiming? _favoritesTiming;
    private bool ShowingHomePlaylists => HomeNav?.IsChecked == true && HomePlaylistsOnly?.IsChecked == true;
    private HomePlaylist? _playingHomePlaylist;
    private int _playlistIndex;
    private int _playlistFailures;
    private TimeSpan? _playlistRemaining;
    private long? _playlistLastPlaying;
    private HwndSource? _playlistHotkeySource;
    private const int PlaylistHotkeyId = 27;
    private string HomePlaylistsPath => Path.Combine(Path.GetDirectoryName(_favoritesPath)!, "playlists.json");

    private void InitializeHomePlaylists()
    {
        try
        {
            if (File.Exists(HomePlaylistsPath))
            {
                var stored = JsonSerializer.Deserialize<List<HomePlaylist>>(File.ReadAllText(HomePlaylistsPath)) ?? [];
                _favoritesTiming = stored.FirstOrDefault(playlist => playlist.Id == Guid.Empty)?.Timing;
                _homePlaylists = stored.Where(playlist => playlist.Id != Guid.Empty).ToList();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            StatusText.Text = "Não foi possível carregar as playlists.";
        }

        RefreshHomePlaylistRows();
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is not HwndSource source) return;
            const uint ctrlAltNoRepeat = 0x4003;
            const uint rightArrow = 0x27;
            if (!RegisterHotKey(source.Handle, PlaylistHotkeyId, ctrlAltNoRepeat, rightArrow)) return;
            _playlistHotkeySource = source;
            source.AddHook(PlaylistHotkeyMessage);
        };
    }

    private void RefreshHomeCategoryOptions()
    {
        var selected = HomeCategoryFilter.SelectedItem;
        HomeCategoryFilter.ItemsSource = new[] { "Todas as categorias" }
            .Concat(_items.Select(item => item.Category).Distinct().OrderBy(name => name)).ToArray();
        HomeCategoryFilter.SelectedItem = selected;
        if (HomeCategoryFilter.SelectedIndex < 0) HomeCategoryFilter.SelectedIndex = 0;
    }

    private bool HasHomeFilters => HomeCategoryFilter?.SelectedIndex > 0 ||
        HomeFavoritesFilter?.IsChecked == true;

    private bool MatchesHomeFilters(CatalogItem item) =>
        (HomeCategoryFilter?.SelectedIndex <= 0 || Equals(item.Category, HomeCategoryFilter?.SelectedItem)) &&
        (HomeFavoritesFilter?.IsChecked != true || _favorites.Contains(item.Id));

    private IEnumerable<CatalogItem> FilterHomeLives()
    {
        var playlistLiveIds = _homePlaylists.SelectMany(playlist => playlist.Entries)
            .Select(entry => entry.LiveId).ToHashSet(StringComparer.Ordinal);
        return _items.Where(item => (_savedLives.Contains(item.Id) || playlistLiveIds.Contains(item.Id))
                && MatchesHomeFilters(item))
            .OrderByDescending(item => item.IsFavorite);
    }

    private void HomeFilters_Changed(object sender, RoutedEventArgs e)
    {
        if (CatalogList is null || _clearingGalleryFilters) return;
        RefreshCatalog();
    }

    private void HomePlaylistsOnly_Changed(object sender, RoutedEventArgs e)
    {
        if (CatalogList is null) return;
        RefreshCatalog();
    }

    private void RefreshHomePlaylistRows()
    {
        if (HomePlaylistRows is null) return;
        var favorites = _items.Where(item => _favorites.Contains(item.Id) && !item.IsVideo).ToArray();
        var favoritePlaylist = new HomePlaylist(Guid.Empty, "Favoritos",
            favorites.Select(item => new PlaylistEntry(item.Id)).ToArray(), _favoritesTiming);
        var rows = new[] { favoritePlaylist }.Concat(_homePlaylists)
            .Select(playlist =>
            {
                var lives = playlist.Entries
                    .Select(entry => _items.FirstOrDefault(item => item.Id == entry.LiveId))
                    .OfType<CatalogItem>().Where(MatchesHomeFilters).ToArray();
                var playable = playlist with { Entries = playlist.Entries
                    .Where(entry => lives.Any(item => item.Id == entry.LiveId)).ToArray() };
                return new
                {
                    Section = new CategoryTile(playlist.Name, CustomPlaylist: playable),
                    Lives = lives,
                    HasMatches = lives.Length > 0,
                    EmptyVisibility = Visibility.Collapsed
                };
            })
            .Where(row => row.Section.CustomPlaylist?.Id == Guid.Empty || row.HasMatches || !HasHomeFilters)
            .ToArray();
        _expandedTile?.Collapse();
        HomePlaylistRows.ItemsSource = rows;
    }

    private bool SaveHomePlaylists(List<HomePlaylist> proposed) => SaveHomePlaylists(proposed, _favoritesTiming);

    private bool SaveHomePlaylists(List<HomePlaylist> proposed, PlaylistTiming? favoritesTiming)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HomePlaylistsPath)!);
            string pending = HomePlaylistsPath + ".tmp";
            var stored = favoritesTiming is null
                ? proposed
                : [.. proposed, new HomePlaylist(Guid.Empty, "Favoritos", [], favoritesTiming)];
            File.WriteAllText(pending, JsonSerializer.Serialize(stored));
            File.Move(pending, HomePlaylistsPath, overwrite: true);
            _homePlaylists = proposed;
            _favoritesTiming = favoritesTiming;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void StartHomePlaylist(HomePlaylist playlist)
    {
        if (playlist.Entries.Length == 0) return;
        StopPlaylist();
        _playingHomePlaylist = playlist;
        _playlistIndex = -1;
        PlaylistTimingEditor.IsChecked = false;
        SyncPlaylistTimingEditor();
        AdvanceHomePlaylist();
    }

    private void ClearHomePlaylistPlayback()
    {
        _playingHomePlaylist = null;
        _playlistRemaining = null;
        _playlistLastPlaying = null;
        _playlistFailures = 0;
        RefreshPlaylistPlaybackPanel();
    }

    private void AdvanceHomePlaylist() => MoveHomePlaylist(1);

    private void MoveHomePlaylist(int direction)
    {
        if (_playingHomePlaylist is not { Entries.Length: > 0 } playlist) return;
        bool paused = _wallpaper?.IsManuallyPaused == true;
        for (int attempt = 0; attempt < playlist.Entries.Length; attempt++)
        {
            _playlistIndex = (_playlistIndex + direction + playlist.Entries.Length) % playlist.Entries.Length;
            var entry = playlist.Entries[_playlistIndex];
            var item = _items.FirstOrDefault(candidate => candidate.Id == entry.LiveId);
            if (item is null || item.IsOnline == false) continue;
            try
            {
                PlayWallpaperInHomePlaylist(item, paused);
                _playlistPreviewItem = item;
                ResetPlaylistCountdown();
                UpdateSelection();
                return;
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Trace.TraceWarning("Playlist: {0}", error.Message);
            }
        }
        StopWallpaper();
        StatusText.Text = $"Nenhuma live disponível em {playlist.Name}.";
    }

    private void PlayWallpaperInHomePlaylist(CatalogItem item, bool paused)
    {
        StartWallpaper(new WallpaperSelection(item, StabilizeCheckBox.IsChecked == true, SelectedVideoQuality), startPaused: paused);
    }

    private void UpdateHomePlaylist(string? resolution)
    {
        if (_playingHomePlaylist is not { } playlist || _wallpaper is not { } player) return;
        if (player.IsSuspended || player.IsManuallyPaused)
        {
            _playlistLastPlaying = null;
            RefreshPlaylistPlaybackPanel();
            return;
        }

        string? failure = player.GetPlaybackFailure();
        if (failure is not null || player.HasTimedOut || _wallpaperItem?.IsOnline == false)
        {
            if (++_playlistFailures < playlist.Entries.Length)
                AdvanceHomePlaylist();
            else
            {
                StopWallpaper();
                StatusText.Text = $"Não foi possível reproduzir a playlist {playlist.Name}.";
            }
            return;
        }

        if (resolution is null || player.IsBuffering)
        {
            _playlistLastPlaying = null;
            RefreshPlaylistPlaybackPanel();
            return;
        }

        ConfirmWallpaper();
        _playlistFailures = 0;
        if (_playlistRemaining is null)
        {
            StatusText.Text = playlist.Name;
            return;
        }
        long now = Stopwatch.GetTimestamp();
        if (_playlistLastPlaying is { } last) _playlistRemaining -= Stopwatch.GetElapsedTime(last, now);
        _playlistLastPlaying = now;
        if (_playlistRemaining <= TimeSpan.Zero)
        {
            AdvanceHomePlaylist();
            return;
        }
        RefreshPlaylistPlaybackPanel();
        StatusText.Text = ShowingHomePlaylists ? $"{playlist.Name} · {PlaylistCountdown.Text}" : playlist.Name;
    }

    private void PreviousPlaylistLive_Click(object sender, RoutedEventArgs e) => MoveHomePlaylist(-1);

    private void NextPlaylistLive_Click(object sender, RoutedEventArgs e) => AdvanceHomePlaylist();

    private void SyncPlaylistTimingEditor()
    {
        var timing = _playingHomePlaylist?.Timing;
        PlaylistDurationValue.Text = timing?.Value.ToString() ?? "";
        PlaylistDurationUnit.SelectedIndex = timing?.InHours == true ? 1 : 0;
        PlaylistTimingFeedback.Text = "";
    }

    private void PlaylistTimingEditor_Changed(object sender, RoutedEventArgs e)
    {
        if (PlaylistTimingReveal is not { } reveal) return;

        bool opening = PlaylistTimingEditor.IsChecked == true;
        double fromHeight = reveal.ActualHeight;
        double fromOpacity = reveal.Opacity;
        reveal.IsEnabled = opening;

        void CompleteTransition()
        {
            reveal.BeginAnimation(HeightProperty, null);
            reveal.BeginAnimation(OpacityProperty, null);
            reveal.Height = opening ? double.NaN : 0;
            reveal.Opacity = opening ? 1 : 0;
            reveal.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        }

        double width = PlaylistTimingEditor.ActualWidth;
        if (!SystemParameters.ClientAreaAnimation || width <= 0 || !PlaylistPlaybackPanel.IsVisible)
        {
            CompleteTransition();
            return;
        }

        reveal.Visibility = Visibility.Visible;
        PlaylistTimingForm.Measure(new System.Windows.Size(width, double.PositiveInfinity));
        double toHeight = opening ? PlaylistTimingForm.DesiredSize.Height : 0;
        var duration = TimeSpan.FromMilliseconds(opening ? 220 : 180);
        var height = new DoubleAnimation(fromHeight, toHeight, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        height.Completed += (_, _) =>
        {
            if ((PlaylistTimingEditor.IsChecked == true) == opening) CompleteTransition();
        };
        reveal.BeginAnimation(HeightProperty, height);
        reveal.BeginAnimation(OpacityProperty, new DoubleAnimation(fromOpacity, opening ? 1 : 0, duration));
    }

    private void SavePlaylistDuration_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(PlaylistDurationValue.Text, out int value) || value is < 1 or > 9999)
        {
            PlaylistTimingFeedback.Text = "Informe um número inteiro entre 1 e 9999.";
            PlaylistDurationValue.Focus();
            return;
        }

        SavePlaylistTiming(new PlaylistTiming(value, PlaylistDurationUnit.SelectedIndex == 1));
    }

    private void ClearPlaylistDuration_Click(object sender, RoutedEventArgs e) => SavePlaylistTiming(null);

    private void SavePlaylistTiming(PlaylistTiming? timing)
    {
        if (_playingHomePlaylist is not { } playlist) return;
        bool saved = playlist.Id == Guid.Empty
            ? SaveHomePlaylists(_homePlaylists, timing)
            : SaveHomePlaylists(_homePlaylists.Select(candidate =>
                candidate.Id == playlist.Id ? candidate with { Timing = timing } : candidate).ToList());
        if (!saved)
        {
            PlaylistTimingFeedback.Text = "Não foi possível salvar a duração.";
            return;
        }

        _playingHomePlaylist = playlist with { Timing = timing };
        ResetPlaylistCountdown();
        SyncPlaylistTimingEditor();
        RefreshHomePlaylistRows();
        PlaylistTimingFeedback.Text = timing is null ? "Troca manual ativada." : "Duração salva para toda a playlist.";
    }

    private void ResetPlaylistCountdown()
    {
        _playlistRemaining = _playingHomePlaylist?.Timing?.GetDuration();
        _playlistLastPlaying = null;
        RefreshPlaylistPlaybackPanel();
    }

    private void RefreshPlaylistPlaybackPanel()
    {
        if (PlaylistPlaybackPanel is null) return;
        PlaylistPlaybackPanel.Visibility = _playingHomePlaylist is not null && ShowingHomePlaylists
            ? Visibility.Visible : Visibility.Collapsed;
        if (_playingHomePlaylist is not { } playlist) return;
        if (!ShowingHomePlaylists && StatusText.Text.StartsWith($"{playlist.Name} · Próxima em ", StringComparison.Ordinal))
            StatusText.Text = playlist.Name;

        PlayingPlaylistName.Text = playlist.Name;
        PlayingPlaylistLive.Text = _wallpaperItem is { } live ? $"Live atual: {live.Name}" : "";
        PreviousPlaylistLive.IsEnabled = NextPlaylistLive.IsEnabled = playlist.Entries.Length > 1;
        if (_playlistRemaining is not { } remaining)
        {
            PlaylistCountdown.Text = "Troca manual";
            return;
        }
        long seconds = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        string time = seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:D2}:{seconds % 60:D2}"
            : $"{seconds / 60}:{seconds % 60:D2}";
        PlaylistCountdown.Text = $"Próxima em {time}";
        if (_wallpaper is { IsSuspended: true } or { IsManuallyPaused: true })
            PlaylistCountdown.Text += " · em pausa";
    }

    private IntPtr PlaylistHotkeyMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == PlaylistHotkeyId)
        {
            handled = true;
            Dispatcher.BeginInvoke((Action)AdvanceHomePlaylist);
        }
        return IntPtr.Zero;
    }

    private void ReleasePlaylistHotkey()
    {
        if (_playlistHotkeySource is not { IsDisposed: false } source) return;
        UnregisterHotKey(source.Handle, PlaylistHotkeyId);
        source.RemoveHook(PlaylistHotkeyMessage);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
