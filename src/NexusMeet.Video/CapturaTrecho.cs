using System.Diagnostics;
using System.Threading.Channels;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.Video;

/// <summary>Configuração do vídeo. Os padrões priorizam pouco espaço em disco.</summary>
public sealed record ConfigVideo(int Fps, int AlturaMaxima, int Kbps, bool Hevc = false)
{
    public static ConfigVideo De(ConfigCaptura config) => new(config.Fps, config.AlturaMaxima, config.Kbps);
}

/// <summary>
/// Um trecho de vídeo: captura uma janela (Windows.Graphics.Capture) e grava um .mp4 sem áudio,
/// codificado pela GPU (Media Foundation). Roda em threads próprias, separado da gravação de áudio.
/// </summary>
/// <remarks>
/// O Windows só entrega um quadro quando a janela muda: tela parada quase não gasta bytes.
/// Se a janela mudar de tamanho, o conteúdo é cortado ao tamanho inicial e <see cref="MudouTamanho"/> fica
/// verdadeiro; quem chama fecha o trecho e abre outro.
/// </remarks>
public sealed class CapturaTrecho : IAsyncDisposable
{
    private static readonly TimeSpan EsperaEncerrar = TimeSpan.FromSeconds(15);

    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession sessao;
    private readonly Channel<Direct3D11CaptureFrame> fila;
    private readonly CancellationTokenSource fim = new();
    private readonly Stream arquivo;
    private readonly TimeSpan intervalo;
    private readonly Stopwatch relogio = Stopwatch.StartNew();
    private Task transcodificacao = Task.CompletedTask;
    private TimeSpan? primeiroQuadro;
    private TimeSpan? ultimoAceito;
    private readonly Lock travaUltimo = new();
    private Direct3D11CaptureFrame? ultimoEnviado;
    private TimeSpan inicioNoRelogio;
    private TimeSpan ultimoInstante;
    private bool finalEnviado;
    private long recebidos;
    private long gravados;
    private volatile bool mudouTamanho;
    private volatile bool janelaFechada;
    private bool encerrado;

    private CapturaTrecho(GraphicsCaptureItem item, IDirect3DDevice dispositivo, string caminho, ConfigVideo config, TimeSpan inicioNoAudio)
    {
        Caminho = caminho;
        InicioNoAudio = inicioNoAudio;
        TamanhoCaptura = item.Size;
        intervalo = TimeSpan.FromSeconds(1.0 / config.Fps);

        // Só o quadro mais novo espera o encoder; os mais velhos são descartados (e devolvidos ao pool)
        fila = Channel.CreateBounded<Direct3D11CaptureFrame>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            quadro => quadro.Dispose());

        arquivo = new FileStream(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(dispositivo, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, TamanhoCaptura);
        pool.FrameArrived += QuadroChegou;
        item.Closed += (_, _) => janelaFechada = true;
        sessao = pool.CreateCaptureSession(item);
        sessao.IsCursorCaptureEnabled = true;
    }

    public string Caminho { get; }

    /// <summary>Quando o trecho começou, em relação ao início do áudio.</summary>
    public TimeSpan InicioNoAudio { get; }

    public SizeInt32 TamanhoCaptura { get; }

    public SizeInt32 TamanhoSaida { get; private set; }

    public TimeSpan Duracao => relogio.Elapsed;

    public long QuadrosRecebidos => Interlocked.Read(ref recebidos);

    public long QuadrosGravados => Interlocked.Read(ref gravados);

    public bool MudouTamanho => mudouTamanho;

    public bool JanelaFechada => janelaFechada;

    /// <summary>Falha do encoder, se houve. O trecho para sozinho; o áudio não é afetado.</summary>
    public Exception? Falha { get; private set; }

    public long Bytes
    {
        get
        {
            try
            {
                return new FileInfo(Caminho).Length;
            }
            catch (IOException)
            {
                return 0;
            }
        }
    }

