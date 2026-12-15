using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NexusMeet.Tools.ValidacaoWhisper;

/// <summary>Converte qualquer áudio suportado para WAV PCM 16 kHz, 16 bits, mono (formato exigido pelo Whisper).</summary>
internal static class ConversorAudio
{
    public const int TaxaWhisper = 16_000;

    /// <summary>Converte para um <see cref="MemoryStream"/> pronto para o Whisper.</summary>
    /// <param name="audio">Arquivo de entrada.</param>
    /// <param name="canal">1 ou 2 para extrair um canal; <c>null</c> mistura todos.</param>
    /// <returns>O WAV convertido e a duração do áudio.</returns>
    public static (MemoryStream Wav, TimeSpan Duracao, int CanaisOriginais) Converter(FileInfo audio, int? canal)
    {
        using var leitor = new AudioFileReader(audio.FullName);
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

        if (fonte.WaveFormat.SampleRate != TaxaWhisper)
        {
            fonte = new WdlResamplingSampleProvider(fonte, TaxaWhisper);
        }

        var saida = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(saida, fonte.ToWaveProvider16());
        saida.Position = 0;
        return (saida, leitor.TotalTime, canais);
    }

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

        throw new NotSupportedException($"Áudio com {canais} canais: use --canal para escolher um.");
    }
}
