using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Transcricao;
using SherpaOnnx;

namespace NexusMeet.Infrastructure.Diarizacao;

/// <summary>
/// Diarização local com sherpa-onnx (segmentação pyannote + embedding de voz 3D-Speaker). Nada sai da máquina.
/// <para>Memória: o sherpa precisa do áudio inteiro em <c>float[]</c> (≈ 920 MB para 4 h). Por isso o canal é
/// diarizado em blocos (padrão 20 min ≈ 77 MB) e os falantes de blocos diferentes são ligados pela voz:
/// cada falante local vira uma "impressão de voz" (embedding) comparada por similaridade de cosseno.</para>
/// <para>Modelos e objetos nativos são criados por chamada e liberados no fim: não ficam ocupando memória.</para>
/// </summary>
public sealed partial class SherpaDiarizador(IOptions<OpcoesNexusMeet> opcoes, ILogger<SherpaDiarizador> log) : IDiarizador
{
    private const int TaxaAmostragem = 16_000;

    /// <summary>Até quanto áudio de cada falante entra na impressão de voz (mais = melhor e mais lento).</summary>
    private static readonly TimeSpan AudioMaximoPorFalante = TimeSpan.FromSeconds(30);

    private readonly OpcoesDiarizacao config = opcoes.Value.Diarizacao;

    /// <summary>Indica se os modelos configurados existem (usado no registro do serviço).</summary>
    public static bool ModelosDisponiveis(OpcoesDiarizacao config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return File.Exists(WhisperTranscritor.ResolverCaminho(config.ModeloSegmentacao))
            && File.Exists(WhisperTranscritor.ResolverCaminho(config.ModeloEmbedding));
    }

    public Task<IReadOnlyList<TrechoFalante>> DiarizarAsync(string caminhoAudio, Canal canal, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoAudio);

