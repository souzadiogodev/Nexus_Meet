using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>
/// Uma fonte WASAPI (microfone ou loopback) convertida em tempo real para mono 16 kHz float.
/// As amostras ficam num buffer até o gravador consumir.
/// </summary>
public sealed class FonteCaptura : IFonteAmostras, IDisposable
{
    private const int LimiteBufferSegundos = 30;

    private readonly WasapiRecorder captura;
    private readonly WdlResampler reamostrador = new();
    private readonly Queue<float> buffer = new();
    private readonly Lock trava = new();
    private readonly int taxaSaida;
    private float[] saidaTemp = [];
    private float[] monoTemp = [];

    private FonteCaptura(string nome, WasapiRecorder captura, int taxaSaida)
    {
        Nome = nome;
        this.captura = captura;
        this.taxaSaida = taxaSaida;
        Formato = captura.WaveFormat;

        reamostrador.SetMode(true, 2, false);
        reamostrador.SetFilterParms();
        reamostrador.SetFeedMode(true);
        reamostrador.SetRates(Formato.SampleRate, taxaSaida);

        captura.DataAvailable += AoReceberDados;
        captura.RecordingStopped += AoParar;
    }

    public string Nome { get; }

    public WaveFormat Formato { get; }

    /// <summary>Total de frames recebidos do dispositivo (na taxa original).</summary>
    public long FramesRecebidos { get; private set; }

    /// <summary>Amostras descartadas porque o buffer passou do limite (indica drift ou travamento).</summary>
    public long AmostrasDescartadas { get; private set; }

    public Exception? ErroCaptura { get; private set; }

    public TimeSpan TempoRecebido => TimeSpan.FromSeconds((double)FramesRecebidos / Formato.SampleRate);

    public static FonteCaptura Microfone(MMDevice dispositivo, int taxaSaida) =>
        new("Microfone", new WasapiRecorderBuilder().WithDevice(dispositivo).WithSharedMode().Build(), taxaSaida);

    public static FonteCaptura Sistema(MMDevice dispositivo, int taxaSaida) =>
        new("Sistema", new WasapiRecorderBuilder().WithDevice(dispositivo).WithLoopbackCapture().WithSharedMode().Build(), taxaSaida);

    public void Iniciar() => captura.StartRecording();

    public void Parar() => captura.StopRecording();

    /// <summary>Copia até <paramref name="destino"/>.Length amostras do buffer. Retorna quantas copiou.</summary>
    public int Ler(Span<float> destino)
    {
        lock (trava)
        {
            var n = Math.Min(destino.Length, buffer.Count);
            for (var i = 0; i < n; i++)
            {
                destino[i] = buffer.Dequeue();
            }

            return n;
        }
    }

    public int Disponiveis
    {
        get
        {
            lock (trava)
            {
                return buffer.Count;
            }
        }
    }

    public void Dispose()
    {
        captura.DataAvailable -= AoReceberDados;
        captura.RecordingStopped -= AoParar;
        captura.Dispose();
    }

    private void AoParar(object? remetente, StoppedEventArgs e) => ErroCaptura = e.Exception;

    private void AoReceberDados(ReadOnlySpan<byte> dados, AudioClientBufferFlags flags, long posicaoDispositivo, long posicaoQpc)
    {
        if (dados.IsEmpty)
        {
            return;
        }

        // Reaproveita buffers: este método roda a cada ~10 ms e não deve gerar lixo para o GC
        var frames = dados.Length / Formato.BlockAlign;
        if (monoTemp.Length < frames)
        {
            monoTemp = new float[frames];
        }

        var mono = monoTemp.AsSpan(0, frames);
        if (flags.HasFlag(AudioClientBufferFlags.Silent))
        {
            mono.Clear();
        }
        else
        {
            DecodificarMono(dados, Formato, mono);
        }

        FramesRecebidos += mono.Length;

        var entradaNecessaria = reamostrador.ResamplePrepare(mono.Length, 1, out var entrada);
        mono[..Math.Min(mono.Length, entradaNecessaria)].CopyTo(entrada);

        var maxSaida = (int)((long)mono.Length * taxaSaida / Formato.SampleRate) + 16;
        if (saidaTemp.Length < maxSaida)
        {
            saidaTemp = new float[maxSaida];
        }

        var geradas = reamostrador.ResampleOut(saidaTemp, entradaNecessaria, maxSaida, 1);

        lock (trava)
        {
            for (var i = 0; i < geradas; i++)
            {
                buffer.Enqueue(saidaTemp[i]);
            }

            var limite = taxaSaida * LimiteBufferSegundos;
            while (buffer.Count > limite)
            {
                buffer.Dequeue();
                AmostrasDescartadas++;
            }
        }
    }

    /// <summary>Converte o buffer do dispositivo (float 32 ou PCM 16/24/32, N canais) em mono float, sem alocar.</summary>
    public static void DecodificarMono(ReadOnlySpan<byte> dados, WaveFormat formato, Span<float> saida)
    {
        ArgumentNullException.ThrowIfNull(formato);
        var canais = formato.Channels;
        var bytesPorAmostra = formato.BitsPerSample / 8;
        var frames = Math.Min(dados.Length / (bytesPorAmostra * canais), saida.Length);
        var ehFloat = formato.Encoding == WaveFormatEncoding.IeeeFloat
            || (formato is WaveFormatExtensible ext && ext.SubFormat == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);

        for (var f = 0; f < frames; f++)
        {
            float soma = 0;
            for (var c = 0; c < canais; c++)
            {
                var pos = ((f * canais) + c) * bytesPorAmostra;
                var amostra = dados.Slice(pos, bytesPorAmostra);
                soma += (ehFloat, bytesPorAmostra) switch
                {
                    (true, 4) => BitConverter.ToSingle(amostra),
                    (false, 2) => BitConverter.ToInt16(amostra) / 32768f,
                    (false, 3) => ((amostra[2] << 24) | (amostra[1] << 16) | (amostra[0] << 8)) / 2147483648f,
                    (false, 4) => BitConverter.ToInt32(amostra) / 2147483648f,
                    _ => throw new NotSupportedException($"Formato de áudio não suportado: {formato}"),
                };
            }

            saida[f] = soma / canais;
        }
    }
}
