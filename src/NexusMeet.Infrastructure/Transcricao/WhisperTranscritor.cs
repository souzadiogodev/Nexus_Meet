using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using Whisper.net;

namespace NexusMeet.Infrastructure.Transcricao;

/// <summary>
/// Transcrição local com Whisper.net (whisper.cpp). Nada sai da máquina.
/// Defesas contra alucinação em silêncio (confirmada na Fase 0):
/// canal sem som é ignorado; segmentos com alta probabilidade de "sem fala" são descartados.
/// </summary>
public sealed partial class WhisperTranscritor : ITranscritor, IDisposable
{
    /// <summary>RMS abaixo disso (≈ -45 dBFS) em todo o canal = canal em silêncio.</summary>
    internal const float LimiarCanalComSom = 0.006f;

    private readonly OpcoesWhisper opcoes;
    private readonly ILogger<WhisperTranscritor> log;
    private readonly string caminhoModelo;
    private readonly SemaphoreSlim carga = new(1, 1);
    private WhisperFactory? fabrica;

    public WhisperTranscritor(IOptions<OpcoesNexusMeet> opcoes, ILogger<WhisperTranscritor> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.opcoes = opcoes.Value.Whisper;
        this.log = log;
        caminhoModelo = ResolverCaminho(this.opcoes.Modelo);
    }

    public string Modelo => Path.GetFileNameWithoutExtension(caminhoModelo);

    public async Task<IReadOnlyList<Segmento>> TranscreverAsync(string caminhoAudio, Canal canal, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoAudio);
        var (wav, temSom) = ExtrairCanal(caminhoAudio, canal);
        await using var _ = wav;

        if (!temSom)
        {
            LogCanalSilencioso(log, canal);
            return [];
        }

        var fabricaCarregada = await ObterFabricaAsync(ct);
        await using var processador = fabricaCarregada.CreateBuilder()
            .WithLanguage(opcoes.Idioma)
            .WithThreads(opcoes.Threads > 0 ? opcoes.Threads : Environment.ProcessorCount)
            .WithNoSpeechThreshold(opcoes.LimiteSemFala)
            .Build();

        var segmentos = new List<Segmento>();
        var descartados = 0;
        await foreach (var s in processador.ProcessAsync(wav, ct))
        {
            if (s.NoSpeechProbability > opcoes.LimiteSemFala || string.IsNullOrWhiteSpace(s.Text))
            {
                descartados++;
                continue;
            }

            segmentos.Add(new Segmento(s.Start, s.End, canal, s.Text.Trim()));
        }

        LogTranscrito(log, canal, segmentos.Count, descartados);
        return segmentos;
    }

    public void Dispose()
    {
        fabrica?.Dispose();
        carga.Dispose();
    }

    /// <summary>Extrai um canal como WAV mono 16 kHz e informa se há som nele.</summary>
    internal static (MemoryStream Wav, bool TemSom) ExtrairCanal(string caminhoAudio, Canal canal)
    {
        int canais;
        using (var leitor = new WaveFileReader(caminhoAudio))
        {
            canais = leitor.WaveFormat.Channels;
        }

        // Áudio mono (importado) tem só um canal: serve para os dois casos.
        int? indice = canais == 1 ? null : (int)canal;
        var (wav, _, _) = ConversorAudio.Converter(new FileInfo(caminhoAudio), indice);
        return (wav, TemSom(wav));
    }

    /// <summary>Procura alguma janela de 100 ms com RMS acima do limiar.</summary>
    internal static bool TemSom(MemoryStream wav)
    {
        var posicao = wav.Position;
        try
        {
            using var leitor = new WaveFileReader(new NaoFechar(wav));
            var amostras = leitor.ToSampleProvider();
            var janela = new float[leitor.WaveFormat.SampleRate / 10];
            int lidas;
            while ((lidas = amostras.Read(janela.AsSpan())) > 0)
            {
                double soma = 0;
                for (var i = 0; i < lidas; i++)
                {
                    soma += janela[i] * janela[i];
                }

                if (Math.Sqrt(soma / lidas) > LimiarCanalComSom)
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            wav.Position = posicao;
        }
    }

    private async Task<WhisperFactory> ObterFabricaAsync(CancellationToken ct)
    {
        if (fabrica is not null)
        {
            return fabrica;
        }

        await carga.WaitAsync(ct);
        try
        {
            if (fabrica is null)
            {
                if (!File.Exists(caminhoModelo))
                {
                    throw new FileNotFoundException($"Modelo Whisper não encontrado: {Path.GetFileName(caminhoModelo)}. Baixe-o para a pasta de modelos (ver docs/STACK.md).");
                }

                if (!string.IsNullOrWhiteSpace(opcoes.Sha256))
                {
                    await ConferirSha256Async(ct);
                }

                fabrica = WhisperFactory.FromPath(caminhoModelo);
                LogModeloCarregado(log, Modelo);
            }

            return fabrica;
        }
        finally
        {
            carga.Release();
        }
    }

    private async Task ConferirSha256Async(CancellationToken ct)
    {
        await using var fluxo = File.OpenRead(caminhoModelo);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fluxo, ct));
        if (!string.Equals(hash, opcoes.Sha256!.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("O SHA-256 do modelo Whisper não confere. O arquivo pode estar corrompido ou adulterado.");
        }
    }

    /// <summary>Caminhos relativos partem da pasta do executável (docs/ARQUITETURA.md).</summary>
    internal static string ResolverCaminho(string caminho) =>
        Path.IsPathFullyQualified(caminho) ? caminho : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, caminho));

    [LoggerMessage(Level = LogLevel.Information, Message = "Modelo carregado: {Modelo}")]
    private static partial void LogModeloCarregado(ILogger logger, string modelo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Canal {Canal} em silêncio: não transcrito")]
    private static partial void LogCanalSilencioso(ILogger logger, Canal canal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Canal {Canal}: {Segmentos} segmentos ({Descartados} descartados como sem fala)")]
    private static partial void LogTranscrito(ILogger logger, Canal canal, int segmentos, int descartados);

    /// <summary>Evita que o leitor feche o MemoryStream compartilhado.</summary>
    private sealed class NaoFechar(Stream interno) : Stream
    {
        public override bool CanRead => interno.CanRead;
        public override bool CanSeek => interno.CanSeek;
        public override bool CanWrite => false;
        public override long Length => interno.Length;

        public override long Position
        {
            get => interno.Position;
            set => interno.Position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => interno.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => interno.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
