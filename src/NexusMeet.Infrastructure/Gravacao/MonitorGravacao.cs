using NexusMeet.Core.Abstractions;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Gravacao;

/// <summary>O que a tela precisa avisar durante uma gravação (RN27).</summary>
public enum AvisoGravacao
{
    Nenhum,

    /// <summary>Os dois canais estão em silêncio há <see cref="ConfigAvisosGravacao.SilencioAviso"/>.</summary>
    Silencio,

    /// <summary>Voltou a ter som depois de um aviso de silêncio.</summary>
    SilencioTerminou,

    /// <summary>Silêncio por <see cref="ConfigAvisosGravacao.SilencioParada"/>: a reunião provavelmente acabou.</summary>
    PararPorSilencio,

    /// <summary>A gravação passou de mais uma marca de tempo (reunião esquecida ligada?).</summary>
    Lembrete,
}

/// <summary>Tempos dos avisos; <see cref="TimeSpan.Zero"/> desliga o aviso.</summary>
public sealed record ConfigAvisosGravacao(TimeSpan SilencioAviso, TimeSpan SilencioParada, TimeSpan PrimeiroLembrete, TimeSpan IntervaloLembrete)
{
    public static ConfigAvisosGravacao De(OpcoesAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        var aviso = Minutos(audio.MinutosSilencioAviso, 120);
        var parada = Minutos(audio.MinutosSilencioParar, 240);
        if (parada > TimeSpan.Zero && aviso > parada)
        {
            aviso = parada; // avisar depois de parar não faz sentido
        }

        var primeiro = TimeSpan.FromHours(Math.Clamp(audio.HorasLembreteGravacao, 0, 16));
        return new ConfigAvisosGravacao(aviso, parada, primeiro, primeiro > TimeSpan.Zero ? TimeSpan.FromHours(1) : TimeSpan.Zero);
    }

    private static TimeSpan Minutos(int valor, int maximo) => TimeSpan.FromMinutes(Math.Clamp(valor, 0, maximo));
}

/// <summary>
/// Acompanha os níveis de áudio (a cada ~250 ms) e decide quando avisar. Sem relógio próprio nem tela:
/// recebe o tempo da gravação, o que deixa a regra testável.
/// </summary>
/// <remarks>
/// Silêncio é medido em janelas de 30 s: a janela conta como silenciosa se menos de 10% das leituras
/// tiveram som em algum dos canais. Assim um clique de teclado ou um ruído isolado não zera a contagem,
/// mas alguns segundos de fala, sim.
/// </remarks>
public sealed class MonitorGravacao(ConfigAvisosGravacao config)
{
    /// <summary>Pico do microfone abaixo disso (≈ -30 dBFS) é ruído de fundo, não fala.</summary>
    public const float LimiarMicrofone = 0.03f;

    /// <summary>Pico do sistema abaixo disso (≈ -40 dBFS) é silêncio (o loopback costuma entregar zero).</summary>
    public const float LimiarSistema = 0.01f;

    public static readonly TimeSpan Janela = TimeSpan.FromSeconds(30);
    private const double FracaoMinimaComSom = 0.1;

    private TimeSpan inicioJanela;
    private int leituras;
    private int leiturasComSom;
    private TimeSpan? inicioSilencio;
    private TimeSpan fimUltimaJanela;
    private bool avisouSilencio;
    private bool pediuParada;
    private TimeSpan? proximoLembrete = config.PrimeiroLembrete > TimeSpan.Zero ? config.PrimeiroLembrete : null;

    /// <summary>Há quanto tempo os dois canais estão em silêncio (contado em janelas fechadas).</summary>
    public TimeSpan Silencio => inicioSilencio is { } inicio ? fimUltimaJanela - inicio : TimeSpan.Zero;

    /// <summary>Registra uma leitura de níveis no instante <paramref name="agora"/> da gravação.</summary>
    public AvisoGravacao Registrar(TimeSpan agora, NiveisAudio niveis)
    {
        ArgumentNullException.ThrowIfNull(niveis);
        leituras++;
        if (niveis.Microfone >= LimiarMicrofone || niveis.Sistema >= LimiarSistema)
        {
            leiturasComSom++;
        }

        if (agora - inicioJanela >= Janela && FecharJanela(agora) is { } aviso)
        {
            return aviso;
        }

        if (proximoLembrete is { } lembrete && agora >= lembrete)
        {
            proximoLembrete = config.IntervaloLembrete > TimeSpan.Zero ? lembrete + config.IntervaloLembrete : null;
            return AvisoGravacao.Lembrete;
        }

        return AvisoGravacao.Nenhum;
    }

    private AvisoGravacao? FecharJanela(TimeSpan agora)
    {
        var silenciosa = leiturasComSom < leituras * FracaoMinimaComSom;
        var inicio = inicioJanela;
        inicioJanela = agora;
        fimUltimaJanela = agora;
        leituras = leiturasComSom = 0;

        if (!silenciosa)
        {
            inicioSilencio = null;
            pediuParada = false;
            if (avisouSilencio)
            {
                avisouSilencio = false;
                return AvisoGravacao.SilencioTerminou;
            }

            return null;
        }

        inicioSilencio ??= inicio;
        if (config.SilencioParada > TimeSpan.Zero && Silencio >= config.SilencioParada && !pediuParada)
        {
            pediuParada = true;
            return AvisoGravacao.PararPorSilencio;
        }

        if (config.SilencioAviso > TimeSpan.Zero && Silencio >= config.SilencioAviso && !avisouSilencio)
        {
            avisouSilencio = true;
            return AvisoGravacao.Silencio;
        }

        return null;
    }
}
