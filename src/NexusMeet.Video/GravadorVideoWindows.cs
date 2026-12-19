using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Video;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

namespace NexusMeet.Video;

/// <summary>
/// Fase 4 (RN26): grava uma janela em vídeo H.264 pela GPU, em trechos, sem tocar no áudio.
/// Validado em tools/ValidacaoVideo (notebook: 165–213 MB/h, 0 buracos no microfone).
/// </summary>
/// <remarks>
/// Um laço próprio vigia o trecho a cada 500 ms: se a janela mudar de tamanho, fecha o trecho e abre outro;
/// se a janela fechar, o encoder falhar ou o disco apertar, para e avisa por <see cref="ParadaAutomatica"/>.
/// </remarks>
public sealed partial class GravadorVideoWindows : IGravadorVideo
{
    private static readonly TimeSpan IntervaloVigia = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan IntervaloDisco = TimeSpan.FromSeconds(10);

    private readonly ArquivosVideo arquivos;
    private readonly ILogger<GravadorVideoWindows> log;
    private readonly Lock trava = new();
    private readonly Lazy<bool> suportado = new(VerificarSuporte);
    private IDirect3DDevice? dispositivo;
    private Sessao? sessao;

    public GravadorVideoWindows(ArquivosVideo arquivos, ILogger<GravadorVideoWindows> log)
    {
        this.arquivos = arquivos;
        this.log = log;
    }

    public bool Suportado => suportado.Value;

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

    public long BytesTrechoAtual
    {
        get
        {
            lock (trava)
            {
                return sessao?.Atual?.Bytes ?? 0;
            }
        }
    }

    public event EventHandler<string>? ParadaAutomatica;

    public IReadOnlyList<JanelaCaptura> ListarJanelas() =>
        Suportado ? [.. Janelas.Listar().Where(j => !j.Minimizada).Select(j => new JanelaCaptura(j.Hwnd, j.Titulo, j.Processo))] : [];

    public async Task IniciarAsync(JanelaCaptura janela, string pasta, TimeSpan inicioNoAudio, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(janela);
        ArgumentException.ThrowIfNullOrWhiteSpace(pasta);
        if (!Suportado)
        {
            throw new InvalidOperationException("Este Windows não suporta captura de janela.");
        }

        lock (trava)
        {
            if (sessao is not null)
            {
                throw new InvalidOperationException("O vídeo já está gravando.");
            }
        }

        GraphicsCaptureItem item;
        try
        {
            item = Captura.ItemDaJanela(janela.Handle);
            dispositivo ??= Captura.CriarDispositivo();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            throw new InvalidOperationException("A janela escolhida não está mais aberta. Escolha de novo.", ex);
        }

        var nova = new Sessao(item, dispositivo, pasta, ConfigVideo.De(arquivos.Config), inicioNoAudio);
        await nova.AbrirTrechoAsync();
        lock (trava)
        {
            sessao = nova;
        }

        nova.Vigia = Task.Run(() => VigiarAsync(nova), CancellationToken.None);
        LogIniciado(log, item.Size.Width, item.Size.Height);
    }

    public async Task<IReadOnlyList<TrechoVideo>> PararAsync(CancellationToken ct)
    {
        Sessao? atual;
        lock (trava)
        {
            atual = sessao;
            sessao = null;
        }

        if (atual is null)
        {
            return [];
        }

        await atual.Fim.CancelAsync();
        await atual.Vigia;
        await atual.FecharTrechoAsync();
        atual.Fim.Dispose();
        var total = atual.Trechos.Sum(t => t.Bytes);
        LogParado(log, atual.Trechos.Count, total);
        return atual.Trechos;
    }

    public async ValueTask DisposeAsync()
    {
        await PararAsync(CancellationToken.None);
        dispositivo?.Dispose();
        dispositivo = null;
    }

