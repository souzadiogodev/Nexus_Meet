// Fase 4 · Validação do vídeo da janela
// Grava o áudio como o app grava (GravadorNAudio) e, ao mesmo tempo, a janela da chamada em vídeo.
// O vídeo liga e desliga a qualquer momento (tecla V); cada trecho vira um .mp4.
// Mede: tamanho do vídeo, CPU do processo e buracos no microfone com e sem vídeo.
// Tudo local: nada é enviado para a internet.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Tools.ValidacaoVideo;
using NexusMeet.Video;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;

Console.OutputEncoding = Encoding.UTF8;
var cultura = CultureInfo.GetCultureInfo("pt-BR");

const string Ajuda = """
    Uso:
      ValidacaoVideo --listar-janelas
      ValidacaoVideo --janela <texto> --saida <pasta> [opções]
      ValidacaoVideo --sem-video --saida <pasta> [opções]       (só áudio, para comparar)

    Opções:
      --minutos <n>      Duração máxima (padrão 10, máximo 240). Q ou Ctrl+C encerra antes.
      --fps <n>          Quadros por segundo (padrão 5, de 1 a 30)
      --altura <n>       Altura máxima do vídeo (padrão 720, de 240 a 1080)
      --kbps <n>         Taxa do encoder (padrão 500, de 100 a 8000)
      --codec <c>        h264 (padrão) ou hevc
      --alternar <s>     Liga e desliga o vídeo sozinho a cada s segundos (teste de iniciar/parar)
      --mic <texto>      Microfone cujo nome contém o texto (padrão: o de comunicação do Windows)
      --sem-sistema      Não grava o áudio do sistema

    Durante a gravação: V liga/desliga o vídeo · Q encerra.
    A pasta de saída é criada; se já existir, precisa estar vazia.
    """;

if (args.Length == 0 || args.Contains("--ajuda"))
{
    Console.WriteLine(Ajuda);
    return args.Length == 0 ? 1 : 0;
}

if (args.Contains("--listar-janelas"))
{
    foreach (var j in Janelas.Listar())
    {
        Console.WriteLine($"  - {j.Titulo}  [{j.Processo}]{(j.Minimizada ? " (minimizada)" : "")}");
    }

    return 0;
}

Opcoes opcoes;
try
{
    opcoes = Opcoes.Ler(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"Erro: {ex.Message}");
    Console.Error.WriteLine();
    Console.Error.WriteLine(Ajuda);
    return 2;
}

// ---------- Janela ----------
GraphicsCaptureItem? item = null;
IDirect3DDevice? dispositivo = null;
if (opcoes.Janela is not null)
{
    if (!GraphicsCaptureSession.IsSupported())
    {
        Console.Error.WriteLine("Erro: este Windows não suporta captura de janela (precisa do Windows 10 2004 ou mais novo).");
        return 1;
    }

    var candidatas = Janelas.Listar()
        .Where(j => j.Titulo.Contains(opcoes.Janela, StringComparison.OrdinalIgnoreCase)
                    || j.Processo.Contains(opcoes.Janela, StringComparison.OrdinalIgnoreCase))
        .ToList();
    if (candidatas.Count != 1)
    {
        Console.Error.WriteLine(candidatas.Count == 0
            ? $"Erro: nenhuma janela contém '{opcoes.Janela}'. Use --listar-janelas."
            : $"Erro: {candidatas.Count} janelas contêm '{opcoes.Janela}'. Seja mais específico:");
        foreach (var c in candidatas)
        {
            Console.Error.WriteLine($"  - {c.Titulo}  [{c.Processo}]");
        }

        return 1;
    }

    item = Captura.ItemDaJanela(candidatas[0].Hwnd);
    dispositivo = Captura.CriarDispositivo();
}

Directory.CreateDirectory(opcoes.Pasta);
var caminhoAudio = Path.Combine(opcoes.Pasta, "audio.wav");

var config = new OpcoesNexusMeet { PastaRaiz = opcoes.Pasta, Audio = new OpcoesAudio { GravarSistema = opcoes.GravarSistema } };
await using var gravador = new GravadorNAudio(Options.Create(config), NullLogger<GravadorNAudio>.Instance) { Microfone = opcoes.Mic };