        // Biblioteca nativa síncrona: roda fora da thread que chamou
        return Task.Run<IReadOnlyList<TrechoFalante>>(() => Diarizar(caminhoAudio, canal, ct), ct);
    }

    private List<TrechoFalante> Diarizar(string caminhoAudio, Canal canal, CancellationToken ct)
    {
        var segmentacao = WhisperTranscritor.ResolverCaminho(config.ModeloSegmentacao);
        var embedding = WhisperTranscritor.ResolverCaminho(config.ModeloEmbedding);
        ConferirModelo(segmentacao, config.Sha256Segmentacao);
        ConferirModelo(embedding, config.Sha256Embedding);

        var threads = config.Threads > 0 ? config.Threads : Math.Max(1, Environment.ProcessorCount / 2);
        var cfg = new OfflineSpeakerDiarizationConfig();
        cfg.Segmentation.Pyannote.Model = segmentacao;
        cfg.Segmentation.NumThreads = threads;
        cfg.Embedding.Model = embedding;
        cfg.Embedding.NumThreads = threads;
        cfg.Clustering.NumClusters = config.NumeroFalantes > 0 ? config.NumeroFalantes : -1;
        cfg.Clustering.Threshold = config.LimiarAgrupamento;
        cfg.MinDurationOn = 0.3f;
        cfg.MinDurationOff = 0.5f;

        var extratorCfg = new SpeakerEmbeddingExtractorConfig { Model = embedding, NumThreads = threads };

        using var diarizador = new OfflineSpeakerDiarization(cfg);
        using var extrator = new SpeakerEmbeddingExtractor(extratorCfg);

        var globais = new List<VozGlobal>();
        var trechos = new List<TrechoFalante>();
        var pasta = Directory.CreateDirectory(Path.Combine(WhisperTranscritor.PastaTemporariaRaiz, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var tamanho = TimeSpan.FromMinutes(Math.Clamp(config.MinutosPorBloco, 1, 30));
            foreach (var bloco in ConversorAudio.DividirEmBlocos(caminhoAudio, (int)canal, pasta, tamanho))
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (bloco.TemSom)
                    {
                        DiarizarBloco(bloco, diarizador, extrator, globais, trechos, ct);
                    }
                }
                finally
                {
                    File.Delete(bloco.Arquivo); // áudio do cliente não fica no disco
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(pasta, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // sobra é limpa na próxima inicialização
            }
        }

        LogDiarizado(log, canal, globais.Count, trechos.Count);
        return trechos;
    }

    private void DiarizarBloco(BlocoAudio bloco, OfflineSpeakerDiarization diarizador, SpeakerEmbeddingExtractor extrator,
        List<VozGlobal> globais, List<TrechoFalante> trechos, CancellationToken ct)
    {
        var amostras = LerAmostras(bloco.Arquivo);

        // O callback permite abortar o processamento nativo quando o app fecha (retorno != 0 interrompe)
        OfflineSpeakerDiarizationProgressCallback progresso = (_, _, _) => ct.IsCancellationRequested ? 1 : 0;
        var segmentos = diarizador.ProcessWithCallback(amostras, progresso, IntPtr.Zero);
        GC.KeepAlive(progresso);
        ct.ThrowIfCancellationRequested();

        // Liga cada falante deste bloco a um falante global pela voz
        var mapa = new Dictionary<int, string>();
        foreach (var grupo in segmentos.GroupBy(s => s.Speaker))
        {
            var voz = ImpressaoDeVoz(extrator, amostras, grupo);
            mapa[grupo.Key] = voz is null ? NovoFalante(globais, null) : Associar(globais, voz);
        }

        foreach (var s in segmentos)
        {
            trechos.Add(new TrechoFalante(
                bloco.Inicio + TimeSpan.FromSeconds(s.Start),
                bloco.Inicio + TimeSpan.FromSeconds(Math.Min(s.End, bloco.Duracao.TotalSeconds)),
                mapa[s.Speaker]));
        }
    }

    /// <summary>Embedding médio do falante, usando seus trechos mais longos (até 30 s).</summary>
    private static float[]? ImpressaoDeVoz(SpeakerEmbeddingExtractor extrator, float[] amostras, IEnumerable<OfflineSpeakerDiarizationSegment> trechos)
    {
        using var fluxo = extrator.CreateStream();
        var usado = TimeSpan.Zero;
        foreach (var t in trechos.OrderByDescending(t => t.End - t.Start))
        {
            var inicio = Math.Clamp((int)(t.Start * TaxaAmostragem), 0, amostras.Length);
            var fim = Math.Clamp((int)(t.End * TaxaAmostragem), inicio, amostras.Length);
            if (fim - inicio < TaxaAmostragem / 2)
            {
                continue; // trechos muito curtos atrapalham a impressão
            }

            fluxo.AcceptWaveform(TaxaAmostragem, amostras[inicio..fim]);
            usado += TimeSpan.FromSeconds((double)(fim - inicio) / TaxaAmostragem);
            if (usado >= AudioMaximoPorFalante)
            {
                break;
            }
        }

        fluxo.InputFinished();
        return usado > TimeSpan.Zero && extrator.IsReady(fluxo) ? Normalizar(extrator.Compute(fluxo)) : null;
    }

    private string Associar(List<VozGlobal> globais, float[] voz)
    {
        VozGlobal? melhor = null;
        var melhorSimilaridade = float.MinValue;
        foreach (var g in globais.Where(g => g.Centro is not null))
        {
            var s = Cosseno(g.Centro!, voz);
            if (s > melhorSimilaridade)
            {
                (melhor, melhorSimilaridade) = (g, s);
            }
        }

        if (melhor is null || melhorSimilaridade < config.LimiarMesmoFalante)
        {
            return NovoFalante(globais, voz);
        }

        // Média móvel: a impressão do falante melhora a cada bloco
        for (var i = 0; i < voz.Length; i++)
        {
            melhor.Centro![i] = ((melhor.Centro[i] * melhor.Amostras) + voz[i]) / (melhor.Amostras + 1);
        }

        melhor.Amostras++;
        Normalizar(melhor.Centro!);
        return melhor.Id;
    }

    private static string NovoFalante(List<VozGlobal> globais, float[]? voz)
    {
        var id = $"F{globais.Count + 1}";
        globais.Add(new VozGlobal(id) { Centro = voz });
        return id;
    }

    internal static float Cosseno(float[] a, float[] b)
    {
        float soma = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            soma += a[i] * b[i];
        }

        return soma; // vetores já normalizados
    }

    internal static float[] Normalizar(float[] v)
    {
        var norma = MathF.Sqrt(v.Sum(x => x * x));
        if (norma > 0)
        {
            for (var i = 0; i < v.Length; i++)
            {
                v[i] /= norma;
            }
        }

        return v;
    }

    private static float[] LerAmostras(string arquivo)
    {
        using var leitor = new WaveFileReader(arquivo);
        if (leitor.WaveFormat.SampleRate != TaxaAmostragem || leitor.WaveFormat.Channels != 1)
        {
            throw new InvalidDataException("Bloco de áudio em formato inesperado.");
        }

        var provedor = leitor.ToSampleProvider();
        var amostras = new float[leitor.SampleCount];
        var lidas = 0;
        int n;
        while (lidas < amostras.Length && (n = provedor.Read(amostras.AsSpan(lidas))) > 0)
        {
            lidas += n;
        }

        return lidas == amostras.Length ? amostras : amostras[..lidas];
    }

    private static void ConferirModelo(string caminho, string? sha256)
    {
        if (!File.Exists(caminho))
        {
            throw new FileNotFoundException($"Modelo de diarização não encontrado: {Path.GetFileName(caminho)} (ver docs/STACK.md).");
        }

        if (!string.IsNullOrWhiteSpace(sha256))
        {
            using var fluxo = File.OpenRead(caminho);
            var hash = Convert.ToHexStringLower(SHA256.HashData(fluxo));
            if (!string.Equals(hash, sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"O SHA-256 do modelo {Path.GetFileName(caminho)} não confere.");
            }
        }
    }

    private sealed class VozGlobal(string id)
    {
        public string Id { get; } = id;

        public float[]? Centro { get; set; }

        public int Amostras { get; set; } = 1;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Diarização do canal {Canal}: {Falantes} falantes, {Trechos} trechos")]
    private static partial void LogDiarizado(ILogger logger, Canal canal, int falantes, int trechos);
}
