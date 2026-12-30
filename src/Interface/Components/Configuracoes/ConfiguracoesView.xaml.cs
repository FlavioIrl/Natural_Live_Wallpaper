using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Slider = System.Windows.Controls.Slider;
using UserControl = System.Windows.Controls.UserControl;

namespace NaturalLifeWallpaper;

public partial class ConfiguracoesView : UserControl
{
    private readonly List<Slider> _canais = [];
    private bool _suprimindoEventoDeResolucao;
    private readonly (VideoQuality Qualidade, string Rotulo)[] _todasAsOpcoesDeResolucao;
    internal event SelectionChangedEventHandler? PerfilAlterado, ResolucaoAlterada;
    internal event RoutedEventHandler? DesempenhoAlterado, EstabilizacaoAlterada, SuavizacaoAlterada, PreferenciaDoFirefoxAlterada;
    internal event RoutedEventHandler? RestauracaoDeVideoSolicitada, VerificacaoDeAtualizacoesSolicitada, SobreposicaoDoWallpaperAlterada;
    internal event Action<bool>? AlteracaoDaInicializacaoSolicitada;
    internal event Action<TimeOnly?, bool>? HorarioDaLiveSolicitado;
    internal event Action? LiveDoHistoricoAlterada;
    internal event EventHandler? ImagemAlterada, MisturaDeAudioAlterada, VolumeOriginalAlterado;
    internal event EventHandler? AudioCompartilhadoAlterado, SonsAmbientesAlterados, RestauracaoDoAudioSolicitada;

    public ConfiguracoesView()
    {
        InitializeComponent();
        _todasAsOpcoesDeResolucao = OpcoesDeResolucao.ToArray();
        SeletorDePerfil.SelectionChanged += (origem, evento) => PerfilAlterado?.Invoke(origem, evento);
        SeletorDeResolucao.SelectionChanged += (origem, evento) =>
        {
            if (!_suprimindoEventoDeResolucao) ResolucaoAlterada?.Invoke(origem, evento);
        };
        SeletorDeFps.SelectionChanged += (origem, evento) => DesempenhoAlterado?.Invoke(origem, evento);
        PausaAutomatica.Checked += (origem, evento) => DesempenhoAlterado?.Invoke(origem, evento);
        PausaAutomatica.Unchecked += (origem, evento) => DesempenhoAlterado?.Invoke(origem, evento);
        CaixaEstabilizar.Click += (origem, evento) => EstabilizacaoAlterada?.Invoke(origem, evento);
        CaixaSuavizarBordas.Checked += (origem, evento) => SuavizacaoAlterada?.Invoke(origem, evento);
        CaixaSuavizarBordas.Unchecked += (origem, evento) => SuavizacaoAlterada?.Invoke(origem, evento);
        CaixaUsarSessaoDoFirefox.Checked += (origem, evento) => PreferenciaDoFirefoxAlterada?.Invoke(origem, evento);
        CaixaUsarSessaoDoFirefox.Unchecked += (origem, evento) => PreferenciaDoFirefoxAlterada?.Invoke(origem, evento);
        SeletorDeLiveComHistorico.SelectionChanged += (_, _) => LiveDoHistoricoAlterada?.Invoke();

        CaixaAudioCompartilhado.Click += (_, _) => AudioCompartilhadoAlterado?.Invoke(this, EventArgs.Empty);
        ControleVolumeOriginal.ValueChanged += (_, _) => VolumeOriginalAlterado?.Invoke(this, EventArgs.Empty);
        CaixaSonsAmbientes.Click += (_, _) => SonsAmbientesAlterados?.Invoke(this, EventArgs.Empty);
        BotaoRestaurarSons.Click += (_, _) => RestauracaoDoAudioSolicitada?.Invoke(this, EventArgs.Empty);
        MontarCanaisDeSom();
    }

    internal VideoQuality Resolucao => SeletorDeResolucao.SelectedValue is VideoQuality qualidade
        ? qualidade : VideoQuality.Performance;

    internal VideoQuality ResolucaoPreferida { get; private set; } = VideoQuality.Performance;

    internal void DefinirResolucaoPreferida(VideoQuality qualidade)
    {
        ResolucaoPreferida = qualidade;
        SemNotificarMudancaDeResolucao(AtualizarResolucaoVisivel);
    }

