using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>
/// Grava microfone (canal 1) e áudio do sistema (canal 2) com WASAPI, em WAV 16 kHz / 16 bits / estéreo.
/// Validado na Fase 0 (tools/ValidacaoGravacao). Impede a suspensão do Windows enquanto grava.
/// </summary>
public sealed partial class GravadorNAudio : IGravador
{
    private static readonly TimeSpan Margem = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan IntervaloFlush = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan IntervaloNiveis = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MinimoSistemaComSom = TimeSpan.FromSeconds(1);

    private readonly OpcoesAudio opcoes;
    private readonly ILogger<GravadorNAudio> log;
    private readonly Lock trava = new();

    private Sessao? sessao;

    public GravadorNAudio(IOptions<OpcoesNexusMeet> opcoes, ILogger<GravadorNAudio> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.opcoes = opcoes.Value.Audio;
        this.log = log;
    }

    public event EventHandler<NiveisAudio>? NiveisAlterados;

    public bool Gravando
    {
        get
        {
            lock (trava)
            {
                return sessao is not null;
            }
        }
    }

    public Task IniciarAsync(string caminhoAudio, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoAudio);
        lock (trava)
        {
            if (sessao is not null)
            {
                throw new RegraNegocioException("RN04", "Já existe uma gravação ativa nesta máquina.");
            }

            sessao = Sessao.Abrir(caminhoAudio, opcoes, this);
        }

