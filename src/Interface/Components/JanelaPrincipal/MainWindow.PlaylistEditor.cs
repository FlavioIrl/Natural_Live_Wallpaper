using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private void AbrirEditorDePlaylists(Guid? idSelecionado)
    {
        var janela = new Window
        {
            Owner = this, Title = "Minhas playlists", Width = 680, Height = 600,
            MinWidth = 560, MinHeight = 430, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily, FontSize = FontSize
        };
        var painel = new DockPanel { Margin = new Thickness(20) };
        janela.Content = painel;
        var cabecalho = new StackPanel();
        DockPanel.SetDock(cabecalho, Dock.Top);
        painel.Children.Add(cabecalho);

        Button CriarBotao(string rotulo, Action acao)
        {
            var botao = new Button { Content = rotulo, Margin = new Thickness(0, 0, 6, 0) };
            botao.Click += (_, _) => acao();
            return botao;
        }

        var seletorDePlaylists = new ComboBox { DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(seletorDePlaylists, "Playlist para editar");
        cabecalho.Children.Add(seletorDePlaylists);
        var campoNome = new TextBox { Margin = new Thickness(0, 4, 0, 10), MaxLength = 100 };
        AutomationProperties.SetName(campoNome, "Nome da playlist");
        cabecalho.Children.Add(new TextBlock { Text = "Nome da playlist" });
        cabecalho.Children.Add(campoNome);

        var acoes = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        cabecalho.Children.Add(acoes);
        var seletorDeLives = new ComboBox
        {
            ItemsSource = _livesDoCatalogo.Where(live => !live.IsVideo).OrderBy(live => live.Name).ToArray(),
            DisplayMemberPath = nameof(CatalogItem.Name), IsTextSearchEnabled = true,
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetName(seletorDeLives, "Live do catálogo");
        var entradas = new List<EntradaDaPlaylist>();
        var linhas = new StackPanel();
        var aviso = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
        var rodape = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(rodape, Dock.Bottom);
        painel.Children.Add(rodape);
        painel.Children.Add(new ScrollViewer { Content = linhas, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void AtualizarLinhas()
        {
            linhas.Children.Clear();
            for (int indice = 0; indice < entradas.Count; indice++)
            {
                int posicao = indice;
                var entrada = entradas[posicao];
                string titulo = _livesDoCatalogo.FirstOrDefault(live => live.Id == entrada.LiveId)?.Name ?? "Live removida do catálogo";
                var linha = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 4) };
                void AdicionarADireita(UIElement elemento) { DockPanel.SetDock(elemento, Dock.Right); linha.Children.Add(elemento); }
                void MoverEntrada(int deslocamento)
                {
                    (entradas[posicao], entradas[posicao + deslocamento]) = (entradas[posicao + deslocamento], entradas[posicao]);
                    AtualizarLinhas();
                }
                AdicionarADireita(CriarBotao("Remover", () => { entradas.RemoveAt(posicao); AtualizarLinhas(); }));
                var botaoDescer = CriarBotao("↓", () => MoverEntrada(1));
                botaoDescer.IsEnabled = posicao + 1 < entradas.Count;
                AutomationProperties.SetName(botaoDescer, $"Mover {titulo} para baixo");
                AdicionarADireita(botaoDescer);
                var botaoSubir = CriarBotao("↑", () => MoverEntrada(-1));
                botaoSubir.IsEnabled = posicao > 0;
                AutomationProperties.SetName(botaoSubir, $"Mover {titulo} para cima");
                AdicionarADireita(botaoSubir);
                linha.Children.Add(new TextBlock { Text = titulo, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                linhas.Children.Add(linha);
            }
        }

        var botaoAdicionar = CriarBotao("Adicionar live", () =>
        {
            if (seletorDeLives.SelectedItem is not CatalogItem live) return;
            if (entradas.Any(entrada => entrada.LiveId == live.Id)) { aviso.Text = "Essa live já está na playlist."; return; }
            entradas.Add(new EntradaDaPlaylist(live.Id));
            aviso.Text = "";
            AtualizarLinhas();
        });
        DockPanel.SetDock(botaoAdicionar, Dock.Right);
        acoes.Children.Add(botaoAdicionar);
        acoes.Children.Add(seletorDeLives);
        cabecalho.Children.Add(new TextBlock { Text = "Ordem de reprodução", Margin = new Thickness(0, 4, 0, 6) });

        var botoes = new WrapPanel();
        rodape.Children.Add(botoes);
        rodape.Children.Add(aviso);
        rodape.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = _origemDoAtalhoDaPlaylist is null
                ? "Use Próxima live da playlist no menu da bandeja. O atalho Ctrl + Alt + → está indisponível."
                : "Use Ctrl + Alt + → ou Próxima live da playlist no menu da bandeja."
        });

        var novaPlaylist = new PlaylistDoInicio(Guid.Empty, "Nova playlist", []);
        var botaoExcluir = CriarBotao("Excluir playlist", () =>
        {
            if (seletorDePlaylists.SelectedItem is not PlaylistDoInicio playlist || playlist.Id == Guid.Empty) return;
            if (System.Windows.MessageBox.Show(janela, $"Excluir a playlist “{playlist.Name}”?", "Excluir playlist",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!SalvarPlaylistsDoInicio(_playlistsDoInicio.Where(candidata => candidata.Id != playlist.Id).ToList()))
            {
                aviso.Text = "Não foi possível salvar as playlists.";
                return;
            }
            if (_playlistEmReproducao?.Id == playlist.Id) PararWallpaper();
            AtualizarLivesDoInicio();
            janela.Close();
        });
        botoes.Children.Add(CriarBotao("Salvar playlist", () =>
        {
            if (seletorDePlaylists.SelectedItem is not PlaylistDoInicio original) return;
            string titulo = campoNome.Text.Trim();
            if (titulo.Length == 0 || entradas.Count == 0)
            {
                aviso.Text = "Preencha o nome e adicione pelo menos uma live.";
                return;
            }
            if (_playlistsDoInicio.Any(playlist => playlist.Id != original.Id && string.Equals(playlist.Name, titulo, StringComparison.OrdinalIgnoreCase)))
            {
                aviso.Text = "Já existe uma playlist com esse nome.";
                return;
            }
            var playlistSalva = new PlaylistDoInicio(original.Id == Guid.Empty ? Guid.NewGuid() : original.Id,
                titulo, entradas.ToArray(), original.Timing);
            var playlistsPropostas = _playlistsDoInicio.Select(playlist => playlist.Id == playlistSalva.Id ? playlistSalva : playlist).ToList();
            if (original.Id == Guid.Empty) playlistsPropostas.Add(playlistSalva);
            if (!SalvarPlaylistsDoInicio(playlistsPropostas))
            {
                aviso.Text = "Não foi possível salvar as playlists.";
                return;
            }
            AtualizarLivesDoInicio();
            janela.Close();
        }));
        botoes.Children.Add(botaoExcluir);
        botoes.Children.Add(CriarBotao("Fechar", janela.Close));
        seletorDePlaylists.SelectionChanged += (_, _) =>
        {
            if (seletorDePlaylists.SelectedItem is not PlaylistDoInicio selecionada) return;
            botaoExcluir.IsEnabled = selecionada.Id != Guid.Empty;
            campoNome.Text = selecionada.Id == Guid.Empty ? "" : selecionada.Name;
            entradas.Clear();
            entradas.AddRange(selecionada.Entries);
            aviso.Text = "";
            AtualizarLinhas();
        };
        seletorDePlaylists.ItemsSource = new[] { novaPlaylist }.Concat(_playlistsDoInicio).ToArray();
        seletorDePlaylists.SelectedItem = _playlistsDoInicio.FirstOrDefault(playlist => playlist.Id == idSelecionado) ?? novaPlaylist;
        janela.ShowDialog();
    }
}