Console.WriteLine("⚠ Avise os participantes e peça consentimento antes de gravar (LGPD).");
Console.WriteLine();
Console.WriteLine($"Áudio  : {caminhoAudio}");
Console.WriteLine(item is null
    ? "Vídeo  : desligado (--sem-video)"
    : $"Vídeo  : {item.DisplayName} · {item.Size.Width}x{item.Size.Height} → até {opcoes.Video.AlturaMaxima}p · {opcoes.Video.Fps} fps · {opcoes.Video.Kbps} kbps · {(opcoes.Video.Hevc ? "HEVC" : "H.264")}");
Console.WriteLine($"Limite : {opcoes.Minutos} min · V liga/desliga o vídeo · Q encerra");
Console.WriteLine();

using var cancelamento = new CancellationTokenSource(TimeSpan.FromMinutes(opcoes.Minutos));
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancelamento.Cancel();
};
string? motivoParada = null;
gravador.ParadaAutomatica += (_, motivo) =>
{
    motivoParada = motivo;
    cancelamento.Cancel();
};

var relogio = Stopwatch.StartNew();
await gravador.IniciarAsync(caminhoAudio, CancellationToken.None);

var processo = Process.GetCurrentProcess();
var cpu = new MedidorCpu(processo);
var trechos = new List<ResumoTrecho>();
CapturaTrecho? atual = null;
var numero = 0;
var ultimoStatus = TimeSpan.Zero;
var ultimaAlternancia = TimeSpan.Zero;

async Task LigarVideo()
{
    if (item is null || dispositivo is null || atual is not null)
    {
        return;
    }

    var caminho = Path.Combine(opcoes.Pasta, $"video-{++numero:000}.mp4");
    try
    {
        atual = await CapturaTrecho.IniciarAsync(item, dispositivo, caminho, opcoes.Video, relogio.Elapsed);
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        // O vídeo falhou: avisa e segue gravando o áudio
        Console.WriteLine();
        Console.WriteLine($"⚠ Vídeo não iniciou ({ex.GetType().Name}: {ex.Message}). O áudio continua.");
    }
}

async Task DesligarVideo(string motivo)
{
    if (atual is null)
    {
        return;
    }

    var trecho = atual;
    atual = null;
    var fimNoAudio = relogio.Elapsed;
    await trecho.DisposeAsync();
    trechos.Add(new ResumoTrecho(
        Path.GetFileName(trecho.Caminho), new Intervalo(trecho.InicioNoAudio, fimNoAudio), trecho.Bytes,
        trecho.QuadrosRecebidos, trecho.QuadrosGravados, $"{trecho.TamanhoSaida.Width}x{trecho.TamanhoSaida.Height}", motivo, trecho.Falha));
    if (trecho.Falha is not null)
    {
        Console.WriteLine();
        Console.WriteLine($"⚠ Vídeo parou com erro ({trecho.Falha.GetType().Name}: {trecho.Falha.Message}). O áudio continua.");
    }
}

