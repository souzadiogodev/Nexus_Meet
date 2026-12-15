// Fase 0 · Validação da gravação
// Grava microfone (canal 1) + áudio do sistema (canal 2) em WAV 16 kHz / 16 bits / estéreo
// e mede: buracos do loopback no silêncio, drift entre os relógios, atividade simultânea (eco).
// Tudo local: nada é enviado para a internet.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NexusMeet.Tools.ValidacaoGravacao;

Console.OutputEncoding = Encoding.UTF8;
var cultura = CultureInfo.GetCultureInfo("pt-BR");
const int Taxa = 16_000;
const int MargemMs = 300;        // atraso de leitura para absorver a latência dos dispositivos
const int JanelaMs = 100;        // janela para medir atividade simultânea
const float LimiarAtividade = 0.01f; // RMS ≈ -40 dBFS

const string Ajuda = """
    Uso:
      ValidacaoGravacao --saida <arquivo.wav> [opções]
      ValidacaoGravacao --listar

    Opções:
      --minutos <n>      Duração máxima (padrão 5, máximo 240). Ctrl+C encerra antes.
      --mic <texto>      Usa o microfone cujo nome contém o texto (padrão: o padrão do Windows)
      --sobrescrever     Permite substituir um arquivo existente
      --listar           Lista microfones e saídas de áudio
    """;

if (args.Length == 0 || args.Contains("--ajuda"))
{
    Console.WriteLine(Ajuda);
    return args.Length == 0 ? 1 : 0;
}

using var enumerador = new MMDeviceEnumerator();

if (args.Contains("--listar"))
{
    Console.WriteLine("Microfones:");
    foreach (var d in enumerador.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
    {
        Console.WriteLine($"  - {d.FriendlyName}");
    }

    Console.WriteLine("Saídas (loopback):");
    foreach (var d in enumerador.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
    {
        Console.WriteLine($"  - {d.FriendlyName}");
    }

    return 0;
}

// ---------- Argumentos ----------
FileInfo saida;
int minutos;
string? filtroMic;
try
{
    (saida, minutos, filtroMic) = LerArgumentos(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"Erro: {ex.Message}");
    Console.Error.WriteLine();
    Console.Error.WriteLine(Ajuda);
    return 2;
}

// ---------- Dispositivos ----------
MMDevice dispMic;
MMDevice dispSaida;
try
{
    dispMic = filtroMic is null
        ? enumerador.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
        : enumerador.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .FirstOrDefault(d => d.FriendlyName.Contains(filtroMic, StringComparison.OrdinalIgnoreCase))
          ?? throw new InvalidOperationException($"Nenhum microfone contém '{filtroMic}'. Use --listar.");
    dispSaida = enumerador.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
}
catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
{
    Console.Error.WriteLine($"Erro: dispositivo de áudio indisponível. {ex.Message}");
    return 1;
}

Console.WriteLine("⚠ Avise os participantes e peça consentimento antes de gravar (LGPD).");
Console.WriteLine();
Console.WriteLine($"Canal 1 (mic)    : {dispMic.FriendlyName}");
Console.WriteLine($"Canal 2 (sistema): {dispSaida.FriendlyName}");
Console.WriteLine($"Arquivo          : {saida.Name} · até {minutos} min · Ctrl+C para parar");
Console.WriteLine();

using var mic = FonteCaptura.Microfone(dispMic, Taxa);
using var sistema = FonteCaptura.Sistema(dispSaida, Taxa);

using var cancelamento = new CancellationTokenSource(TimeSpan.FromMinutes(minutos));
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancelamento.Cancel();
};

var estatisticas = new Estatisticas();
var relogio = new Stopwatch();

try
{
    await using (var arquivo = new WaveFileWriter(saida.FullName, new WaveFormat(Taxa, 16, 2)))
    {
        mic.Iniciar();
        sistema.Iniciar();
        relogio.Start();

        long escritos = 0;
        var bufMic = new float[Taxa];
        var bufSis = new float[Taxa];
        var intercalado = new byte[Taxa * 4];
        var ultimoFlush = TimeSpan.Zero;
        var ultimoStatus = TimeSpan.Zero;

        while (!cancelamento.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(100, cancelamento.Token);
            }
            catch (OperationCanceledException)
            {
                // fim normal: tempo esgotado ou Ctrl+C
            }

            if (mic.ErroCaptura is not null || sistema.ErroCaptura is not null)
            {
                throw new InvalidOperationException("A captura de áudio parou inesperadamente.", mic.ErroCaptura ?? sistema.ErroCaptura);
            }

            var alvo = (long)((relogio.Elapsed.TotalMilliseconds - MargemMs) * Taxa / 1000);
            while (escritos < alvo)
            {
                var n = (int)Math.Min(alvo - escritos, bufMic.Length);
                var lidosMic = mic.Ler(bufMic.AsSpan(0, n));
                var lidosSis = sistema.Ler(bufSis.AsSpan(0, n));

                // Completa com silêncio o que o dispositivo não entregou (loopback mudo, atraso)
                bufMic.AsSpan(lidosMic, n - lidosMic).Clear();
                bufSis.AsSpan(lidosSis, n - lidosSis).Clear();
                estatisticas.PreenchidoMic += n - lidosMic;
                estatisticas.PreenchidoSistema += n - lidosSis;

                for (var i = 0; i < n; i++)
                {
                    var a = (short)(Math.Clamp(bufMic[i], -1f, 1f) * short.MaxValue);
                    var b = (short)(Math.Clamp(bufSis[i], -1f, 1f) * short.MaxValue);
                    BitConverter.TryWriteBytes(intercalado.AsSpan(i * 4), a);
                    BitConverter.TryWriteBytes(intercalado.AsSpan((i * 4) + 2), b);
                    estatisticas.Registrar(bufMic[i], bufSis[i], Taxa * JanelaMs / 1000, LimiarAtividade);
                }

                arquivo.Write(intercalado, 0, n * 4);
                escritos += n;
            }

            // Grava no disco a cada segundo: numa queda de energia perde-se no máximo ~1 s
            if (relogio.Elapsed - ultimoFlush >= TimeSpan.FromSeconds(1))
            {
                arquivo.Flush();
                ultimoFlush = relogio.Elapsed;
            }

            if (relogio.Elapsed - ultimoStatus >= TimeSpan.FromSeconds(1))
            {
                ultimoStatus = relogio.Elapsed;
                Console.Write($"\r● {relogio.Elapsed:hh\\:mm\\:ss}  mic {Barra(estatisticas.PicoMicRecente)}  sistema {Barra(estatisticas.PicoSistemaRecente)}  ");
                estatisticas.ZerarPicosRecentes();
            }
        }

        mic.Parar();
        sistema.Parar();
        estatisticas.AmostrasEscritas = escritos;
    }
}
catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
{
    Console.WriteLine();
    Console.Error.WriteLine($"Erro: {ex.Message} {ex.InnerException?.Message}");
    return 1;
}