    private async Task VigiarAsync(Sessao s)
    {
        var proximoDisco = TimeSpan.Zero;
        var relogio = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (!s.Fim.IsCancellationRequested)
            {
                await Task.Delay(IntervaloVigia, s.Fim.Token);

                string? motivo = null;
                if (s.Atual is { JanelaFechada: true })
                {
                    motivo = "A janela da chamada foi fechada. O vídeo parou; o áudio continua.";
                }
                else if (s.Atual is { Falha: { } falha })
                {
                    LogFalha(log, falha.GetType().Name);
                    motivo = "O vídeo parou por um erro. O áudio continua.";
                }
                else if (relogio.Elapsed >= proximoDisco)
                {
                    proximoDisco = relogio.Elapsed + IntervaloDisco;
                    if (!arquivos.EspacoSuficiente())
                    {
                        motivo = "Pouco espaço em disco: o vídeo parou. O áudio continua.";
                    }
                }

                if (motivo is null && s.Atual is { MudouTamanho: true })
                {
                    // Novo tamanho: fecha o trecho e abre outro no tamanho atual da janela
                    await s.FecharTrechoAsync();
                    try
                    {
                        await s.AbrirTrechoAsync();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or COMException or IOException)
                    {
                        LogFalha(log, ex.GetType().Name);
                        motivo = "Não foi possível continuar o vídeo depois que a janela mudou de tamanho. O áudio continua.";
                    }
                }

                if (motivo is not null)
                {
                    await s.FecharTrechoAsync();
                    ParadaAutomatica?.Invoke(this, motivo);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // PararAsync
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nada daqui pode derrubar o app nem a gravação de áudio
            LogFalha(log, ex.GetType().Name);
            ParadaAutomatica?.Invoke(this, "O vídeo parou por um erro. O áudio continua.");
        }
    }

    private static bool VerificarSuporte()
    {
        try
        {
            return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && GraphicsCaptureSession.IsSupported();
        }
        catch (Exception ex) when (ex is COMException or TypeLoadException)
        {
            return false;
        }
    }

    /// <summary>Uma gravação de vídeo, do ligar ao desligar. Pode ter vários trechos (um por tamanho de janela).</summary>
    private sealed class Sessao(GraphicsCaptureItem item, IDirect3DDevice dispositivo, string pasta, ConfigVideo config, TimeSpan inicioNoAudio)
    {
        private readonly System.Diagnostics.Stopwatch relogio = System.Diagnostics.Stopwatch.StartNew();

        public CancellationTokenSource Fim { get; } = new();

        public Task Vigia { get; set; } = Task.CompletedTask;

        public volatile CapturaTrecho? Atual;

        public List<TrechoVideo> Trechos { get; } = [];

        public async Task AbrirTrechoAsync()
        {
            var nome = RegrasVideo.ProximoArquivo(Directory.EnumerateFiles(pasta, RegrasVideo.Prefixo + "*" + RegrasVideo.Extensao));
            Atual = await CapturaTrecho.IniciarAsync(item, dispositivo, Path.Combine(pasta, nome), config, inicioNoAudio + relogio.Elapsed);
        }

        public async Task FecharTrechoAsync()
        {
            var trecho = Atual;
            if (trecho is null)
            {
                return;
            }

            Atual = null;
            await trecho.DisposeAsync();
            var bytes = trecho.Bytes;
            if (bytes > 0)
            {
                Trechos.Add(new TrechoVideo(Path.GetFileName(trecho.Caminho), trecho.InicioNoAudio, trecho.InicioNoAudio + trecho.Duracao, bytes));
            }
            else
            {
                File.Delete(trecho.Caminho); // nenhum quadro chegou (janela parada desde o início e falhou)
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Vídeo iniciado ({Largura}x{Altura})")]
    private static partial void LogIniciado(ILogger logger, int largura, int altura);

    [LoggerMessage(Level = LogLevel.Information, Message = "Vídeo parado: {Trechos} trechos, {Bytes} bytes")]
    private static partial void LogParado(ILogger logger, int trechos, long bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha no vídeo ({Tipo}); o áudio continua")]
    private static partial void LogFalha(ILogger logger, string tipo);
}