    internal void ExibirResolucoesDisponiveis(
        IReadOnlyCollection<VideoQuality> resolucoesDisponiveis)
    {
        SemNotificarMudancaDeResolucao(() =>
        {
            SeletorDeResolucao.Items.Clear();

            foreach (var qualidade in resolucoesDisponiveis.Prepend(VideoQuality.Performance)
                         .Distinct().OrderBy(ResolucaoDeVideo.Altura))
            {
                SeletorDeResolucao.Items.Add(new ComboBoxItem
                {
                    Content = RotuloDaResolucao(qualidade),
                    Tag = qualidade
                });
            }

            AtualizarResolucaoVisivel();
        });
    }

    internal string RotuloDaResolucao(VideoQuality qualidade) =>
        _todasAsOpcoesDeResolucao.FirstOrDefault(opcao => opcao.Qualidade == qualidade).Rotulo ??
        $"{ResolucaoDeVideo.Altura(qualidade)}p";

    private void AtualizarResolucaoVisivel() =>
        SeletorDeResolucao.SelectedValue = OpcoesDeResolucao.Any(opcao => opcao.Qualidade == ResolucaoPreferida)
            ? ResolucaoPreferida
            : VideoQuality.Performance;

    internal IEnumerable<(VideoQuality Qualidade, string Rotulo)> OpcoesDeResolucao => SeletorDeResolucao.Items
        .Cast<ComboBoxItem>().Select(opcao => ((VideoQuality)opcao.Tag, opcao.Content.ToString()!));

    internal int QuadrosPorSegundo
    {
        get => int.TryParse(SeletorDeFps.SelectedValue as string, out int fps) ? fps : 0;
        set
        {
            SeletorDeFps.SelectedValue = value.ToString();
            if (SeletorDeFps.SelectedIndex < 0) SeletorDeFps.SelectedIndex = 0;
        }
    }

    internal string? PerfilDeVideo { get => SeletorDePerfil.SelectedValue as string; set => SeletorDePerfil.SelectedValue = value; }
    internal bool PausarQuandoCoberto { get => PausaAutomatica.IsChecked == true; set => PausaAutomatica.IsChecked = value; }
    internal bool Estabilizar { get => CaixaEstabilizar.IsChecked == true; set => CaixaEstabilizar.IsChecked = value; }
    internal bool SuavizarBordas { get => CaixaSuavizarBordas.IsChecked == true; set => CaixaSuavizarBordas.IsChecked = value; }
    internal bool UsarSessaoDoFirefox { get => CaixaUsarSessaoDoFirefox.IsChecked == true; set => CaixaUsarSessaoDoFirefox.IsChecked = value; }
    internal bool MostrarInformacoesDoWallpaper { get => CaixaMostrarInformacoes.IsChecked == true; set => CaixaMostrarInformacoes.IsChecked = value; }
    internal bool MostrarSacadaJaponesa { get => CaixaMostrarSacadaJaponesa.IsChecked == true; set => CaixaMostrarSacadaJaponesa.IsChecked = value; }

    internal CatalogItem? LiveDoHistorico => SeletorDeLiveComHistorico.SelectedItem as CatalogItem;

    internal void DefinirLivesComHistorico(CatalogItem[] lives)
    {
        string? id = LiveDoHistorico?.Id;
        SeletorDeLiveComHistorico.ItemsSource = lives;
        SeletorDeLiveComHistorico.SelectedValue = id;
    }

    internal void SelecionarLiveDoHistorico(string id) => SeletorDeLiveComHistorico.SelectedValue = id;

    internal void ExibirHorarioDaLive(TimeOnly? horario, string fuso)
    {
        HorarioEscolhido.IsChecked = horario.HasValue;
        HorarioAoVivo.IsChecked = !horario.HasValue;
        CampoHorarioDaLive.Text = (horario ?? TimeOnly.MinValue).ToString("HH:mm", CultureInfo.InvariantCulture);
        FusoDoHorarioDaLive.Text = fuso;
        AcoesDoHorarioDaLive.Visibility = LiveDoHistorico is null ? Visibility.Collapsed : Visibility.Visible;
        ExibirResultadoDoHorario(null);
    }

    private void AoAplicarHorarioDaLive(object origem, RoutedEventArgs evento) => SolicitarHorarioDaLive(reproduzir: false);