relogio.Stop();
Console.WriteLine();
Console.WriteLine();
Relatorio(relogio.Elapsed);
return 0;

// ---------- Funções ----------
void Relatorio(TimeSpan duracao)
{
    string Seg(double s) => s.ToString("N1", cultura) + " s";
    string Pct(double p) => p.ToString("P1", cultura);
    double DriftMs(FonteCaptura f) => (f.TempoRecebido - duracao).TotalMilliseconds;

    var total = Math.Max(1, estatisticas.AmostrasEscritas);
    Console.WriteLine("──────── Resultado ────────");
    Console.WriteLine($"Duração gravada          : {TimeSpan.FromSeconds((double)estatisticas.AmostrasEscritas / Taxa):hh\\:mm\\:ss}");
    Console.WriteLine($"Formato mic / sistema    : {mic.Formato.SampleRate} Hz {mic.Formato.Channels}ch / {sistema.Formato.SampleRate} Hz {sistema.Formato.Channels}ch");
    Console.WriteLine();
    Console.WriteLine("Buracos preenchidos com silêncio (dispositivo não entregou dados):");
    Console.WriteLine($"  Microfone              : {Seg(estatisticas.PreenchidoMic / (double)Taxa)} ({Pct(estatisticas.PreenchidoMic / (double)total)})");
    Console.WriteLine($"  Sistema (loopback)     : {Seg(estatisticas.PreenchidoSistema / (double)Taxa)} ({Pct(estatisticas.PreenchidoSistema / (double)total)})");
    Console.WriteLine();
    Console.WriteLine("Drift (tempo entregue pelo dispositivo − relógio do PC):");
    Console.WriteLine($"  Microfone              : {DriftMs(mic).ToString("N0", cultura)} ms");
    Console.WriteLine($"  Sistema                : {DriftMs(sistema).ToString("N0", cultura)} ms (negativo é normal: o loopback para no silêncio)");
    Console.WriteLine($"  Descartado por excesso : mic {mic.AmostrasDescartadas} · sistema {sistema.AmostrasDescartadas} amostras");
    Console.WriteLine();
    Console.WriteLine("Atividade (janelas de 100 ms com som):");
    Console.WriteLine($"  Só microfone           : {Pct(estatisticas.Fracao(estatisticas.JanelasSoMic))}");
    Console.WriteLine($"  Só sistema             : {Pct(estatisticas.Fracao(estatisticas.JanelasSoSistema))}");
    Console.WriteLine($"  Os dois ao mesmo tempo : {Pct(estatisticas.Fracao(estatisticas.JanelasAmbos))}  ← alto sem fone de ouvido = eco provável");
    Console.WriteLine();
    Console.WriteLine("Próximo passo: transcrever cada canal e comparar");
    Console.WriteLine($"  ValidacaoWhisper --modelo <modelo> --audio {saida.Name} --canal 1");
    Console.WriteLine($"  ValidacaoWhisper --modelo <modelo> --audio {saida.Name} --canal 2");
}

