using NAudio.Wave;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>Fonte de amostras mono 16 kHz (microfone ou loopback).</summary>
public interface IFonteAmostras
{
    /// <summary>Copia até <paramref name="destino"/>.Length amostras disponíveis; retorna quantas copiou.</summary>
    int Ler(Span<float> destino);
}

/// <summary>
/// Intercala duas fontes num WAV estéreo 16 bits seguindo um relógio externo.
/// O que uma fonte não entregou a tempo vira silêncio: os canais nunca se desalinham
/// (o loopback do Windows não entrega dados quando o sistema está em silêncio).
/// </summary>
public sealed class EscritorSincronizado
{
    public const int Taxa = 16_000;
    private const int AmostrasJanela = Taxa / 10; // 100 ms
    private const float LimiarAtividade = 0.01f;  // RMS ≈ -40 dBFS

    private readonly IFonteAmostras microfone;
    private readonly IFonteAmostras? sistema;
    private readonly Stream destino;
    private readonly float[] bufMic = new float[Taxa];
    private readonly float[] bufSis = new float[Taxa];
    private readonly byte[] intercalado = new byte[Taxa * 4];

    private int amostrasNaJanela;
    private double energiaSistemaJanela;

    public EscritorSincronizado(IFonteAmostras microfone, IFonteAmostras? sistema, Stream destino)
    {
        this.microfone = microfone;
        this.sistema = sistema;
        this.destino = destino;
    }

    public static WaveFormat Formato { get; } = new(Taxa, 16, 2);

    public long AmostrasEscritas { get; private set; }

    public long PreenchidoMicrofone { get; private set; }

    public long PreenchidoSistema { get; private set; }

    /// <summary>Janelas de 100 ms com som no canal do sistema (define reunião online ou presencial).</summary>
    public long JanelasSistemaComSom { get; private set; }

    public float PicoMicrofone { get; private set; }

    public float PicoSistema { get; private set; }

    /// <summary>Escreve até atingir <paramref name="alvoAmostras"/> no total.</summary>
    public void AvancarAte(long alvoAmostras)
    {
        while (AmostrasEscritas < alvoAmostras)
        {
            var n = (int)Math.Min(alvoAmostras - AmostrasEscritas, bufMic.Length);
            var lidosMic = microfone.Ler(bufMic.AsSpan(0, n));
            var lidosSis = sistema?.Ler(bufSis.AsSpan(0, n)) ?? 0;

            bufMic.AsSpan(lidosMic, n - lidosMic).Clear();
            bufSis.AsSpan(lidosSis, n - lidosSis).Clear();
            PreenchidoMicrofone += n - lidosMic;
            PreenchidoSistema += n - lidosSis;

            for (var i = 0; i < n; i++)
            {
                var m = Math.Clamp(bufMic[i], -1f, 1f);
                var s = Math.Clamp(bufSis[i], -1f, 1f);
                BitConverter.TryWriteBytes(intercalado.AsSpan(i * 4), (short)(m * short.MaxValue));
                BitConverter.TryWriteBytes(intercalado.AsSpan((i * 4) + 2), (short)(s * short.MaxValue));
                PicoMicrofone = Math.Max(PicoMicrofone, Math.Abs(m));
                PicoSistema = Math.Max(PicoSistema, Math.Abs(s));
                ContarAtividade(s);
            }

            destino.Write(intercalado, 0, n * 4);
            AmostrasEscritas += n;
        }
    }

    /// <summary>Lê e zera os picos desde a última chamada (para o medidor da tela).</summary>
    public (float Microfone, float Sistema) ConsumirPicos()
    {
        var picos = (PicoMicrofone, PicoSistema);
        PicoMicrofone = PicoSistema = 0;
        return picos;
    }

    private void ContarAtividade(float amostraSistema)
    {
        energiaSistemaJanela += amostraSistema * amostraSistema;
        if (++amostrasNaJanela < AmostrasJanela)
        {
            return;
        }

        if (Math.Sqrt(energiaSistemaJanela / amostrasNaJanela) > LimiarAtividade)
        {
            JanelasSistemaComSom++;
        }

        amostrasNaJanela = 0;
        energiaSistemaJanela = 0;
    }
}
