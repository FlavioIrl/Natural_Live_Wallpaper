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
    private void AoClicarEmSalvarEmPlaylist(object origem, RoutedEventArgs evento)
    {
        if (LiveDosDetalhes is CatalogItem { IsVideo: false } live && origem is FrameworkElement ancora)
            AbrirMenuDePlaylistsDaLive(live, ancora);
    }

    private void AoClicarEmPlaylistDoCartao(object? origem, EventArgs evento)
    {
        if (origem is LiveTile { DataContext: CatalogItem { IsVideo: false } live } cartao)
            AbrirMenuDePlaylistsDaLive(live, cartao.TilePlaylistButton);
    }

    private void AbrirMenuDePlaylistsDaLive(CatalogItem live, FrameworkElement ancora)
    {
        var menu = new Popup
        {
            PlacementTarget = ancora,
            Placement = PlacementMode.Top,
            StaysOpen = false,
            AllowsTransparency = true
        };
        var conteudo = new StackPanel();
        var campoNome = new TextBox { MaxLength = 100, Margin = new Thickness(0, 8, 0, 6) };
        AutomationProperties.SetName(campoNome, "Nome da nova playlist");
        var formularioDeCriacao = new StackPanel { Visibility = Visibility.Collapsed };
        var listas = new StackPanel();
        bool participacaoAlterada = false;
        menu.Closed += (_, _) =>
        {
            if (participacaoAlterada) AtualizarLivesDoInicio();
        };
        var mensagem = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
        var painel = new Border
        {
            Width = 310,
            Padding = new Thickness(14),
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CanvasBrush"),
            BorderBrush = (Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            Child = conteudo
        };
        TextElement.SetForeground(painel, Foreground);
        KeyboardNavigation.SetTabNavigation(painel, KeyboardNavigationMode.Cycle);
        menu.Child = painel;
        painel.PreviewKeyDown += (_, evento) =>
        {
            if (evento.Key != Key.Escape) return;
            menu.IsOpen = false;
            evento.Handled = true;
        };

        Button CriarBotao(string rotulo, Action acao)
        {
            var botao = new Button
            {
                Content = new TextBlock { Text = rotulo, TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(9, 5, 9, 5),
                ToolTip = rotulo
            };
            botao.Click += (_, _) => acao();
            return botao;
        }

        bool SalvarParticipacao(List<PlaylistDoInicio> playlistsPropostas)
        {
            if (!SalvarPlaylistsDoInicio(playlistsPropostas))
            {
                mensagem.Text = "Não foi possível salvar a alteração.";
                return false;
            }
            participacaoAlterada = true;
            return true;
        }

        bool ContemLive(PlaylistDoInicio playlist) => playlist.Entries.Any(entrada => entrada.LiveId == live.Id);

        void AlterarParticipacao(PlaylistDoInicio playlist, bool adicionar)
        {
            EntradaDaPlaylist[] entradas = adicionar ? [.. playlist.Entries, new(live.Id)]
                : playlist.Entries.Where(entrada => entrada.LiveId != live.Id).ToArray();
            var playlistAlterada = playlist with { Entries = entradas };
            if (!SalvarParticipacao(_playlistsDoInicio.Select(candidata => candidata.Id == playlist.Id ? playlistAlterada : candidata).ToList()))
                return;
            mensagem.Text = adicionar ? $"Adicionada a {playlist.Name}." : $"Removida de {playlist.Name}.";
            ExibirListas();
        }

        void ExibirListas()
        {
            listas.Children.Clear();
            void ExibirSecao(string titulo, IEnumerable<PlaylistDoInicio> playlists, bool adicionar)
            {
                listas.Children.Add(new TextBlock
                {
                    Text = titulo, FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 9, 0, 3)
                });
                foreach (var playlist in playlists.OrderBy(playlist => playlist.Name))
                {
                    var linha = CriarBotao($"{(adicionar ? "+" : "✓")}  {playlist.Name}", () => AlterarParticipacao(playlist, adicionar));
                    AutomationProperties.SetName(linha, $"{(adicionar ? "Adicionar a" : "Remover de")} {playlist.Name}");
                    listas.Children.Add(linha);
                }
            }
            ExibirSecao("Adicionar a uma playlist", _playlistsDoInicio.Where(playlist => !ContemLive(playlist)), adicionar: true);
            if (_playlistsDoInicio.All(ContemLive))
                listas.Children.Add(new TextBlock { Text = "Nenhuma outra playlist disponível.", TextWrapping = TextWrapping.Wrap });

            ExibirSecao("Esta live está em", _playlistsDoInicio.Where(ContemLive), adicionar: false);
            if (!_playlistsDoInicio.Any(ContemLive))
                listas.Children.Add(new TextBlock { Text = "Nenhuma playlist por enquanto.", TextWrapping = TextWrapping.Wrap });
        }

        void CriarPlaylist()
        {
            string titulo = campoNome.Text.Trim();
            if (titulo.Length == 0)
            {
                mensagem.Text = "Digite um nome para a playlist.";
                campoNome.Focus();
                return;
            }
            if (_playlistsDoInicio.Any(playlist => string.Equals(playlist.Name, titulo, StringComparison.OrdinalIgnoreCase)))
            {
                mensagem.Text = "Já existe uma playlist com esse nome.";
                return;
            }
            var playlistCriada = new PlaylistDoInicio(Guid.NewGuid(), titulo, [new(live.Id)]);
            if (!SalvarParticipacao([.. _playlistsDoInicio, playlistCriada])) return;
            campoNome.Clear();
            formularioDeCriacao.Visibility = Visibility.Collapsed;
            mensagem.Text = $"Playlist {titulo} criada com esta live.";
            ExibirListas();
        }

        conteudo.Children.Add(new TextBlock { Text = live.Name, FontWeight = FontWeights.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        var botaoNovaPlaylist = CriarBotao("+  Criar nova playlist", () =>
        {
            formularioDeCriacao.Visibility = Visibility.Visible;
            mensagem.Text = "";
            campoNome.Focus();
        });
        conteudo.Children.Add(botaoNovaPlaylist);
        formularioDeCriacao.Children.Add(campoNome);
        formularioDeCriacao.Children.Add(CriarBotao("Criar e adicionar live", CriarPlaylist));
        campoNome.KeyDown += (_, evento) =>
        {
            if (evento.Key != Key.Enter) return;
            CriarPlaylist();
            evento.Handled = true;
        };
        conteudo.Children.Add(formularioDeCriacao);
        conteudo.Children.Add(new ScrollViewer { Content = listas, MaxHeight = 285, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        conteudo.Children.Add(mensagem);
        conteudo.Children.Add(CriarBotao("Editar ordem", () =>
        {
            menu.IsOpen = false;
            AbrirEditorDePlaylists(_playlistsDoInicio.FirstOrDefault(ContemLive)?.Id);
        }));
        ExibirListas();
        menu.IsOpen = true;
        botaoNovaPlaylist.Focus();
    }
}
