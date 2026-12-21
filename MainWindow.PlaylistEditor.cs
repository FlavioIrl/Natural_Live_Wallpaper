using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private void ManagePlaylists(Guid? selectedId)
    {
        var editor = new Window
        {
            Owner = this, Title = "Minhas playlists", Width = 680, Height = 600,
            MinWidth = 560, MinHeight = 430, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily, FontSize = FontSize
        };
        editor.Resources.MergedDictionaries.Add(Resources);
        var layout = new DockPanel { Margin = new Thickness(20) };
        editor.Content = layout;
        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);

        Button MakeButton(string label, Action action)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) => action();
            return button;
        }

        var existing = new ComboBox { DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(existing, "Playlist para editar");
        top.Children.Add(existing);
        var name = new TextBox { Margin = new Thickness(0, 4, 0, 10), MaxLength = 100 };
        AutomationProperties.SetName(name, "Nome da playlist");
        top.Children.Add(new TextBlock { Text = "Nome da playlist" });
        top.Children.Add(name);

        var actions = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        top.Children.Add(actions);
        var catalog = new ComboBox
        {
            ItemsSource = _items.Where(item => !item.IsVideo).OrderBy(item => item.Name).ToArray(),
            DisplayMemberPath = nameof(CatalogItem.Name), IsTextSearchEnabled = true,
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetName(catalog, "Live do catálogo");
        var entries = new List<PlaylistEntry>();
        var rows = new StackPanel();
        var alert = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void RebuildRows()
        {
            rows.Children.Clear();
            for (int index = 0; index < entries.Count; index++)
            {
                int position = index;
                var entry = entries[position];
                string title = _items.FirstOrDefault(item => item.Id == entry.LiveId)?.Name ?? "Live removida do catálogo";
                var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 4) };
                void AddRight(UIElement element) { DockPanel.SetDock(element, Dock.Right); row.Children.Add(element); }
                void MoveEntry(int offset)
                {
                    (entries[position], entries[position + offset]) = (entries[position + offset], entries[position]);
                    RebuildRows();
                }
                AddRight(MakeButton("Remover", () => { entries.RemoveAt(position); RebuildRows(); }));
                var down = MakeButton("↓", () => MoveEntry(1));
                down.IsEnabled = position + 1 < entries.Count;
                AutomationProperties.SetName(down, $"Mover {title} para baixo");
                AddRight(down);
                var up = MakeButton("↑", () => MoveEntry(-1));
                up.IsEnabled = position > 0;
                AutomationProperties.SetName(up, $"Mover {title} para cima");
                AddRight(up);
                row.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                rows.Children.Add(row);
            }
        }

        var add = MakeButton("Adicionar live", () =>
        {
            if (catalog.SelectedItem is not CatalogItem item) return;
            if (entries.Any(entry => entry.LiveId == item.Id)) { alert.Text = "Essa live já está na playlist."; return; }
            entries.Add(new PlaylistEntry(item.Id));
            alert.Text = "";
            RebuildRows();
        });
        DockPanel.SetDock(add, Dock.Right);
        actions.Children.Add(add);
        actions.Children.Add(catalog);
        top.Children.Add(new TextBlock { Text = "Ordem de reprodução", Margin = new Thickness(0, 4, 0, 6) });

        var buttons = new WrapPanel();
        footer.Children.Add(buttons);
        footer.Children.Add(alert);
        footer.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = _playlistHotkeySource is null
                ? "Use Próxima live da playlist no menu da bandeja. O atalho Ctrl + Alt + → está indisponível."
                : "Use Ctrl + Alt + → ou Próxima live da playlist no menu da bandeja."
        });

        var newPlaylist = new HomePlaylist(Guid.Empty, "Nova playlist", []);
        var delete = MakeButton("Excluir playlist", () =>
        {
            if (existing.SelectedItem is not HomePlaylist playlist || playlist.Id == Guid.Empty) return;
            if (System.Windows.MessageBox.Show(editor, $"Excluir a playlist “{playlist.Name}”?", "Excluir playlist",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!SaveHomePlaylists(_homePlaylists.Where(candidate => candidate.Id != playlist.Id).ToList()))
            {
                alert.Text = "Não foi possível salvar as playlists.";
                return;
            }
            if (_playingHomePlaylist?.Id == playlist.Id) StopWallpaper();
            RefreshCatalog();
            editor.Close();
        });
        buttons.Children.Add(MakeButton("Salvar playlist", () =>
        {
            if (existing.SelectedItem is not HomePlaylist original) return;
            string title = name.Text.Trim();
            if (title.Length == 0 || entries.Count == 0)
            {
                alert.Text = "Preencha o nome e adicione pelo menos uma live.";
                return;
            }
            if (_homePlaylists.Any(playlist => playlist.Id != original.Id && string.Equals(playlist.Name, title, StringComparison.OrdinalIgnoreCase)))
            {
                alert.Text = "Já existe uma playlist com esse nome.";
                return;
            }
            var saved = new HomePlaylist(original.Id == Guid.Empty ? Guid.NewGuid() : original.Id,
                title, entries.ToArray(), original.Timing);
            var proposed = _homePlaylists.Select(playlist => playlist.Id == saved.Id ? saved : playlist).ToList();
            if (original.Id == Guid.Empty) proposed.Add(saved);
            if (!SaveHomePlaylists(proposed))
            {
                alert.Text = "Não foi possível salvar as playlists.";
                return;
            }
            RefreshCatalog();
            editor.Close();
        }));
        buttons.Children.Add(delete);
        buttons.Children.Add(MakeButton("Fechar", editor.Close));
        existing.SelectionChanged += (_, _) =>
        {
            if (existing.SelectedItem is not HomePlaylist selected) return;
            delete.IsEnabled = selected.Id != Guid.Empty;
            name.Text = selected.Id == Guid.Empty ? "" : selected.Name;
            entries.Clear();
            entries.AddRange(selected.Entries);
            alert.Text = "";
            RebuildRows();
        };
        existing.ItemsSource = new[] { newPlaylist }.Concat(_homePlaylists).ToArray();
        existing.SelectedItem = _homePlaylists.FirstOrDefault(playlist => playlist.Id == selectedId) ?? newPlaylist;
        editor.ShowDialog();
    }
}
