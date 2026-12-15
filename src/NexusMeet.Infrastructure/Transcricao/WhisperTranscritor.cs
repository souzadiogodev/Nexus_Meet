using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using Whisper.net;

namespace NexusMeet.Infrastructure.Transcricao;

/// <summary>
/// Transcrição local com Whisper.net (whisper.cpp). Nada sai da máquina.
/// <para>Memória: o canal é processado em blocos (padrão 10 min) gravados em arquivos temporários,
/// então o consumo não cresce com a duração da reunião (≈ 40 MB de áudio por vez + o modelo).</para>
/// <para>Alucinações (confirmadas na Fase 0): blocos em silêncio não vão para o Whisper e
/// segmentos com alta probabilidade de "sem fala" são descartados.</para>
/// </summary>
public sealed partial class WhisperTranscritor : ITranscritor, IDisposable
{
    /// <summary>Pasta de temporários (dentro de %TEMP%, acessível só ao usuário). Apagada ao fim de cada canal.</summary>
    public static readonly string PastaTemporariaRaiz = Path.Combine(Path.GetTempPath(), "NexusMeet");

    private readonly OpcoesWhisper opcoes;
    private readonly ILogger<WhisperTranscritor> log;
    private readonly string caminhoModelo;
    private readonly SemaphoreSlim carga = new(1, 1);
    private WhisperFactory? fabrica;
    private bool descartado;

    public WhisperTranscritor(IOptions<OpcoesNexusMeet> opcoes, ILogger<WhisperTranscritor> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.opcoes = opcoes.Value.Whisper;
        this.log = log;
        caminhoModelo = ResolverCaminho(this.opcoes.Modelo);
    }

    public string Modelo => Path.GetFileNameWithoutExtension(caminhoModelo);

    /// <summary>Indica se o modelo está carregado na memória.</summary>
    public bool ModeloCarregado => fabrica is not null;

    public async Task<IReadOnlyList<Segmento>> TranscreverAsync(string caminhoAudio, Canal canal, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoAudio);
        ObjectDisposedException.ThrowIf(descartado, this);

        var pasta = Directory.CreateDirectory(Path.Combine(PastaTemporariaRaiz, Guid.NewGuid().ToString("N"))).FullName;
        var segmentos = new List<Segmento>();
        var descartados = 0;
        var blocosSilenciosos = 0;
        try
        {
            var tamanhoBloco = TimeSpan.FromMinutes(Math.Clamp(opcoes.MinutosPorBloco, 1, 30));
            foreach (var bloco in ConversorAudio.DividirEmBlocos(caminhoAudio, (int)canal, pasta, tamanhoBloco))
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (!bloco.TemSom)
                    {
                        blocosSilenciosos++;
                        continue;
                    }

                    descartados += await TranscreverBlocoAsync(bloco, canal, segmentos, ct);
                }
                finally
                {
                    File.Delete(bloco.Arquivo); // o bloco é áudio do cliente: não fica no disco
                }
            }
        }
        finally
        {
            ApagarPasta(pasta);
        }

        LogTranscrito(log, canal, segmentos.Count, descartados, blocosSilenciosos);
        return segmentos;
    }

    /// <summary>Libera a memória do modelo (centenas de MB) quando a fila fica ociosa. Recarrega sob demanda.</summary>
    public void LiberarRecursos()
    {
        if (!carga.Wait(0))
        {
            return; // em uso
        }

        try
        {
            if (fabrica is not null)
            {
                fabrica.Dispose();
                fabrica = null;
                LogModeloLiberado(log, Modelo);
            }
        }
        finally
        {
            carga.Release();
        }
    }

    /// <summary>Apaga temporários deixados por uma execução interrompida (queda de energia, app encerrado).</summary>
    public static void LimparTemporarios()
    {
        if (Directory.Exists(PastaTemporariaRaiz))
        {
            ApagarPasta(PastaTemporariaRaiz);
        }
    }

    public void Dispose()
    {
        if (descartado)
        {
            return;
        }

        descartado = true;
        fabrica?.Dispose();
        fabrica = null;
        carga.Dispose();
    }

    private async Task<int> TranscreverBlocoAsync(BlocoAudio bloco, Canal canal, List<Segmento> segmentos, CancellationToken ct)
    {
        await carga.WaitAsync(ct);
        try
        {
            var fabricaCarregada = await CarregarSeNecessarioAsync(ct);
            await using var processador = fabricaCarregada.CreateBuilder()
                .WithLanguage(opcoes.Idioma)
                .WithThreads(opcoes.Threads > 0 ? opcoes.Threads : Environment.ProcessorCount)
                .WithNoSpeechThreshold(opcoes.LimiteSemFala)
                .Build();

            await using var fluxo = new FileStream(bloco.Arquivo, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            var descartados = 0;
            await foreach (var s in processador.ProcessAsync(fluxo, ct))
            {
                if (s.NoSpeechProbability > opcoes.LimiteSemFala || string.IsNullOrWhiteSpace(s.Text))
                {
                    descartados++;
                    continue;
                }

                // Tempos do Whisper são relativos ao bloco; limita ao fim do bloco
                var fim = s.End > bloco.Duracao ? bloco.Duracao : s.End;
                segmentos.Add(new Segmento(bloco.Inicio + s.Start, bloco.Inicio + fim, canal, s.Text.Trim()));
            }

            return descartados;
        }
        finally
        {
            carga.Release();
        }
    }

    /// <summary>Deve ser chamado com <see cref="carga"/> adquirido.</summary>
    private async Task<WhisperFactory> CarregarSeNecessarioAsync(CancellationToken ct)
    {
        if (fabrica is not null)
        {
            return fabrica;
        }

        if (!File.Exists(caminhoModelo))
        {
            throw new FileNotFoundException($"Modelo Whisper não encontrado: {Path.GetFileName(caminhoModelo)}. Baixe-o para a pasta de modelos (ver docs/STACK.md).");
        }

        if (!string.IsNullOrWhiteSpace(opcoes.Sha256))
        {
            await using var fluxo = new FileStream(caminhoModelo, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fluxo, ct));
            if (!string.Equals(hash, opcoes.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("O SHA-256 do modelo Whisper não confere. O arquivo pode estar corrompido ou adulterado.");
            }
        }

        fabrica = WhisperFactory.FromPath(caminhoModelo);
        LogModeloCarregado(log, Modelo);
        return fabrica;
    }

    private static void ApagarPasta(string pasta)
    {
        try
        {
            Directory.Delete(pasta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Arquivo preso (antivírus, indexador): sobra é apagada por LimparTemporarios na próxima inicialização
        }
    }

    /// <summary>Caminhos relativos partem da pasta do executável (docs/ARQUITETURA.md).</summary>
    internal static string ResolverCaminho(string caminho) =>
        Path.IsPathFullyQualified(caminho) ? caminho : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, caminho));

    [LoggerMessage(Level = LogLevel.Information, Message = "Modelo carregado: {Modelo}")]
    private static partial void LogModeloCarregado(ILogger logger, string modelo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Modelo liberado da memória: {Modelo}")]
    private static partial void LogModeloLiberado(ILogger logger, string modelo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Canal {Canal}: {Segmentos} segmentos ({Descartados} sem fala descartados, {Silenciosos} blocos em silêncio)")]
    private static partial void LogTranscrito(ILogger logger, Canal canal, int segmentos, int descartados, int silenciosos);
}