static string Barra(float pico)
{
    var db = pico <= 0 ? -60 : Math.Max(-60, 20 * Math.Log10(pico));
    var n = (int)Math.Round((db + 60) / 6);
    return "[" + new string('█', n) + new string('·', 10 - n) + "]";
}

static (FileInfo Saida, int Minutos, string? Mic) LerArgumentos(string[] args)
{
    string? caminho = null;
    string? mic = null;
    var minutos = 5;
    var sobrescrever = false;

    for (var i = 0; i < args.Length; i++)
    {
        string Valor() => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
            ? args[++i]
            : throw new ArgumentException($"Faltou o valor de '{args[i]}'.");

        switch (args[i])
        {
            case "--saida": caminho = Valor(); break;
            case "--mic": mic = Valor(); break;
            case "--sobrescrever": sobrescrever = true; break;
            case "--minutos":
                if (!int.TryParse(Valor(), NumberStyles.None, CultureInfo.InvariantCulture, out minutos) || minutos is < 1 or > 240)
                {
                    throw new ArgumentException("--minutos deve ser entre 1 e 240.");
                }

                break;
            default: throw new ArgumentException($"Opção desconhecida: '{args[i]}'.");
        }
    }

    if (caminho is null)
    {
        throw new ArgumentException("Informe --saida.");
    }

    var arquivo = new FileInfo(Path.GetFullPath(caminho));
    if (!string.Equals(arquivo.Extension, ".wav", StringComparison.OrdinalIgnoreCase))
    {
        throw new ArgumentException("A saída deve ser um arquivo .wav.");
    }

    if (arquivo.Directory is { Exists: false })
    {
        throw new ArgumentException("A pasta da saída não existe.");
    }

    if (arquivo.Exists && !sobrescrever)
    {
        throw new ArgumentException($"{arquivo.Name} já existe. Use --sobrescrever para substituir.");
    }

    if (mic is { Length: > 100 })
    {
        throw new ArgumentException("--mic muito longo.");
    }

    return (arquivo, minutos, mic);
}

/// <summary>Contadores da gravação (acessados só pela thread do laço principal).</summary>
internal sealed class Estatisticas
{
    private int amostrasNaJanela;
    private double somaMic;
    private double somaSis;

    public long AmostrasEscritas { get; set; }
    public long PreenchidoMic { get; set; }
    public long PreenchidoSistema { get; set; }
    public long JanelasSoMic { get; private set; }
    public long JanelasSoSistema { get; private set; }
    public long JanelasAmbos { get; private set; }
    public long JanelasTotal { get; private set; }
    public float PicoMicRecente { get; private set; }
    public float PicoSistemaRecente { get; private set; }

    public void Registrar(float mic, float sis, int tamanhoJanela, float limiar)
    {
        PicoMicRecente = Math.Max(PicoMicRecente, Math.Abs(mic));
        PicoSistemaRecente = Math.Max(PicoSistemaRecente, Math.Abs(sis));
        somaMic += mic * mic;
        somaSis += sis * sis;

        if (++amostrasNaJanela < tamanhoJanela)
        {
            return;
        }

        var ativoMic = Math.Sqrt(somaMic / amostrasNaJanela) > limiar;
        var ativoSis = Math.Sqrt(somaSis / amostrasNaJanela) > limiar;
        JanelasTotal++;
        if (ativoMic && ativoSis)
        {
            JanelasAmbos++;
        }
        else if (ativoMic)
        {
            JanelasSoMic++;
        }
        else if (ativoSis)
        {
            JanelasSoSistema++;
        }

        amostrasNaJanela = 0;
        somaMic = somaSis = 0;
    }

    public void ZerarPicosRecentes() => PicoMicRecente = PicoSistemaRecente = 0;

    public double Fracao(long janelas) => JanelasTotal == 0 ? 0 : (double)janelas / JanelasTotal;
}