    private void AoReproduzirHorarioDaLive(object origem, RoutedEventArgs evento) => SolicitarHorarioDaLive(reproduzir: true);

    private void SolicitarHorarioDaLive(bool reproduzir)
    {
        TimeOnly? horario = null;
        if (HorarioEscolhido.IsChecked == true)
        {
            if (!TimeOnly.TryParseExact(CampoHorarioDaLive.Text.Trim(), ["H:mm", "HH:mm"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var escolhido))
            {
                ExibirResultadoDoHorario("Informe um horário entre 00:00 e 23:59.", erro: true);
                CampoHorarioDaLive.Focus();
                return;
            }
            horario = escolhido;
            CampoHorarioDaLive.Text = escolhido.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        HorarioDaLiveSolicitado?.Invoke(horario, reproduzir);
    }

    private void AoEditarHorario(object origem, RoutedEventArgs evento)
    {
        if (MensagemDoHorarioDaLive is not null) ExibirResultadoDoHorario(null);
    }

    internal void ExibirResultadoDoHorario(string? mensagem, bool erro = false)
    {
        MensagemDoHorarioDaLive.SetResourceReference(TextBlock.ForegroundProperty, erro ? "NoticeTextBrush" : "Muted");
        MensagemDoHorarioDaLive.Text = mensagem;
        MensagemDoHorarioDaLive.Visibility = string.IsNullOrEmpty(mensagem) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ExibirEstadoDoHorarioDaLive(string estado)
    {
        if (EstadoDoHorarioDaLive.Text != estado)
            EstadoDoHorarioDaLive.Text = estado;
        EstadoDoHorarioDaLive.Visibility = estado.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal int Brilho { get => (int)ControleBrilho.Value; set => ControleBrilho.Value = value; }
    internal int Contraste { get => (int)ControleContraste.Value; set => ControleContraste.Value = value; }
    internal int Saturacao { get => (int)ControleSaturacao.Value; set => ControleSaturacao.Value = value; }

    private void SemNotificarMudancaDeResolucao(Action definirSelecao)
    {
        _suprimindoEventoDeResolucao = true;
        try { definirSelecao(); }
        finally { _suprimindoEventoDeResolucao = false; }
    }

    internal void ExibirDescricaoDoPerfil(string texto, bool videoSegmentado)
    {
        DescricaoDoPerfil.Text = texto;
        AvisoDeVideoSegmentado.Visibility = videoSegmentado ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ExibirDesempenho(string texto) => IndicadorDeDesempenho.Text = texto;
    internal void DefinirVerificacaoDisponivel(bool disponivel) => BotaoVerificarAtualizacoes.IsEnabled = disponivel;
    internal void ExibirOpcaoDeInicializacao(bool ativada, bool podeAlterar = true, string mensagem = "")
    {
        IniciarComWindows.IsChecked = ativada;
        IniciarComWindows.IsEnabled = podeAlterar;
        MensagemDaInicializacao.Text = mensagem;
    }
    internal void AbrirQualidade() => AbasDeConfiguracoes.SelectedIndex = 1;
    internal void AbrirConfiguracoesDeSom()
    {
        AbasDeConfiguracoes.SelectedIndex = 0;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            PainelDeConfiguracaoDeAudio.BringIntoView();
            CaixaSonsAmbientes.Focus();
        }));
    }
    internal void AbrirConfiguracoesDoYouTube()
    {
        AbasDeConfiguracoes.SelectedIndex = 2;
        CaixaUsarSessaoDoFirefox.BringIntoView();
        CaixaUsarSessaoDoFirefox.Focus();
    }

    internal void RestaurarImagem()
    {
        Brilho = 0;
        Contraste = 5;
        Saturacao = 5;
    }

    internal bool UsaAudioCompartilhado { get => CaixaAudioCompartilhado.IsChecked == true; set => CaixaAudioCompartilhado.IsChecked = value; }
    internal bool SonsAmbientesAtivos { get => CaixaSonsAmbientes.IsChecked == true; set => CaixaSonsAmbientes.IsChecked = value; }
    internal int VolumeDaTransmissao { get => (int)ControleVolumeOriginal.Value; set => ControleVolumeOriginal.Value = value; }
    internal int QuantidadeDeCanais => _canais.Count;
    internal int[] LerMisturaDeAudio() => _canais.Select(controle => (int)controle.Value).ToArray();
    internal void DefinirMisturaDeAudio(int[] mistura)
    {
        for (int indice = 0; indice < mistura.Length; indice++)
            _canais[indice].Value = Math.Clamp(mistura[indice], 0, 100);
    }

    internal void ExibirSelecaoDeAudio(string? titulo, bool compartilhado)
    {
        CaixaAudioCompartilhado.IsEnabled = titulo is not null;
        BotaoRestaurarSons.Content = compartilhado ? "Usar sugestões desta live em todas" : "Restaurar sons desta live";
        TituloDoMixer.Text = titulo ?? "Aplique um wallpaper para ajustar os sons.";
        PainelDoAudioOriginal.Visibility = LinhasDoMixer.Visibility = BotaoRestaurarSons.Visibility =
            titulo is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ExibirEstadoDoAudioOriginal(bool volumeDisponivel, string texto)
    {
        ControleVolumeOriginal.IsEnabled = volumeDisponivel;
        EstadoDoAudioOriginal.Text = texto;
    }

    internal void ExibirErroDeAudio(string texto) => ErroDeAudio.Text = texto;

    private void MontarCanaisDeSom()
    {
        var linhas = new List<DockPanel>();
        foreach (var rotulo in new[] { "Chuva", "Vento", "Ondas", "Pássaros", "Trânsito distante", "Trilhos de trem", "Fogueira", "Cafeteria", "Trovão",
            "Grilos", "Riacho", "Corujas", "Chuva na janela", "Nevasca", "Folhas ao vento", "Máquina de café", "Máquinas industriais", "Trânsito próximo", "Lo-fi instrumental" })
        {
            var linha = new DockPanel { Margin = new Thickness(0,6,16,6) };
            var porcentagem = new TextBlock { Width = 50, TextAlignment = TextAlignment.Right, Text = "0%" };
            DockPanel.SetDock(porcentagem, Dock.Right);
            linha.Children.Add(porcentagem);
            linha.Children.Add(new TextBlock { Text = rotulo, Width = 148 });
            var controle = new Slider { Minimum = 0, Maximum = 100, IsSnapToTickEnabled = true, TickFrequency = 1, IsMoveToPointEnabled = true };
            AutomationProperties.SetName(controle, rotulo);
            controle.ValueChanged += (_, _) =>
            {
                porcentagem.Text = $"{controle.Value:0}%";
                MisturaDeAudioAlterada?.Invoke(this, EventArgs.Empty);
            };
            _canais.Add(controle);
            linha.Children.Add(controle);
            linhas.Add(linha);
        }

        // Os índices dos canais em ambient.json independem da ordem exibida.
        void AdicionarGrupo(string titulo, params int[] indices)
        {
            LinhasDoMixer.Children.Add(new TextBlock
            {
                Text = titulo, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 5),
                Foreground = (System.Windows.Media.Brush)FindResource("TextBrush")
            });
            var grade = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (int indice in indices) grade.Children.Add(linhas[indice]);
            LinhasDoMixer.Children.Add(grade);
        }
        AdicionarGrupo("Clima e água", 0, 12, 1, 13, 2, 10, 8, 14);
        AdicionarGrupo("Natureza", 3, 11, 9, 6);
        AdicionarGrupo("Cidade e música", 4, 17, 5, 16, 7, 15, 18);
    }

    private void AoClicarEmRestaurarVideo(object origem, RoutedEventArgs evento) => RestauracaoDeVideoSolicitada?.Invoke(origem, evento);
    private void AoClicarEmRestaurarImagem(object origem, RoutedEventArgs evento) => RestaurarImagem();
    private void AoAlterarAjusteDeImagem(object origem, RoutedPropertyChangedEventArgs<double> evento) =>
        ImagemAlterada?.Invoke(this, EventArgs.Empty);
    private void AoClicarEmVerificarAtualizacoes(object origem, RoutedEventArgs evento) => VerificacaoDeAtualizacoesSolicitada?.Invoke(origem, evento);
    private void AoClicarEmIniciarComWindows(object origem, RoutedEventArgs evento) =>
        AlteracaoDaInicializacaoSolicitada?.Invoke(IniciarComWindows.IsChecked == true);
    private void AoAlterarSobreposicaoDoWallpaper(object origem, RoutedEventArgs evento) => SobreposicaoDoWallpaperAlterada?.Invoke(origem, evento);
}
