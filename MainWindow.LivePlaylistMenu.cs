using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private void LivePlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (DetailsItem is CatalogItem { IsVideo: false } live)
            OpenLivePlaylistMenu(live, LivePlaylistButton);
    }

    private void TilePlaylist_Click(object? sender, EventArgs e)
    {
        if (sender is LiveTile { DataContext: CatalogItem { IsVideo: false } live } tile)
            OpenLivePlaylistMenu(live, tile.TilePlaylistButton);
    }

    private void OpenLivePlaylistMenu(CatalogItem live, FrameworkElement anchor)
    {
        var menu = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            AllowsTransparency = true
        };
        var content = new StackPanel();
        var name = new TextBox { MaxLength = 100, Margin = new Thickness(0, 8, 0, 6) };
        AutomationProperties.SetName(name, "Nome da nova playlist");
        var createForm = new StackPanel { Visibility = Visibility.Collapsed };
        var lists = new StackPanel();
        bool membershipChanged = false;
        menu.Closed += (_, _) =>
        {
            if (membershipChanged) RefreshCatalog();
        };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
        var panel = new Border
        {
            Width = 310,
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CanvasBrush"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            Child = content
        };
        panel.Resources.MergedDictionaries.Add(Resources);
        TextElement.SetForeground(panel, Foreground);
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        menu.Child = panel;
        panel.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            menu.IsOpen = false;
            args.Handled = true;
        };

        Button ActionButton(string label, Action action)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(9, 5, 9, 5),
                ToolTip = label
            };
            button.Click += (_, _) => action();
            return button;
        }

        bool SaveMembership(List<HomePlaylist> proposed)
        {
            if (!SaveHomePlaylists(proposed))
            {
                message.Text = "Não foi possível salvar a alteração.";
                return false;
            }
            membershipChanged = true;
            return true;
        }

        bool IncludesLive(HomePlaylist playlist) => playlist.Entries.Any(entry => entry.LiveId == live.Id);

        void ChangeMembership(HomePlaylist playlist, bool add)
        {
            PlaylistEntry[] entries = add ? [.. playlist.Entries, new(live.Id)]
                : playlist.Entries.Where(entry => entry.LiveId != live.Id).ToArray();
            var changed = playlist with { Entries = entries };
            if (!SaveMembership(_homePlaylists.Select(candidate => candidate.Id == playlist.Id ? changed : candidate).ToList()))
                return;
            message.Text = add ? $"Adicionada a {playlist.Name}." : $"Removida de {playlist.Name}.";
            RenderLists();
        }

        void RenderLists()
        {
            lists.Children.Clear();
            void Section(string title, IEnumerable<HomePlaylist> playlists, bool add)
            {
                lists.Children.Add(new TextBlock
                {
                    Text = title, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 9, 0, 3)
                });
                foreach (var playlist in playlists.OrderBy(playlist => playlist.Name))
                {
                    var row = ActionButton($"{(add ? "+" : "✓")}  {playlist.Name}", () => ChangeMembership(playlist, add));
                    AutomationProperties.SetName(row, $"{(add ? "Adicionar a" : "Remover de")} {playlist.Name}");
                    lists.Children.Add(row);
                }
            }
            Section("Adicionar a uma playlist", _homePlaylists.Where(playlist => !IncludesLive(playlist)), add: true);
            if (_homePlaylists.All(IncludesLive))
                lists.Children.Add(new TextBlock { Text = "Nenhuma outra playlist disponível.", TextWrapping = TextWrapping.Wrap });

            Section("Esta live está em", _homePlaylists.Where(IncludesLive), add: false);
            if (!_homePlaylists.Any(IncludesLive))
                lists.Children.Add(new TextBlock { Text = "Nenhuma playlist por enquanto.", TextWrapping = TextWrapping.Wrap });
        }

        void CreatePlaylist()
        {
            string title = name.Text.Trim();
            if (title.Length == 0)
            {
                message.Text = "Digite um nome para a playlist.";
                name.Focus();
                return;
            }
            if (_homePlaylists.Any(playlist => string.Equals(playlist.Name, title, StringComparison.OrdinalIgnoreCase)))
            {
                message.Text = "Já existe uma playlist com esse nome.";
                return;
            }
            var created = new HomePlaylist(Guid.NewGuid(), title, [new(live.Id)]);
            if (!SaveMembership([.. _homePlaylists, created])) return;
            name.Clear();
            createForm.Visibility = Visibility.Collapsed;
            message.Text = $"Playlist {title} criada com esta live.";
            RenderLists();
        }

        content.Children.Add(new TextBlock { Text = live.Name, FontWeight = FontWeights.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        var startCreate = ActionButton("+  Criar nova playlist", () =>
        {
            createForm.Visibility = Visibility.Visible;
            message.Text = "";
            name.Focus();
        });
        content.Children.Add(startCreate);
        createForm.Children.Add(name);
        createForm.Children.Add(ActionButton("Criar e adicionar live", CreatePlaylist));
        name.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            CreatePlaylist();
            args.Handled = true;
        };
        content.Children.Add(createForm);
        content.Children.Add(new ScrollViewer { Content = lists, MaxHeight = 285, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        content.Children.Add(message);
        content.Children.Add(ActionButton("Editar ordem", () =>
        {
            menu.IsOpen = false;
            ManagePlaylists(_homePlaylists.FirstOrDefault(IncludesLive)?.Id);
        }));
        RenderLists();
        menu.IsOpen = true;
        startCreate.Focus();
    }
}
