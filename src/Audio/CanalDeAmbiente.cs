using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace NaturalLifeWallpaper;

internal sealed class CanalDeAmbiente : IDisposable
{
    private const int TaxaDeAmostragem = 44100;
    private const int Canais = 2;
    private const int AmostrasPorSegundo = TaxaDeAmostragem * Canais;
    private const int JanelaDaTransicao = 3 * AmostrasPorSegundo;
    internal static WaveFormat Formato { get; } = WaveFormat.CreateIeeeFloatWaveFormat(TaxaDeAmostragem, Canais);

    private readonly string[] _arquivos;
    private Faixa _atual;
    private int _indiceAtual;
    private Faixa? _proxima;
    private int _indiceDaProxima;
    private int _amostrasRestantes;
    private int _amostrasDaTransicao;
    private float[] _amostrasDaProxima = [];

    internal CanalDeAmbiente(string nome)
    {
        string prefixo = Path.Combine(AppContext.BaseDirectory, "Assets", nome);
        _arquivos = [prefixo + ".ogg", .. new[] { prefixo + "-a.ogg", prefixo + "-b.ogg" }.Where(File.Exists)];
        _indiceAtual = Random.Shared.Next(_arquivos.Length);
        _atual = new Faixa(_arquivos[_indiceAtual], repetir: _arquivos.Length == 1);
        _amostrasRestantes = _atual.Duracao;
    }

    internal int Read(float[] destino, int inicio, int quantidade)
    {
        if (_arquivos.Length == 1)
            return _atual.Fonte.Read(destino, inicio, quantidade);

        int preenchidas = 0;
        while (preenchidas < quantidade)
        {
            int alvo = inicio + preenchidas;
            if (_proxima is null && _amostrasRestantes <= JanelaDaTransicao)
            {
                _indiceDaProxima = Random.Shared.Next(_arquivos.Length - 1);
                if (_indiceDaProxima >= _indiceAtual) _indiceDaProxima++;
                _proxima = new Faixa(_arquivos[_indiceDaProxima], repetir: false);
                _amostrasDaTransicao = Math.Min(_amostrasRestantes, _proxima.Duracao / (2 * Canais) * Canais);
            }

            int ateSobreposicao = _amostrasRestantes - (_proxima is null ? JanelaDaTransicao : _amostrasDaTransicao);
            if (ateSobreposicao > 0)
            {
                int bloco = Math.Min(quantidade - preenchidas, ateSobreposicao);
                LerBloco(_atual.Fonte, destino, alvo, bloco);
                preenchidas += bloco;
                _amostrasRestantes -= bloco;
                continue;
            }

            var proxima = _proxima!;
            int sobreposicao = Math.Min(quantidade - preenchidas, _amostrasRestantes);
            LerBloco(_atual.Fonte, destino, alvo, sobreposicao);
            if (_amostrasDaProxima.Length < sobreposicao)
                _amostrasDaProxima = new float[sobreposicao];
            LerBloco(proxima.Fonte, _amostrasDaProxima, 0, sobreposicao);

            int jaMisturadas = _amostrasDaTransicao - _amostrasRestantes;
            for (int i = 0; i < sobreposicao; i++)
            {
                float progresso = (float)((jaMisturadas + i) / Canais) / (_amostrasDaTransicao / Canais);
                destino[alvo + i] = destino[alvo + i] * MathF.Sqrt(1 - progresso) + _amostrasDaProxima[i] * MathF.Sqrt(progresso);
            }
            preenchidas += sobreposicao;
            _amostrasRestantes -= sobreposicao;
            if (_amostrasRestantes != 0) continue;

            _atual.Dispose();
            _atual = proxima;
            _indiceAtual = _indiceDaProxima;
            _amostrasRestantes = _atual.Duracao - _amostrasDaTransicao;
            _proxima = null;
        }
        return preenchidas;
    }

    private static void LerBloco(ISampleProvider fonte, float[] destino, int inicio, int quantidade)
    {
        int lidas = fonte.Read(destino, inicio, quantidade);
        if (lidas < quantidade)
            Array.Clear(destino, inicio + lidas, quantidade - lidas);
    }

    public void Dispose()
    {
        _atual.Dispose();
        _proxima?.Dispose();
    }

    private sealed class Faixa : ISampleProvider, IDisposable
    {
        private readonly VorbisReader _leitor;
        private readonly bool _repetir;
        public WaveFormat WaveFormat { get; }
        internal ISampleProvider Fonte { get; }
        internal int Duracao { get; }

        internal Faixa(string arquivo, bool repetir)
        {
            _leitor = new VorbisReader(arquivo);
            _repetir = repetir;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(_leitor.SampleRate, _leitor.Channels);
            ISampleProvider stereo = _leitor.Channels == 1 ? new MonoToStereoSampleProvider(this) : this;
            Fonte = _leitor.SampleRate == TaxaDeAmostragem ? stereo : new WdlResamplingSampleProvider(stereo, TaxaDeAmostragem);
            if (repetir) return;

            long quadros = _leitor.TotalSamples;
            long duracaoDoTrecho = Math.Min(quadros, (long)_leitor.SampleRate * Random.Shared.Next(25, 34));
            if (duracaoDoTrecho == 0)
            {
                _leitor.Dispose();
                throw new InvalidDataException("A gravação ambiente está vazia.");
            }
            if (quadros > duracaoDoTrecho)
                _leitor.SamplePosition = Random.Shared.NextInt64(quadros - duracaoDoTrecho + 1);
            Duracao = Math.Max(Canais, (int)((double)duracaoDoTrecho / _leitor.SampleRate * TaxaDeAmostragem) * Canais);
        }

        public int Read(float[] destino, int inicio, int quantidade)
        {
            if (!_repetir) return _leitor.ReadSamples(destino, inicio, quantidade);

            int lidas = 0;
            while (lidas < quantidade)
            {
                int mais = _leitor.ReadSamples(destino, inicio + lidas, quantidade - lidas);
                if (mais == 0)
                {
                    _leitor.SamplePosition = 0;
                    mais = _leitor.ReadSamples(destino, inicio + lidas, quantidade - lidas);
                    if (mais == 0) break;
                }
                lidas += mais;
            }
            return lidas;
        }

        public void Dispose() => _leitor.Dispose();
    }
}
