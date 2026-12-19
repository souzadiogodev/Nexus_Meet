using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Video;

/// <summary>
/// Onde ficam os vídeos (RN26): só nesta máquina, em %LOCALAPPDATA%\NexusMeet\videos\&lt;cliente&gt;\&lt;id&gt;\,
/// fora da PastaRaiz. O meta.json (sincronizado) não fica sabendo dos vídeos: a lista de trechos fica num
/// <c>trechos.json</c> ao lado deles. Também aplica a retenção própria do vídeo (dias e limite em GB).
/// </summary>
public sealed partial class ArquivosVideo
{
    public const string NomeIndice = "trechos.json";
    private const long TamanhoMaximoIndice = 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly OpcoesVideo opcoes;
    private readonly TimeProvider relogio;
    private readonly ILogger<ArquivosVideo> log;
    private readonly Lock trava = new();
    private string? pastaEmUso;

    public ArquivosVideo(IOptions<OpcoesNexusMeet> opcoes, TimeProvider relogio, ILogger<ArquivosVideo> log, string? raizPadrao = null)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.opcoes = opcoes.Value.Video;
        this.relogio = relogio;
        this.log = log;
        Raiz = EscolherRaiz(opcoes.Value, raizPadrao ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusMeet", "videos"));
    }

    public string Raiz { get; }

    /// <summary>Video:Ativo do appsettings.json: mostra ou esconde o recurso.</summary>
    public bool Ativo => opcoes.Ativo;

    public ConfigCaptura Config => ConfigCaptura.De(opcoes);

    /// <summary>Pasta da reunião com vídeo gravando agora: a retenção não toca nela.</summary>
    public string? PastaEmUso
    {
        get
        {
            lock (trava)
            {
                return pastaEmUso;
            }
        }

        set
        {
            lock (trava)
            {
                pastaEmUso = value;
            }
        }
    }

    public string PastaDa(Reuniao reuniao)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        return ArquivosSeguros.CombinarDentroDe(Raiz, reuniao.Cliente, reuniao.Id);
    }

    public bool TemVideos(Reuniao reuniao)
    {
        var pasta = PastaDa(reuniao);
        return Directory.Exists(pasta) && Directory.EnumerateFiles(pasta, "*" + RegrasVideo.Extensao).Any();
    }

    /// <summary>Há espaço para começar (ou continuar) um vídeo sem apertar o áudio.</summary>
    public bool EspacoSuficiente()
    {
        try
        {
            Directory.CreateDirectory(Raiz);
            var livre = new DriveInfo(Path.GetPathRoot(Raiz)!).AvailableFreeSpace;
            return livre >= (long)Math.Max(0, opcoes.MinimoEspacoLivreMb) * 1024 * 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Acrescenta os trechos ao índice da reunião (escrita atômica).</summary>
    public async Task RegistrarAsync(Reuniao reuniao, IReadOnlyList<TrechoVideo> trechos, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(trechos);
        if (trechos.Count == 0)
        {
            return;
        }

        var pasta = PastaDa(reuniao);
        Directory.CreateDirectory(pasta);
        var todos = (await ListarAsync(reuniao, ct)).Concat(trechos).ToList();
        await ArquivosSeguros.GravarAtomicoAsync(Path.Combine(pasta, NomeIndice), JsonSerializer.Serialize(todos, Json), ct);
    }

    /// <summary>Trechos registrados da reunião. Índice ausente ou corrompido vale como lista vazia.</summary>
    public async Task<IReadOnlyList<TrechoVideo>> ListarAsync(Reuniao reuniao, CancellationToken ct)
    {
        var caminho = Path.Combine(PastaDa(reuniao), NomeIndice);
        if (!File.Exists(caminho))
        {
            return [];
        }

        try
        {
            var json = await ArquivosSeguros.LerLimitadoAsync(caminho, TamanhoMaximoIndice, ct);
            return JsonSerializer.Deserialize<List<TrechoVideo>>(json, Json) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException)
        {
            LogIndiceInvalido(log, reuniao.Id, ex.GetType().Name);
            return [];
        }
    }

    /// <summary>RN22: excluir a reunião apaga também os vídeos dela.</summary>
    public void ApagarDa(Reuniao reuniao)
    {
        var pasta = PastaDa(reuniao);
        if (Directory.Exists(pasta))
        {
            Directory.Delete(pasta, recursive: true);
        }
    }

    /// <summary>Apaga vídeos antigos e, se passar do limite em GB, os mais antigos até caber. Retorna quantas pastas apagou.</summary>
    public int AplicarRetencao()
    {
        if (!Directory.Exists(Raiz) || (opcoes.ApagarAposDias <= 0 && opcoes.LimiteGb <= 0))
        {
            return 0;
        }

        var pastas = new List<PastaVideo>();
        foreach (var cliente in Directory.EnumerateDirectories(Raiz))
        {
            foreach (var reuniao in Directory.EnumerateDirectories(cliente))
            {
                var info = new DirectoryInfo(reuniao);
                pastas.Add(new PastaVideo(info.FullName, info.CreationTimeUtc, info.EnumerateFiles().Sum(f => f.Length)));
            }
        }

        var apagar = RegrasVideo.PlanejarRetencao(
            pastas, relogio.GetUtcNow(), opcoes.ApagarAposDias, (long)opcoes.LimiteGb * 1024 * 1024 * 1024, PastaEmUso);
        var apagadas = 0;
        foreach (var pasta in apagar)
        {
            try
            {
                Directory.Delete(pasta, recursive: true);
                apagadas++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFalhaRetencao(log, ex.GetType().Name); // vídeo aberto no player: tenta na próxima
            }
        }

        if (apagadas > 0)
        {
            LogRetencao(log, apagadas);
        }

        return apagadas;
    }

    /// <summary>A pasta configurada não pode ficar dentro da PastaRaiz: lá ela seria sincronizada.</summary>
    private string EscolherRaiz(OpcoesNexusMeet todas, string padrao)
    {
        if (string.IsNullOrWhiteSpace(todas.Video.Pasta))
        {
            return Path.GetFullPath(padrao);
        }

        var escolhida = Path.TrimEndingDirectorySeparator(Path.GetFullPath(todas.Video.Pasta));
        if (!string.IsNullOrWhiteSpace(todas.PastaRaiz))
        {
            var raizReunioes = Path.TrimEndingDirectorySeparator(Path.GetFullPath(todas.PastaRaiz));
            if (string.Equals(escolhida, raizReunioes, StringComparison.OrdinalIgnoreCase)
                || escolhida.StartsWith(raizReunioes + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                LogPastaRecusada(log);
                return Path.GetFullPath(padrao);
            }
        }

        return escolhida;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Video:Pasta fica dentro da PastaRaiz (sincronizada); usando a pasta local padrão")]
    private static partial void LogPastaRecusada(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Índice de vídeos inválido na reunião {Id} ({Tipo})")]
    private static partial void LogIndiceInvalido(ILogger logger, string id, string tipo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retenção de vídeo: {Quantidade} pastas apagadas")]
    private static partial void LogRetencao(ILogger logger, int quantidade);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retenção de vídeo: não foi possível apagar uma pasta ({Tipo})")]
    private static partial void LogFalhaRetencao(ILogger logger, string tipo);
}
