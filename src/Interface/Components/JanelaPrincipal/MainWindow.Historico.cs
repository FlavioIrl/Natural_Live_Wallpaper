namespace NaturalLifeWallpaper;

public partial class MainWindow
{
    private Dictionary<string, TimeOnly> _horariosDasLives = new(StringComparer.Ordinal);

    private static bool PodeConsultarHistorico(CatalogItem live) =>
        !live.IsVideo && YoutubeDvrStream.Supports(live.Url);

    private static bool ConsultarFusoDaLive(CatalogItem live, out TimeZoneInfo fuso)
    {
        if (live.TimeZone is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var encontrado))
        {
            fuso = encontrado;
            return true;
        }

        fuso = TimeZoneInfo.Local;
        return false;
    }

    private static TimeZoneInfo ObterFusoDoHistorico(CatalogItem live)
    {
        ConsultarFusoDaLive(live, out var fuso);
        return fuso;
    }

    private TimeOnly? ObterHorarioDaLive(CatalogItem live) =>
        PodeConsultarHistorico(live) && _horariosDasLives.TryGetValue(live.Id, out var horario) ? horario : null;

    private void AtualizarSelecaoDoHistorico()
    {
        var live = Configuracoes.LiveDoHistorico;
        Configuracoes.ExibirHorarioDaLive(live is null ? null : ObterHorarioDaLive(live),
            live is null ? "" : RotuloDoFusoDoHistorico(live));
        AtualizarEstadoDoHistorico();
    }

    private static string RotuloDoFusoDoHistorico(CatalogItem live) => !ConsultarFusoDaLive(live, out var fuso)
        ? "Hora do computador"
        : fuso.Id is "Asia/Tokyo" or "Tokyo Standard Time" ? "Horário do Japão" : "Horário da câmera";

    private void AoSolicitarHorarioDaLive(TimeOnly? horario, bool reproduzir)
    {
        if (Configuracoes.LiveDoHistorico is not { } live || !PodeConsultarHistorico(live)) return;

        if (!SalvarHorarioDaLive(live, horario))
        {
            Configuracoes.ExibirResultadoDoHorario("Não foi possível salvar o horário.", erro: true);
            return;
        }

        if (reproduzir) AplicarWallpaperSelecionado(live);
        else Configuracoes.ExibirResultadoDoHorario("Escolha salva para a próxima reprodução.");
    }

    private void AoAplicarHorarioDoInicio(TimeOnly? horario)
    {
        if (LiveDosDetalhes is not { } live || !PodeConsultarHistorico(live)) return;

        bool salvo = SalvarHorarioDaLive(live, horario);
        Inicio.ExibirResultadoDoHorario(salvo ? "Escolha salva para a próxima reprodução."
            : "Não foi possível salvar o horário.", erro: !salvo);
    }

    private bool SalvarHorarioDaLive(CatalogItem live, TimeOnly? horario)
    {
        if (ObterHorarioDaLive(live) == horario) return true;
        var horariosAnteriores = _horariosDasLives;
        var preferencias = new Dictionary<string, TimeOnly>(_horariosDasLives, StringComparer.Ordinal);
        if (horario is { } escolhido) preferencias[live.Id] = escolhido;
        else preferencias.Remove(live.Id);
        _horariosDasLives = preferencias;
        if (!SalvarSessao())
        {
            _horariosDasLives = horariosAnteriores;
            return false;
        }

        AtualizarHorarioDoInicio();
        if (Configuracoes.LiveDoHistorico?.Id == live.Id) AtualizarSelecaoDoHistorico();
        return true;
    }

    private void AtualizarHorarioDoInicio()
    {
        if (LiveDosDetalhes is { } live && PodeConsultarHistorico(live))
            Inicio.ExibirHorario(live.Id, ObterHorarioDaLive(live), RotuloDoFusoDoHistorico(live));
        else
            Inicio.ExibirHorario(null, null, "");
    }

    private void AtualizarEstadoDoHistorico()
    {
        if (Configuracoes.LiveDoHistorico is not { } live)
        {
            Configuracoes.ExibirEstadoDoHorarioDaLive("");
            return;
        }

        string estado = "";
        if (_liveDoWallpaper?.Id == live.Id && _sessaoDoWallpaper is { } sessao)
        {
            estado = sessao switch
            {
                { AvisoDoHorario: { } aviso } => aviso,
                { IsSuspended: true } => "Pausada. Aguardando o wallpaper ficar visível ou a retomada pela bandeja.",
                { HorarioEmReproducao: { } trecho } =>
                    $"Imagem de {TimeZoneInfo.ConvertTime(trecho, ObterFusoDoHistorico(live)):dd/MM 'às' HH:mm}",
                { HorarioSolicitado: { } solicitado } => $"Aguardando o trecho das {solicitado:HH\\:mm}.",
                _ => _wallpaperPronto ? "Reproduzindo ao vivo." : "Conectando à live…"
            };
        }
        Configuracoes.ExibirEstadoDoHorarioDaLive(estado);
    }
}
