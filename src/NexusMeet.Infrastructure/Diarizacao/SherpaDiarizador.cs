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
public sealed partial class SherpaDiarizador(IOptions<OpcoesNexusMeet> opcoes, ILogger<SherpaDiarizador> log, RepositorioVozes? vozes = null) : IDiarizador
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

    public Task<ResultadoDiarizacao> DiarizarAsync(string caminhoAudio, Canal canal, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoAudio);

        // Biblioteca nativa síncrona: roda fora da thread que chamou
        return Task.Run(() => Diarizar(caminhoAudio, canal, ct), ct);
    }

    /// <summary>Nome do arquivo do modelo de embedding: impressões de modelos diferentes não são comparáveis.</summary>
    public string ModeloImpressao => Path.GetFileName(config.ModeloEmbedding);

    /// <summary>
    /// Impressão de voz de um falante a partir dos trechos dele numa reunião (até 60 s de fala),
    /// para cadastrar a voz. Lê só os trechos necessários do WAV.
    /// </summary>
    public Task<float[]> CalcularImpressaoAsync(string caminhoWav, Canal canal, IEnumerable<(TimeSpan Inicio, TimeSpan Fim)> trechos, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caminhoWav);
        var lista = trechos.ToList();
        return Task.Run(() =>
        {
            var embedding = WhisperTranscritor.ResolverCaminho(config.ModeloEmbedding);
            ConferirModelo(embedding, config.Sha256Embedding);
            using var extrator = new SpeakerEmbeddingExtractor(new SpeakerEmbeddingExtractorConfig { Model = embedding, NumThreads = 2 });
            using var fluxo = extrator.CreateStream();
            using var leitor = new WaveFileReader(caminhoWav);
            var formato = leitor.WaveFormat;
            if (formato.SampleRate != TaxaAmostragem || (int)canal > formato.Channels)
            {
                throw new InvalidDataException("Áudio em formato inesperado.");
            }

            var usado = TimeSpan.Zero;
            foreach (var (inicio, fim) in lista.Where(t => t.Fim - t.Inicio >= TimeSpan.FromSeconds(1)).OrderByDescending(t => t.Fim - t.Inicio))
            {
                ct.ThrowIfCancellationRequested();
                var frames = (int)Math.Min((fim - inicio).TotalSeconds * TaxaAmostragem, TaxaAmostragem * 20);
                leitor.Position = Math.Min((long)(inicio.TotalSeconds * TaxaAmostragem) * formato.BlockAlign, leitor.Length);
                var intercalado = new float[frames * formato.Channels];
                var lidas = leitor.ToSampleProvider().Read(intercalado.AsSpan());
                var mono = new float[lidas / formato.Channels];
                for (var i = 0; i < mono.Length; i++)
                {
                    mono[i] = intercalado[(i * formato.Channels) + ((int)canal - 1)];
                }

                fluxo.AcceptWaveform(TaxaAmostragem, mono);
                usado += TimeSpan.FromSeconds((double)mono.Length / TaxaAmostragem);
                if (usado >= TimeSpan.FromSeconds(60))
                {
                    break;
                }
            }

            fluxo.InputFinished();
            if (usado < TimeSpan.FromSeconds(5) || !extrator.IsReady(fluxo))
            {
                throw new InvalidDataException("Fala insuficiente para cadastrar a voz (mínimo de 5 segundos).");
            }

            return Normalizar(extrator.Compute(fluxo));
        }, ct);
    }

    private ResultadoDiarizacao Diarizar(string caminhoAudio, Canal canal, CancellationToken ct)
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

        var nomes = Reconhecer(globais, Path.GetFileName(embedding));
        LogDiarizado(log, canal, globais.Count, trechos.Count, nomes.Count);
        return new ResultadoDiarizacao(trechos, nomes);
    }

    /// <summary>
    /// Compara cada falante com as vozes cadastradas (mesmo modelo). Cada voz cadastrada é usada no máximo
    /// uma vez, começando pelos pares mais parecidos.
    /// </summary>
    private Dictionary<string, string> Reconhecer(List<VozGlobal> globais, string modelo)
    {
        var nomes = new Dictionary<string, string>();
        IReadOnlyList<VozCadastrada> cadastradas;
        try
        {
            cadastradas = vozes?.Listar().Where(v => v.Modelo == modelo).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            LogVozesIlegiveis(log, ex.GetType().Name);
            return nomes;
        }

        var pares = from g in globais
                    where g.Centro is not null
                    from v in cadastradas
                    where v.Impressao.Length == g.Centro!.Length
                    let s = Cosseno(g.Centro!, v.Impressao)
                    where s >= config.LimiarReconhecimento
                    orderby s descending
                    select (g.Id, v.Nome);
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, nome) in pares)
        {
            if (!nomes.ContainsKey(id) && usados.Add(nome))
            {
                nomes[id] = nome;
            }
        }

        return nomes;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Diarização do canal {Canal}: {Falantes} falantes, {Trechos} trechos, {Reconhecidos} vozes reconhecidas")]
    private static partial void LogDiarizado(ILogger logger, Canal canal, int falantes, int trechos, int reconhecidos);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Vozes cadastradas ilegíveis ({Tipo}); segue sem reconhecimento")]
    private static partial void LogVozesIlegiveis(ILogger logger, string tipo);
}