    public static async Task<CapturaTrecho> IniciarAsync(
        GraphicsCaptureItem item, IDirect3DDevice dispositivo, string caminho, ConfigVideo config, TimeSpan inicioNoAudio)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);
        if (item.Size.Width < 2 || item.Size.Height < 2)
        {
            throw new InvalidOperationException("A janela está minimizada ou pequena demais para gravar.");
        }

        var trecho = new CapturaTrecho(item, dispositivo, caminho, config, inicioNoAudio);
        try
        {
            await trecho.PrepararAsync(config);
            return trecho;
        }
        catch
        {
            await trecho.DisposeAsync();
            throw;
        }
    }

    private async Task PrepararAsync(ConfigVideo config)
    {
        var entrada = VideoEncodingProperties.CreateUncompressed(
            MediaEncodingSubtypes.Bgra8, (uint)TamanhoCaptura.Width, (uint)TamanhoCaptura.Height);
        var fonte = new MediaStreamSource(new VideoStreamDescriptor(entrada))
        {
            BufferTime = TimeSpan.Zero,
            CanSeek = false,
        };
        fonte.SampleRequested += AmostraPedida;

        var (largura, altura) = RegrasVideo.TamanhoSaida(TamanhoCaptura.Width, TamanhoCaptura.Height, config.AlturaMaxima);
        TamanhoSaida = new SizeInt32 { Width = largura, Height = altura };
        var perfil = config.Hevc
            ? MediaEncodingProfile.CreateHevc(VideoEncodingQuality.HD720p)
            : MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        perfil.Audio = null;
        perfil.Video.Width = (uint)TamanhoSaida.Width;
        perfil.Video.Height = (uint)TamanhoSaida.Height;
        perfil.Video.Bitrate = (uint)config.Kbps * 1000;
        perfil.Video.FrameRate.Numerator = (uint)config.Fps;
        perfil.Video.FrameRate.Denominator = 1;
        perfil.Video.PixelAspectRatio.Numerator = 1;
        perfil.Video.PixelAspectRatio.Denominator = 1;

        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        var preparo = await transcoder.PrepareMediaStreamSourceTranscodeAsync(fonte, arquivo.AsRandomAccessStream(), perfil);
        if (!preparo.CanTranscode)
        {
            throw new InvalidOperationException($"O Windows recusou o codec: {preparo.FailureReason}.");
        }

        sessao.StartCapture();
        transcodificacao = Task.Run(async () =>
        {
            try
            {
                await preparo.TranscodeAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Falha = ex;
            }
        });
    }

    private void QuadroChegou(Direct3D11CaptureFramePool remetente, object args)
    {
        var quadro = remetente.TryGetNextFrame();
        if (quadro is null)
        {
            return;
        }

        Interlocked.Increment(ref recebidos);
        if (quadro.ContentSize.Width != TamanhoCaptura.Width || quadro.ContentSize.Height != TamanhoCaptura.Height)
        {
            mudouTamanho = true;
        }

        // Limita o fps: quadros mais próximos que o intervalo são descartados aqui mesmo
        var instante = quadro.SystemRelativeTime;
        if ((ultimoAceito is { } anterior && instante - anterior < intervalo) || !fila.Writer.TryWrite(quadro))
        {
            quadro.Dispose();
            return;
        }

        ultimoAceito = instante;
    }

    private void AmostraPedida(MediaStreamSource remetente, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var pedido = args.Request;
        var adiamento = pedido.GetDeferral();
        _ = Task.Run(async () =>
        {
            try
            {
                var quadro = await fila.Reader.ReadAsync(fim.Token);
                if (primeiroQuadro is null)
                {
                    primeiroQuadro = quadro.SystemRelativeTime;
                    inicioNoRelogio = relogio.Elapsed;
                }

                ultimoInstante = quadro.SystemRelativeTime - primeiroQuadro.Value;
                var amostra = MediaStreamSample.CreateFromDirect3D11Surface(quadro.Surface, ultimoInstante);
                amostra.Processed += (_, _) => GuardarUltimo(quadro);
                pedido.Sample = amostra;
                Interlocked.Increment(ref gravados);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
            {
                pedido.Sample = AmostraFinal(); // null = fim do vídeo
            }
            finally
            {
                adiamento.Complete();
            }
        });
    }

    /// <summary>
    /// Guarda o último quadro enviado (e solta o anterior). Ele é repetido no fim do trecho, porque o Windows
    /// não manda quadro com a tela parada e o vídeo terminaria antes do áudio.
    /// </summary>
    private void GuardarUltimo(Direct3D11CaptureFrame quadro)
    {
        Direct3D11CaptureFrame? antigo;
        lock (travaUltimo)
        {
            if (encerrado && finalEnviado)
            {
                quadro.Dispose();
                return;
            }

            antigo = ultimoEnviado;
            ultimoEnviado = quadro;
        }

        if (antigo is not null && !ReferenceEquals(antigo, quadro))
        {
            antigo.Dispose();
        }
    }

    /// <summary>Repete o último quadro no instante em que o trecho parou. Só uma vez; depois, fim do vídeo.</summary>
    private MediaStreamSample? AmostraFinal()
    {
        lock (travaUltimo)
        {
            if (finalEnviado || ultimoEnviado is null)
            {
                return null;
            }

            finalEnviado = true;
            var instante = relogio.Elapsed - inicioNoRelogio;
            if (instante <= ultimoInstante)
            {
                return null;
            }

            return MediaStreamSample.CreateFromDirect3D11Surface(ultimoEnviado.Surface, instante);
        }
    }

    /// <summary>Fecha o trecho: termina o .mp4 e solta a captura.</summary>
    public async ValueTask DisposeAsync()
    {
        if (encerrado)
        {
            return;
        }

        encerrado = true;
        relogio.Stop();
        await fim.CancelAsync();
        fila.Writer.TryComplete();
        var terminou = await Task.WhenAny(transcodificacao, Task.Delay(EsperaEncerrar)) == transcodificacao;
        if (!terminou)
        {
            Falha ??= new TimeoutException("O encoder não terminou o arquivo a tempo.");
        }

        sessao.Dispose();
        pool.Dispose();
        while (fila.Reader.TryRead(out var sobra))
        {
            sobra.Dispose();
        }

        lock (travaUltimo)
        {
            finalEnviado = true;
            ultimoEnviado?.Dispose();
            ultimoEnviado = null;
        }

        await arquivo.DisposeAsync();
        fim.Dispose();
    }
}