        LogIniciada(log, sessao.TemSistema);
        return Task.CompletedTask;
    }

    public async Task<ResultadoGravacao> PararAsync(CancellationToken ct)
    {
        Sessao atual;
        lock (trava)
        {
            atual = sessao ?? throw new InvalidOperationException("Nenhuma gravação ativa.");
            sessao = null;
        }

        var (duracao, sistemaComSom, falha) = await Task.Run(atual.Encerrar, ct);
        if (falha is not null)
        {
            LogFalha(log, falha.GetType().Name);
            throw new IOException("A gravação foi interrompida por uma falha no dispositivo de áudio. O áudio salvo até aqui foi mantido.", falha);
        }

        var info = await ArquivoWav.CalcularInfoAsync(atual.Caminho, ct);
        LogEncerrada(log, duracao.TotalSeconds);
        return new ResultadoGravacao(info, duracao, sistemaComSom);
    }

    public async ValueTask DisposeAsync()
    {
        Sessao? atual;
        lock (trava)
        {
            atual = sessao;
            sessao = null;
        }

        if (atual is not null)
        {
            await Task.Run(atual.Encerrar).ConfigureAwait(false);
        }
    }

    private void EmitirNiveis(float mic, float sis) => NiveisAlterados?.Invoke(this, new NiveisAudio(mic, sis));

    /// <summary>Uma gravação em andamento: dispositivos, arquivo e a thread que escreve.</summary>
    private sealed class Sessao : IDisposable
    {
        private readonly FonteCaptura microfone;
        private readonly FonteCaptura? sistema;
        private readonly WaveFileWriter arquivo;
        private readonly EscritorSincronizado escritor;
        private readonly GravadorNAudio dono;
        private readonly Thread thread;
        private readonly ManualResetEventSlim parar = new();
        private readonly Stopwatch relogio = new();
        private Exception? falha;
        private bool descartada;

        private Sessao(string caminho, FonteCaptura microfone, FonteCaptura? sistema, GravadorNAudio dono)
        {
            Caminho = caminho;
            this.microfone = microfone;
            this.sistema = sistema;
            this.dono = dono;
            arquivo = new WaveFileWriter(caminho, EscritorSincronizado.Formato);
            escritor = new EscritorSincronizado(microfone, sistema, arquivo);
            thread = new Thread(Laco) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "NexusMeet.Gravacao" };
        }

        public string Caminho { get; }

        public bool TemSistema => sistema is not null;

        public static Sessao Abrir(string caminho, OpcoesAudio opcoes, GravadorNAudio dono)
        {
            using var enumerador = new MMDeviceEnumerator();
            var dispMic = string.IsNullOrWhiteSpace(opcoes.DispositivoMicrofone)
                ? enumerador.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                : enumerador.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                    .FirstOrDefault(d => d.FriendlyName.Contains(opcoes.DispositivoMicrofone, StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidOperationException("O microfone configurado não foi encontrado.");

            var microfone = FonteCaptura.Microfone(dispMic, EscritorSincronizado.Taxa);
            FonteCaptura? sistema = null;
            try
            {
                if (opcoes.GravarSistema)
                {
                    sistema = FonteCaptura.Sistema(enumerador.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia), EscritorSincronizado.Taxa);
                }

                var sessao = new Sessao(caminho, microfone, sistema, dono);
                try
                {
                    sessao.Iniciar();
                    return sessao;
                }
                catch
                {
                    sessao.Dispose();
                    throw;
                }
            }
            catch
            {
                sistema?.Dispose();
                microfone.Dispose();
                throw;
            }
        }

        /// <summary>Para a thread, grava o restante, fecha o arquivo e solta os dispositivos.</summary>
        public (TimeSpan Duracao, bool SistemaComSom, Exception? Falha) Encerrar()
        {
            parar.Set();
            thread.Join();
            try
            {
                microfone.Parar();
                sistema?.Parar();
            }
            catch (COMException ex)
            {
                falha ??= ex;
            }

            Dispose();

            var duracao = TimeSpan.FromSeconds((double)escritor.AmostrasEscritas / EscritorSincronizado.Taxa);
            var comSom = escritor.JanelasSistemaComSom * 0.1 >= MinimoSistemaComSom.TotalSeconds;
            return (duracao, comSom, falha);
        }

        public void Dispose()
        {
            if (descartada)
            {
                return;
            }

            descartada = true;
            arquivo.Dispose();
            microfone.Dispose();
            sistema?.Dispose();
            parar.Dispose();
        }

        private void Iniciar()
        {
            microfone.Iniciar();
            sistema?.Iniciar();
            relogio.Start();
            thread.Start();
        }

        private void Laco()
        {
            Energia.ManterAcordado(true);
            try
            {
                var ultimoFlush = TimeSpan.Zero;
                var ultimosNiveis = TimeSpan.Zero;
                while (!parar.Wait(100))
                {
                    if ((microfone.ErroCaptura ?? sistema?.ErroCaptura) is { } erro)
                    {
                        falha = erro;
                        break;
                    }

                    escritor.AvancarAte(AmostrasAte(relogio.Elapsed - Margem));

                    if (relogio.Elapsed - ultimoFlush >= IntervaloFlush)
                    {
                        arquivo.Flush();
                        ultimoFlush = relogio.Elapsed;
                    }

                    if (relogio.Elapsed - ultimosNiveis >= IntervaloNiveis)
                    {
                        var (mic, sis) = escritor.ConsumirPicos();
                        dono.EmitirNiveis(mic, sis);
                        ultimosNiveis = relogio.Elapsed;
                    }
                }

                // Grava o que ficou na margem
                escritor.AvancarAte(AmostrasAte(relogio.Elapsed));
                arquivo.Flush();
            }
            catch (IOException ex)
            {
                falha = ex;
            }
            finally
            {
                Energia.ManterAcordado(false);
            }
        }

        private static long AmostrasAte(TimeSpan tempo) =>
            tempo <= TimeSpan.Zero ? 0 : (long)(tempo.TotalSeconds * EscritorSincronizado.Taxa);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Gravação iniciada (canal do sistema: {TemSistema})")]
    private static partial void LogIniciada(ILogger logger, bool temSistema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gravação encerrada ({Segundos:N0} s)")]
    private static partial void LogEncerrada(ILogger logger, double segundos);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gravação interrompida por falha ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string tipo);
}

/// <summary>Impede a suspensão do Windows durante a gravação (vale para a thread que chama).</summary>
internal static partial class Energia
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    public static void ManterAcordado(bool ligado) =>
        _ = SetThreadExecutionState(ligado ? EsContinuous | EsSystemRequired : EsContinuous);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);
}
