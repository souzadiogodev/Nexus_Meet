using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>Bloco de áudio mono 16 kHz gravado num arquivo temporário.</summary>
/// <param name="Arquivo">WAV temporário; quem consome deve apagar.</param>
/// <param name="Inicio">Posição do bloco no áudio original.</param>
/// <param name="TemSom">Alguma janela de 100 ms acima do limiar de silêncio.</param>
public sealed record BlocoAudio(string Arquivo, TimeSpan Inicio, TimeSpan Duracao, bool TemSom);

/// <summary>Converte áudio para WAV PCM 16 kHz, 16 bits, mono (formato exigido pelo Whisper).</summary>
public static class ConversorAudio
{
    public const int TaxaWhisper = 16_000;

    /// <summary>RMS abaixo disso (≈ -45 dBFS) é considerado silêncio.</summary>
    public const float LimiarSilencio = 0.006f;

    private const int AmostrasJanela = TaxaWhisper / 10; // 100 ms

    /// <summary>
    /// Converte o arquivo inteiro para memória. Uso restrito a áudios curtos (console da Fase 0);
    /// o app usa <see cref="DividirEmBlocos"/>, que tem memória limitada.
    /// </summary>
    public static (MemoryStream Wav, TimeSpan Duracao, int CanaisOriginais) Converter(FileInfo audio, int? canal)
    {
        ArgumentNullException.ThrowIfNull(audio);
        using var leitor = new AudioFileReader(audio.FullName);
        var fonte = MontarFonte(leitor, canal);
        var saida = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(saida, fonte.ToWaveProvider16());
        saida.Position = 0;
        return (saida, leitor.TotalTime, leitor.WaveFormat.Channels);
    }

    /// <summary>
    /// Lê um canal em fluxo e grava blocos de até <paramref name="tamanhoMaximo"/> em arquivos temporários,
    /// cortando de preferência num trecho de silêncio para não partir palavras.
    /// A memória usada não depende da duração do áudio (só a janela atual fica em memória).
    /// </summary>
    /// <param name="canal">1 ou 2 para um canal; <c>null</c> mistura (ou usa o único canal de áudio mono).</param>
    public static IEnumerable<BlocoAudio> DividirEmBlocos(string caminho, int? canal, string pastaTemporaria, TimeSpan tamanhoMaximo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminho);
        if (tamanhoMaximo < TimeSpan.FromSeconds(1))
        {
            throw new ArgumentOutOfRangeException(nameof(tamanhoMaximo), "Bloco mínimo: 1 segundo.");
        }

        return Dividir(caminho, canal, pastaTemporaria, tamanhoMaximo);
    }

    private static IEnumerable<BlocoAudio> Dividir(string caminho, int? canal, string pastaTemporaria, TimeSpan tamanhoMaximo)
    {
        using var leitor = new AudioFileReader(caminho);
        var fonte = MontarFonte(leitor, leitor.WaveFormat.Channels == 1 ? null : canal);

        var maximo = (long)(tamanhoMaximo.TotalSeconds * TaxaWhisper);
        var inicioBusca = maximo - Math.Min(maximo / 4, 15L * TaxaWhisper); // procura silêncio nos últimos 15 s
        var janela = new float[AmostrasJanela];
        long posicao = 0;
        var numero = 0;

        while (true)
        {
            var arquivo = Path.Combine(pastaTemporaria, $"bloco-{numero++:D4}.wav");
            var inicio = posicao;
            var temSom = false;
            long noBloco = 0;
            var fim = false;

            using (var escritor = new WaveFileWriter(arquivo, new WaveFormat(TaxaWhisper, 16, 1)))
            {
                while (noBloco < maximo)
                {
                    var lidas = fonte.Read(janela.AsSpan());
                    if (lidas == 0)
                    {
                        fim = true;
                        break;
                    }

                    escritor.WriteSamples(janela, 0, lidas);
                    noBloco += lidas;
                    var silencio = Rms(janela.AsSpan(0, lidas)) <= LimiarSilencio;
                    temSom |= !silencio;

                    if (silencio && noBloco >= inicioBusca)
                    {
                        break; // corta no silêncio
                    }
                }
            }

            posicao += noBloco;
            if (noBloco == 0)
            {
                File.Delete(arquivo);
                yield break;
            }

            yield return new BlocoAudio(arquivo, Tempo(inicio), Tempo(noBloco), temSom);
            if (fim)
            {
                yield break;
            }
        }
    }

    private static ISampleProvider MontarFonte(AudioFileReader leitor, int? canal)
    {
        var canais = leitor.WaveFormat.Channels;
        if (canal is not null && canal > canais)
        {
            throw new InvalidOperationException($"O áudio tem {canais} canal(is); não existe o canal {canal}.");
        }

        ISampleProvider fonte = (canais, canal) switch
        {
            (1, _) => leitor,
            (_, null) => MisturarCanais(leitor, canais),
            (_, int c) => ExtrairCanal(leitor, c - 1),
        };

        return fonte.WaveFormat.SampleRate == TaxaWhisper ? fonte : new WdlResamplingSampleProvider(fonte, TaxaWhisper);
    }

    private static double Rms(ReadOnlySpan<float> amostras)
    {
        double soma = 0;
        foreach (var a in amostras)
        {
            soma += a * a;
        }

        return amostras.IsEmpty ? 0 : Math.Sqrt(soma / amostras.Length);
    }

    private static TimeSpan Tempo(long amostras) => TimeSpan.FromSeconds((double)amostras / TaxaWhisper);

    private static MultiplexingSampleProvider ExtrairCanal(ISampleProvider fonte, int indice)
    {
        var mux = new MultiplexingSampleProvider([fonte], 1);
        mux.ConnectInputToOutput(indice, 0);
        return mux;
    }

    private static StereoToMonoSampleProvider MisturarCanais(ISampleProvider fonte, int canais)
    {
        if (canais == 2)
        {
            return new StereoToMonoSampleProvider(fonte) { LeftVolume = 0.5f, RightVolume = 0.5f };
        }

        throw new NotSupportedException($"Áudio com {canais} canais: escolha um canal.");
    }
}
