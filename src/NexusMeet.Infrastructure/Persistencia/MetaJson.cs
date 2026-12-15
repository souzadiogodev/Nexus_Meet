using System.Text.Json;
using System.Text.Json.Serialization;
using NexusMeet.Core.Models;

namespace NexusMeet.Infrastructure.Persistencia;

/// <summary>Formato do meta.json no disco (docs/MODELO-DE-DADOS.md). Só tipos conhecidos, sem polimorfismo.</summary>
internal sealed record MetaJson
{
    public int Versao { get; init; }
    public string Id { get; init; } = string.Empty;
    public string Cliente { get; init; } = string.Empty;
    public string Titulo { get; init; } = string.Empty;
    public DateTimeOffset Inicio { get; init; }
    public long? DuracaoSegundos { get; init; }
    public string Tipo { get; init; } = "online";
    public string Status { get; init; } = string.Empty;
    public bool Consentimento { get; init; }
    public string MaquinaGravacao { get; init; } = string.Empty;
    public string? Maquina { get; init; }
    public DateTimeOffset? ProcessandoDesde { get; init; }
    public int Tentativas { get; init; }
    public string? ModeloWhisper { get; init; }
    public AudioJson? Audio { get; init; }
    public Dictionary<string, string?> Falantes { get; init; } = [];
    public string? Erro { get; init; }

    public static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 8,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static MetaJson De(EstadoReuniao e) => new()
    {
        Versao = e.Versao,
        Id = e.Id,
        Cliente = e.Cliente,
        Titulo = e.Titulo,
        Inicio = e.Inicio,
        DuracaoSegundos = e.Duracao is { } d ? (long)Math.Round(d.TotalSeconds) : null,
        Tipo = e.Tipo == TipoReuniao.Presencial ? "presencial" : "online",
        Status = e.Status.ToString(),
        Consentimento = e.Consentimento,
        MaquinaGravacao = e.MaquinaGravacao,
        Maquina = e.Maquina,
        ProcessandoDesde = e.ProcessandoDesde,
        Tentativas = e.Tentativas,
        ModeloWhisper = e.ModeloWhisper,
        Audio = e.Audio is { } a ? new AudioJson(a.Arquivo, a.Bytes, a.Sha256) : null,
        Falantes = new Dictionary<string, string?>(e.Falantes),
        Erro = e.Erro,
    };

    /// <exception cref="InvalidDataException">Conteúdo inválido.</exception>
    public EstadoReuniao ParaEstado()
    {
        if (!Enum.TryParse<StatusReuniao>(Status, ignoreCase: false, out var status) || !Enum.IsDefined(status))
        {
            throw new InvalidDataException("Status inválido no meta.json.");
        }

        var tipo = Tipo switch
        {
            "online" => TipoReuniao.Online,
            "presencial" => TipoReuniao.Presencial,
            _ => throw new InvalidDataException("Tipo inválido no meta.json."),
        };

        if (Tentativas < 0 || DuracaoSegundos < 0 || Falantes.Count > 50 || string.IsNullOrWhiteSpace(MaquinaGravacao))
        {
            throw new InvalidDataException("Valores fora do intervalo no meta.json.");
        }

        if (Audio is { } a && (a.Bytes < 0 || a.Sha256.Length > 64 || (a.Arquivo is not null && a.Arquivo is not ("audio.wav" or "audio.opus"))))
        {
            throw new InvalidDataException("Dados de áudio inválidos no meta.json.");
        }

        return new EstadoReuniao
        {
            Versao = Versao,
            Id = Id,
            Cliente = Cliente,
            Titulo = Titulo,
            Inicio = Inicio,
            Duracao = DuracaoSegundos is { } s ? TimeSpan.FromSeconds(s) : null,
            Tipo = tipo,
            Status = status,
            Consentimento = Consentimento,
            MaquinaGravacao = MaquinaGravacao,
            Maquina = Maquina,
            ProcessandoDesde = ProcessandoDesde,
            Tentativas = Tentativas,
            ModeloWhisper = ModeloWhisper,
            Audio = Audio is { } au ? new InfoAudio(au.Arquivo, au.Bytes, au.Sha256) : null,
            Falantes = Falantes,
            Erro = Erro,
        };
    }
}

internal sealed record AudioJson(string? Arquivo, long Bytes, string Sha256);
