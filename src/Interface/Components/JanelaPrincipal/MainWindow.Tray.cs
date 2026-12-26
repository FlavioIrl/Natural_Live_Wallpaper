using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private Forms.ContextMenuStrip CriarMenuDaBandeja()
    {
        var cores = new CoresDaBandeja(ThemeColors.ForDrawing("TrayBackgroundColor"),
            ThemeColors.OpaqueBrushColor("InputBrush"), ThemeColors.OpaqueBrushColor("Accent"));
        var fonteDoMenu = new Drawing.Font("Segoe UI", 9.5f);
        var espacamentoDosItens = new Forms.Padding(10, 3, 10, 3);
        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = cores.ToolStripDropDownBackground,
            ForeColor = ThemeColors.OpaqueBrushColor("TextBrush"),
            Font = fonteDoMenu,
            Renderer = new RenderizadorDaBandeja(cores)
        };
        menu.Disposed += (_, _) => fonteDoMenu.Dispose();

        Forms.ToolStripMenuItem CriarItem(string titulo, Action acao)
        {
            var item = new Forms.ToolStripMenuItem(titulo) { Padding = espacamentoDosItens };
            item.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, acao);
            return item;
        }

        var abrir = CriarItem("Abrir aplicativo", RestaurarDaBandeja);
        var pausar = CriarItem("Pausar live", AlternarPausaPelaBandeja);
        var parar = CriarItem("Remover wallpaper", PararWallpaper);
        var proximaFavorita = CriarItem("Próxima favorita", ReproduzirProximaFavoritaPelaBandeja);
        var proximaDaPlaylist = CriarItem("Próxima live da playlist", () => AvancarPlaylist());
        var qualidade = new Forms.ToolStripMenuItem("Opções de qualidade") { Padding = espacamentoDosItens };

        void ExibirOpcoesDaBandeja(IEnumerable<VideoQuality> opcoes)
        {
            var itensAnteriores = qualidade.DropDownItems.Cast<Forms.ToolStripItem>().ToArray();
            qualidade.DropDownItems.Clear();
            foreach (var item in itensAnteriores) item.Dispose();

            var qualidades = opcoes.Prepend(VideoQuality.Performance).Distinct()
                .OrderBy(ResolucaoDeVideo.Altura).ToArray();
            var ativa = _selecaoDeWallpaper?.Qualidade ?? QualidadeDeVideoSelecionada;
            if (!qualidades.Contains(ativa)) ativa = VideoQuality.Performance;
            foreach (var opcao in qualidades)
            {
                var item = CriarItem(Configuracoes.RotuloDaResolucao(opcao), () => DefinirQualidadePelaBandeja(opcao));
                item.Checked = opcao == ativa;
                qualidade.DropDownItems.Add(item);
            }
        }

        ExibirOpcoesDaBandeja([]);
        CancellationTokenSource? consultaDaBandeja = null;
        qualidade.DropDownOpening += async (_, _) =>
        {
            consultaDaBandeja?.Cancel();
            string? url = _selecaoDeWallpaper?.Live.Url;
            if (url is null || (url == _urlDaConsultaDeResolucao && _consultaDeResolucao is null))
            {
                ExibirOpcoesDaBandeja(Configuracoes.OpcoesDeResolucao.Select(opcao => opcao.Qualidade));
                return;
            }

            ExibirOpcoesDaBandeja([]);
            using var consulta = CancellationTokenSource.CreateLinkedTokenSource(_cancelamentoDoClima.Token);
            consultaDaBandeja = consulta;
            try
            {
                var (opcoes, _) = await ConsultarResolucoesDaFonteAsync(url, consulta.Token);
                if (!consulta.IsCancellationRequested && url == _selecaoDeWallpaper?.Live.Url)
                    ExibirOpcoesDaBandeja(opcoes);
            }
            finally
            {
                if (ReferenceEquals(consultaDaBandeja, consulta))
                    consultaDaBandeja = null;
            }
        };
        qualidade.DropDownClosed += (_, _) => consultaDaBandeja?.Cancel();

        if (qualidade.DropDown is Forms.ToolStripDropDownMenu menuDeQualidade)
        {
            menuDeQualidade.ShowImageMargin = false;
            menuDeQualidade.ShowCheckMargin = true;
            menuDeQualidade.Renderer = menu.Renderer;
            menuDeQualidade.BackColor = menu.BackColor;
            menuDeQualidade.Font = fonteDoMenu;
        }
        var atualizacoes = CriarItem("Verificar atualizações", () =>
        {
            RestaurarDaBandeja();
            _ = VerificarAtualizacoesAsync(manual: true);
        });
        var sair = CriarItem("Sair", () =>
        {
            _saidaSolicitada = true;
            Close();
        });

        menu.Items.AddRange([abrir, new Forms.ToolStripSeparator(), pausar, parar, proximaDaPlaylist, proximaFavorita, qualidade,
            new Forms.ToolStripSeparator(), atualizacoes, sair]);
        menu.Opening += (_, _) =>
        {
            pausar.Enabled = _sessaoDoWallpaper is not null;
            pausar.Text = _sessaoDoWallpaper?.IsManuallyPaused == true ? "Retomar live" : "Pausar live";
            parar.Enabled = Rodape.PodeParar;
            proximaFavorita.Enabled = ObterProximaFavorita() is not null;
            proximaDaPlaylist.Enabled = _playlistEmReproducao is not null;
        };
        return menu;
    }

    private VideoQuality QualidadeDeVideoSelecionada => Configuracoes.Resolucao;

    private void AlternarPausaPelaBandeja()
    {
        if (_sessaoDoWallpaper is not { } sessao) return;
        sessao.SetManualPause(!sessao.IsManuallyPaused);
        AtualizarAudioAmbiente(!sessao.IsManuallyPaused && sessao.GetVideoResolution() != null);
        if (sessao.IsManuallyPaused)
        {
            Rodape.Resolucao = "";
            Rodape.DescricaoDeDesempenho = null;
        }
        Rodape.MensagemDeStatus = sessao.IsManuallyPaused ? "Live pausada" :
            sessao.IsSuspended ? "Aguardando o wallpaper ficar visível" : "Retomando a live…";
        AtualizarAparenciaDaReproducao();
    }

    private CatalogItem? ObterProximaFavorita()
    {
        int indiceAtual = _liveDoWallpaper is null ? -1 : _livesDoCatalogo.IndexOf(_liveDoWallpaper);
        return _livesDoCatalogo.Skip(indiceAtual + 1).Concat(_livesDoCatalogo.Take(indiceAtual + 1))
            .FirstOrDefault(item => item != _liveDoWallpaper && item.IsOnline != false && _favoritas.Contains(item.Id));
    }

    private void ReproduzirProximaFavoritaPelaBandeja()
    {
        if (ObterProximaFavorita() is { } item) AplicarWallpaperSelecionado(item, pelaBandeja: true);
    }

    private void DefinirQualidadePelaBandeja(VideoQuality qualidade)
    {
        if (qualidade == VideoQuality.High && QualidadeDeVideoSelecionada != qualidade && !ConfirmarModo4K())
            return;

        try
        {
            if (_selecaoDeWallpaper is { } selecao && selecao.Qualidade != qualidade)
                IniciarWallpaper(selecao with { Qualidade = qualidade }, iniciarPausado: _sessaoDoWallpaper?.IsManuallyPaused == true);
        }
        catch (Exception erro) when (erro is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ExibirErroDeReproducaoNaBandeja("Não foi possível trocar a qualidade da live.");
            return;
        }

        Configuracoes.DefinirResolucaoPreferida(qualidade);
        SalvarSessao();
    }

    private void ExibirErroDeReproducaoNaBandeja(string mensagem)
    {
        Rodape.MensagemDeStatus = mensagem;
        _iconeDaBandeja.ShowBalloonTip(3000, "Natural Life Wallpaper", mensagem, Forms.ToolTipIcon.None);
    }

    private sealed class CoresDaBandeja(Drawing.Color fundo, Drawing.Color fundoDosCampos, Drawing.Color destaque)
        : Forms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => fundo;
        public override Drawing.Color MenuBorder => fundoDosCampos;
        public override Drawing.Color MenuItemBorder => fundoDosCampos;
        public override Drawing.Color MenuItemSelected => fundoDosCampos;
        public override Drawing.Color MenuItemPressedGradientBegin => fundoDosCampos;
        public override Drawing.Color MenuItemPressedGradientMiddle => fundoDosCampos;
        public override Drawing.Color MenuItemPressedGradientEnd => fundoDosCampos;
        public override Drawing.Color ImageMarginGradientBegin => fundo;
        public override Drawing.Color ImageMarginGradientMiddle => fundo;
        public override Drawing.Color ImageMarginGradientEnd => fundo;
        public override Drawing.Color SeparatorDark => fundoDosCampos;
        public override Drawing.Color SeparatorLight => fundoDosCampos;
        public override Drawing.Color CheckBackground => destaque;
        public override Drawing.Color CheckSelectedBackground => destaque;
        public override Drawing.Color CheckPressedBackground => destaque;
    }

    private sealed class RenderizadorDaBandeja(CoresDaBandeja cores) : Forms.ToolStripProfessionalRenderer(cores)
    {
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs evento)
        {
            evento.TextColor = ThemeColors.ForDrawing(evento.Item.Enabled ? "TrayEnabledTextColor" : "TrayDisabledTextColor");
            base.OnRenderItemText(evento);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs evento)
        {
            evento.ArrowColor = ThemeColors.ForDrawing("TrayArrowColor");
            base.OnRenderArrow(evento);
        }
    }
}
