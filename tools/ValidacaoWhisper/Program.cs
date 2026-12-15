// Fase 0 · Validação do Whisper
// Transcreve um áudio em PT-BR e mede o tempo, para escolher o modelo de cada máquina.
// Não envia nada para a internet: o modelo é lido do disco.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Transcricao;
using NexusMeet.Tools.ValidacaoWhisper;
using Whisper.net;

Console.OutputEncoding = Encoding.UTF8;
var cultura = CultureInfo.GetCultureInfo("pt-BR");

if (args.Length == 0 || args.Contains("--ajuda") || args.Contains("-h"))
{
    Console.WriteLine(Opcoes.Ajuda);
    return args.Length == 0 ? 1 : 0;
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
    Console.Error.WriteLine(Opcoes.Ajuda);
    return 2;
}

using var cancelamento = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancelamento.Cancel();
    Console.Error.WriteLine("Cancelando...");
};

try
{
    // 1. Integridade do modelo
    Console.WriteLine($"Modelo  : {opcoes.Modelo.Name} ({opcoes.Modelo.Length / 1024d / 1024d:N0} MB)");
    var sha = await CalcularSha256Async(opcoes.Modelo, cancelamento.Token);
    Console.WriteLine($"SHA-256 : {sha}");
    if (opcoes.Sha256Esperado is not null && !string.Equals(sha, opcoes.Sha256Esperado, StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Erro: o SHA-256 do modelo não confere. O arquivo pode estar corrompido ou adulterado.");
        return 3;
    }

    // 2. Conversão do áudio
    var relogio = Stopwatch.StartNew();
    var (wav, duracao, canais) = ConversorAudio.Converter(opcoes.Audio, opcoes.Canal);
    await using var _ = wav;
    var tempoConversao = relogio.Elapsed;
    Console.WriteLine($"Áudio   : {opcoes.Audio.Name} · {duracao:hh\\:mm\\:ss} · {canais} canal(is)"
        + (opcoes.Canal is null ? string.Empty : $" · usando canal {opcoes.Canal}"));
    Console.WriteLine($"Threads : {opcoes.Threads} · Idioma: {opcoes.Idioma} · Decodificação: "
        + (opcoes.Feixe > 1 ? $"beam search ({opcoes.Feixe})" : "greedy"));
    Console.WriteLine();

    // 3. Carregamento do modelo
    relogio.Restart();
    using var fabrica = WhisperFactory.FromPath(opcoes.Modelo.FullName);
    await using var processador = fabrica.CreateBuilder()
        .WithLanguage(opcoes.Idioma)
        .WithThreads(opcoes.Threads)
        .ComFeixe(opcoes.Feixe)
        .Build();
    var tempoCarga = relogio.Elapsed;

    // 4. Transcrição
    relogio.Restart();
    var linhas = new List<string>();
    await foreach (var segmento in processador.ProcessAsync(wav, cancelamento.Token))
    {
        var texto = segmento.Text.Trim();
        if (texto.Length == 0)
        {
            continue;
        }

        var linha = $"[{segmento.Start:hh\\:mm\\:ss}] {texto}";
        linhas.Add(linha);
        Console.WriteLine(linha);
    }

    var tempoTranscricao = relogio.Elapsed;

    // 5. Resultado
    var fatorTempoReal = duracao.TotalSeconds > 0 ? tempoTranscricao.TotalSeconds / duracao.TotalSeconds : 0;
    Console.WriteLine();
    Console.WriteLine("──────── Resultado ────────");
    Console.WriteLine($"Conversão do áudio : {tempoConversao.TotalSeconds.ToString("N1", cultura)} s");
    Console.WriteLine($"Carga do modelo    : {tempoCarga.TotalSeconds.ToString("N1", cultura)} s");
    Console.WriteLine($"Transcrição        : {tempoTranscricao.TotalSeconds.ToString("N1", cultura)} s");
    Console.WriteLine($"Fator tempo real   : {fatorTempoReal.ToString("N2", cultura)}x (abaixo de 1 = mais rápido que o áudio)");
    Console.WriteLine($"Estimativa 10 min  : {TimeSpan.FromMinutes(10 * fatorTempoReal):mm\\:ss}");
    Console.WriteLine($"Segmentos          : {linhas.Count}");

    if (opcoes.Saida is not null)
    {
        var conteudo = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"# Transcrição: {opcoes.Audio.Name}")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Modelo `{opcoes.Modelo.Name}` · fator tempo real {fatorTempoReal.ToString("N2", cultura)}x")
            .AppendLine()
            .AppendJoin(Environment.NewLine, linhas)
            .AppendLine()
            .ToString();
        await File.WriteAllTextAsync(opcoes.Saida.FullName, conteudo, Encoding.UTF8, cancelamento.Token);
        Console.WriteLine($"Salvo em           : {opcoes.Saida.Name}");
    }

    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelado.");
    return 130;
}
catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Erro: {ex.Message}");
    return 1;
}

static async Task<string> CalcularSha256Async(FileInfo arquivo, CancellationToken ct)
{
    await using var fluxo = arquivo.OpenRead();
    var hash = await SHA256.HashDataAsync(fluxo, ct);
    return Convert.ToHexStringLower(hash);
}