await LigarVideo();
try
{
    while (!cancelamento.IsCancellationRequested)
    {
        try
        {
            await Task.Delay(200, cancelamento.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }

        cpu.Registrar(atual is not null);

        while (!Console.IsInputRedirected && Console.KeyAvailable)
        {
            var tecla = Console.ReadKey(intercept: true).Key;
            if (tecla == ConsoleKey.V)
            {
                if (atual is null)
                {
                    await LigarVideo();
                }
                else
                {
                    await DesligarVideo("tecla V");
                }
            }
            else if (tecla == ConsoleKey.Q)
            {
                await cancelamento.CancelAsync();
            }
        }

        if (opcoes.AlternarSegundos is { } segundos && relogio.Elapsed - ultimaAlternancia >= TimeSpan.FromSeconds(segundos))
        {
            ultimaAlternancia = relogio.Elapsed;
            if (atual is null)
            {
                await LigarVideo();
            }
            else
            {
                await DesligarVideo("--alternar");
            }
        }

        if (atual is { JanelaFechada: true } or { Falha: not null })
        {
            await DesligarVideo(atual.JanelaFechada ? "janela fechada" : "erro");
        }
        else if (atual is { MudouTamanho: true })
        {
            // Novo tamanho: fecha o trecho e abre outro já no tamanho atual
            await DesligarVideo("janela mudou de tamanho");
            await LigarVideo();
        }

        if (relogio.Elapsed - ultimoStatus >= TimeSpan.FromSeconds(1))
        {
            ultimoStatus = relogio.Elapsed;
            var video = atual is null
                ? "vídeo desligado          "
                : $"● vídeo {numero:000} {Mb(atual.Bytes)} ({atual.QuadrosGravados} quadros)";
            Console.Write($"\r● {relogio.Elapsed:hh\\:mm\\:ss}  {video}  CPU {cpu.Recente.ToString("P0", cultura)}    ");
        }
    }
}
finally
{
    await DesligarVideo("fim da gravação");
}

var resultado = await gravador.PararAsync(CancellationToken.None);
relogio.Stop();
cpu.Registrar(false);

Console.WriteLine();
Console.WriteLine();
if (motivoParada is not null)
{
    Console.WriteLine($"Gravação encerrada sozinha: {motivoParada}");
}

Relatorio();
return 0;

// ---------- Funções ----------
void Relatorio()
{
    string Seg(TimeSpan t) => t.TotalSeconds.ToString("N1", cultura) + " s";
    string Pct(double p) => p.ToString("P1", cultura);

    Console.WriteLine("──────── Resultado ────────");
    Console.WriteLine($"Áudio gravado            : {resultado.Duracao:hh\\:mm\\:ss} (relógio: {relogio.Elapsed:hh\\:mm\\:ss})");

    if (trechos.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("Trechos de vídeo:");
        foreach (var t in trechos)
        {
            var duracao = t.Intervalo.Fim - t.Intervalo.Inicio;
            Console.WriteLine($"  {t.Arquivo}  {t.Intervalo.Inicio:hh\\:mm\\:ss}–{t.Intervalo.Fim:hh\\:mm\\:ss}  {t.Resolucao}  {Mb(t.Bytes)}  " +
                              $"{t.Gravados}/{t.Recebidos} quadros  ({t.Motivo}){(t.Falha is null ? "" : $"  ERRO: {t.Falha.Message}")}");
        }

        var totalBytes = trechos.Sum(t => t.Bytes);
        var totalTempo = TimeSpan.FromTicks(trechos.Sum(t => (t.Intervalo.Fim - t.Intervalo.Inicio).Ticks));
        var porHora = totalTempo.TotalSeconds < 1 ? 0 : totalBytes / totalTempo.TotalHours;
        Console.WriteLine();
        Console.WriteLine($"Vídeo total              : {Mb(totalBytes)} em {totalTempo:hh\\:mm\\:ss}");
        Console.WriteLine($"Projeção por hora        : {Mb((long)porHora)}  ← meta: 100–300 MB/h");
    }

    Console.WriteLine();
    Console.WriteLine($"CPU do processo (média dos {Environment.ProcessorCount} núcleos lógicos):");
    Console.WriteLine($"  Com vídeo ligado       : {(cpu.TempoComVideo > TimeSpan.Zero ? Pct(cpu.MediaComVideo) : "—")}");
    Console.WriteLine($"  Só áudio               : {(cpu.TempoSemVideo > TimeSpan.Zero ? Pct(cpu.MediaSemVideo) : "—")}");
    Console.WriteLine("  (o encoder roda na GPU; o uso dela não entra aqui. Veja no Gerenciador de Tarefas → GPU → Video Encode)");

    var buracos = AnaliseAudio.ProcurarBuracos(caminhoAudio, trechos.Select(t => t.Intervalo).ToList());
    Console.WriteLine();
    Console.WriteLine("Buracos no microfone (≥ 20 ms em zero digital = o dispositivo não entregou áudio):");
    Console.WriteLine($"  Total                  : {buracos.Quantidade} ({Seg(buracos.Total)})  ← esperado: 0");
    Console.WriteLine($"  Com vídeo ligado       : {buracos.ComVideo}");
    Console.WriteLine($"  Sem vídeo              : {buracos.SemVideo}");
    Console.WriteLine($"  Microfone ligando      : {Seg(buracos.Aquecimento)} no começo (normal, não conta como buraco)");
    Console.WriteLine();
    Console.WriteLine($"Arquivos em {opcoes.Pasta}. Não commitar (voz e imagem de reunião; LGPD).");
}

static string Mb(long bytes) => (bytes / 1024.0 / 1024.0).ToString("N1", CultureInfo.GetCultureInfo("pt-BR")) + " MB";

/// <summary>Um trecho já fechado, para o relatório.</summary>
internal sealed record ResumoTrecho(
    string Arquivo, Intervalo Intervalo, long Bytes, long Recebidos, long Gravados, string Resolucao, string Motivo, Exception? Falha);

/// <summary>CPU do processo, separada entre "com vídeo" e "só áudio".</summary>
internal sealed class MedidorCpu(Process processo)
{
    private readonly Stopwatch relogio = Stopwatch.StartNew();
    private TimeSpan cpuAnterior = processo.TotalProcessorTime;
    private TimeSpan tempoAnterior;
    private TimeSpan cpuComVideo;
    private TimeSpan cpuSemVideo;

    public TimeSpan TempoComVideo { get; private set; }

    public TimeSpan TempoSemVideo { get; private set; }

    public double Recente { get; private set; }

    public double MediaComVideo => Fracao(cpuComVideo, TempoComVideo);

    public double MediaSemVideo => Fracao(cpuSemVideo, TempoSemVideo);

    public void Registrar(bool comVideo)
    {
        processo.Refresh();
        var cpu = processo.TotalProcessorTime;
        var agora = relogio.Elapsed;
        var dCpu = cpu - cpuAnterior;
        var dTempo = agora - tempoAnterior;
        cpuAnterior = cpu;
        tempoAnterior = agora;
        Recente = Fracao(dCpu, dTempo);
        if (comVideo)
        {
            cpuComVideo += dCpu;
            TempoComVideo += dTempo;
        }
        else
        {
            cpuSemVideo += dCpu;
            TempoSemVideo += dTempo;
        }
    }

    private static double Fracao(TimeSpan cpu, TimeSpan tempo) =>
        tempo <= TimeSpan.Zero ? 0 : cpu.TotalSeconds / tempo.TotalSeconds / Environment.ProcessorCount;
}

/// <summary>Argumentos da linha de comando, já validados.</summary>
internal sealed record Opcoes(
    string Pasta, string? Janela, int Minutos, ConfigVideo Video, int? AlternarSegundos, string? Mic, bool GravarSistema)
{
    public static Opcoes Ler(string[] args)
    {
        string? pasta = null;
        string? janela = null;
        string? mic = null;
        int minutos = 10, fps = 5, altura = 720, kbps = 500;
        int? alternar = null;
        var hevc = false;
        var semVideo = false;
        var sistema = true;

        for (var i = 0; i < args.Length; i++)
        {
            string Valor() => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[++i]
                : throw new ArgumentException($"Faltou o valor de '{args[i]}'.");

            int Numero(int min, int max)
            {
                var nome = args[i];
                return int.TryParse(Valor(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
                    ? n
                    : throw new ArgumentException($"{nome} deve ser entre {min} e {max}.");
            }

            switch (args[i])
            {
                case "--saida": pasta = Valor(); break;
                case "--janela": janela = Valor(); break;
                case "--mic": mic = Valor(); break;
                case "--minutos": minutos = Numero(1, 240); break;
                case "--fps": fps = Numero(1, 30); break;
                case "--altura": altura = Numero(240, 1080); break;
                case "--kbps": kbps = Numero(100, 8000); break;
                case "--alternar": alternar = Numero(5, 3600); break;
                case "--sem-video": semVideo = true; break;
                case "--sem-sistema": sistema = false; break;
                case "--codec":
                    hevc = Valor().ToLowerInvariant() switch
                    {
                        "h264" => false,
                        "hevc" => true,
                        _ => throw new ArgumentException("--codec deve ser h264 ou hevc."),
                    };
                    break;
                default: throw new ArgumentException($"Opção desconhecida: '{args[i]}'.");
            }
        }

        if (pasta is null)
        {
            throw new ArgumentException("Informe --saida.");
        }

        if (semVideo == (janela is not null))
        {
            throw new ArgumentException("Informe --janela ou --sem-video (um dos dois).");
        }

        if (janela is { Length: 0 or > 200 } || mic is { Length: > 100 })
        {
            throw new ArgumentException("--janela ou --mic com tamanho inválido.");
        }

        var completa = Path.GetFullPath(pasta);
        if (Directory.Exists(completa) && Directory.EnumerateFileSystemEntries(completa).Any())
        {
            throw new ArgumentException($"A pasta {completa} já tem arquivos. Use uma pasta nova.");
        }

        return new Opcoes(completa, janela, minutos, new ConfigVideo(fps, altura, kbps, hevc), alternar, mic, sistema);
    }
}
