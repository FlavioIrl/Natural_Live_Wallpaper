using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private Forms.ContextMenuStrip CreateTrayMenu()
    {
        Drawing.Color ThemeColor(string key)
        {
            var color = ((SolidColorBrush)FindResource(key)).Color;
            return Drawing.Color.FromArgb(color.R, color.G, color.B);
        }

        var colors = new TrayColors(Drawing.Color.FromArgb(39, 46, 51), ThemeColor("InputBrush"), ThemeColor("Accent"));
        var menuFont = new Drawing.Font("Segoe UI", 9.5f);
        var itemPadding = new Forms.Padding(10, 3, 10, 3);
        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = colors.ToolStripDropDownBackground,
            ForeColor = ThemeColor("TextBrush"),
            Font = menuFont,
            Renderer = new TrayRenderer(colors)
        };
        menu.Disposed += (_, _) => menuFont.Dispose();

        Forms.ToolStripMenuItem Item(string title, Action action)
        {
            var item = new Forms.ToolStripMenuItem(title) { Padding = itemPadding };
            item.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
            return item;
        }

        var open = Item("Abrir aplicativo", RestoreFromTray);
        var pause = Item("Pausar live", ToggleTrayPause);
        var stop = Item("Remover wallpaper", StopWallpaper);
        var next = Item("Próxima favorita", PlayNextFavoriteFromTray);
        var nextPlaylist = Item("Próxima live da playlist", () => AdvanceHomePlaylist());
        var quality = new Forms.ToolStripMenuItem("Opções de qualidade") { Padding = itemPadding };
        var choices = QualityCombo.Items.Cast<System.Windows.Controls.ComboBoxItem>()
            .Select(option => (Quality: (VideoQuality)option.Tag,
                Menu: Item(option.Content.ToString()!, () => SetTrayQuality((VideoQuality)option.Tag))))
            .ToArray();
        foreach (var choice in choices) quality.DropDownItems.Add(choice.Menu);
        if (quality.DropDown is Forms.ToolStripDropDownMenu qualityMenu)
        {
            qualityMenu.ShowImageMargin = false;
            qualityMenu.ShowCheckMargin = true;
            qualityMenu.Renderer = menu.Renderer;
            qualityMenu.BackColor = menu.BackColor;
            qualityMenu.Font = menuFont;
        }
        var updates = Item("Verificar atualizações", () =>
        {
            RestoreFromTray();
            _ = CheckForUpdatesAsync(manual: true);
        });
        var exit = Item("Sair", () =>
        {
            _exitRequested = true;
            Close();
        });

        menu.Items.AddRange([open, new Forms.ToolStripSeparator(), pause, stop, nextPlaylist, next, quality,
            new Forms.ToolStripSeparator(), updates, exit]);
        menu.Opening += (_, _) =>
        {
            pause.Enabled = _wallpaper is not null;
            pause.Text = _wallpaper?.IsManuallyPaused == true ? "Retomar live" : "Pausar live";
            stop.Enabled = StopButton.IsEnabled;
            next.Enabled = FindNextFavorite() is not null;
            nextPlaylist.Enabled = _playingHomePlaylist is not null;
            var activeQuality = _wallpaperSelection?.Quality ?? SelectedVideoQuality;
            foreach (var choice in choices) choice.Menu.Checked = choice.Quality == activeQuality;
        };
        return menu;
    }

    private VideoQuality SelectedVideoQuality =>
        QualityCombo.SelectedValue is VideoQuality quality ? quality : VideoQuality.Performance;

    private void ToggleTrayPause()
    {
        if (_wallpaper is not { } wallpaper) return;
        wallpaper.SetManualPause(!wallpaper.IsManuallyPaused);
        UpdateAmbient(!wallpaper.IsManuallyPaused && wallpaper.GetVideoResolution() != null);
        if (wallpaper.IsManuallyPaused)
        {
            VideoResolutionText.Text = "";
            VideoResolutionText.ToolTip = null;
        }
        StatusText.Text = wallpaper.IsManuallyPaused ? "Live pausada" :
            wallpaper.IsSuspended ? "Aguardando o wallpaper ficar visível" : "Retomando a live…";
        UpdatePlaybackAppearance();
    }

    private CatalogItem? FindNextFavorite()
    {
        int current = _wallpaperItem is null ? -1 : _items.IndexOf(_wallpaperItem);
        return _items.Skip(current + 1).Concat(_items.Take(current + 1))
            .FirstOrDefault(item => item != _wallpaperItem && item.IsOnline != false && _favorites.Contains(item.Id));
    }

    private void PlayNextFavoriteFromTray()
    {
        if (FindNextFavorite() is { } item) ApplySelectedWallpaper(item, fromTray: true);
    }

    private void SetTrayQuality(VideoQuality quality)
    {
        if (quality == VideoQuality.High && SelectedVideoQuality != quality && !Confirm4KMode())
            return;

        try
        {
            if (_wallpaperSelection is { } selection && selection.Quality != quality)
                StartWallpaper(selection with { Quality = quality }, startPaused: _wallpaper?.IsManuallyPaused == true);
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowTrayPlaybackError("Não foi possível trocar a qualidade da live.");
            return;
        }

        QualityCombo.SelectionChanged -= QualityModeChanged;
        QualityCombo.SelectedValue = quality;
        QualityCombo.SelectionChanged += QualityModeChanged;
        SaveSession();
    }

    private void ShowTrayPlaybackError(string message)
    {
        StatusText.Text = message;
        _trayIcon.ShowBalloonTip(3000, "Natural Life Wallpaper", message, Forms.ToolTipIcon.None);
    }

    private sealed class TrayColors(Drawing.Color canvas, Drawing.Color input, Drawing.Color accent)
        : Forms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => canvas;
        public override Drawing.Color MenuBorder => input;
        public override Drawing.Color MenuItemBorder => input;
        public override Drawing.Color MenuItemSelected => input;
        public override Drawing.Color MenuItemPressedGradientBegin => input;
        public override Drawing.Color MenuItemPressedGradientMiddle => input;
        public override Drawing.Color MenuItemPressedGradientEnd => input;
        public override Drawing.Color ImageMarginGradientBegin => canvas;
        public override Drawing.Color ImageMarginGradientMiddle => canvas;
        public override Drawing.Color ImageMarginGradientEnd => canvas;
        public override Drawing.Color SeparatorDark => input;
        public override Drawing.Color SeparatorLight => input;
        public override Drawing.Color CheckBackground => accent;
        public override Drawing.Color CheckSelectedBackground => accent;
        public override Drawing.Color CheckPressedBackground => accent;
    }

    private sealed class TrayRenderer(TrayColors colors) : Forms.ToolStripProfessionalRenderer(colors)
    {
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(238, 241, 243) : Drawing.Color.FromArgb(151, 160, 166);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Drawing.Color.FromArgb(203, 211, 216);
            base.OnRenderArrow(e);
        }
    }
}
