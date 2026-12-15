namespace NexusMeet.Core.Models;

/// <summary>Trecho de fala transcrito.</summary>
public sealed record Segmento(TimeSpan Inicio, TimeSpan Fim, Canal Canal, string Texto, string? FalanteId = null)
{
    public TimeSpan Duracao => Fim - Inicio;

    /// <summary>Tempo em comum com um trecho de falante (usado no alinhamento, RN14).</summary>
    public TimeSpan Sobreposicao(TrechoFalante trecho)
    {
        ArgumentNullException.ThrowIfNull(trecho);
        var inicio = Inicio > trecho.Inicio ? Inicio : trecho.Inicio;
        var fim = Fim < trecho.Fim ? Fim : trecho.Fim;
        return fim > inicio ? fim - inicio : TimeSpan.Zero;
    }
}

/// <summary>Resultado da diarização: quem falou em um intervalo.</summary>
public sealed record TrechoFalante(TimeSpan Inicio, TimeSpan Fim, string FalanteId);

/// <summary>Arquivo de áudio da reunião e dados para verificar a integridade (RN07, RN09).</summary>
public sealed record InfoAudio(string? Arquivo, long Bytes, string Sha256, int TaxaAmostragem = 16_000, int Canais = 2);

/// <summary>Identificadores de falante padrão.</summary>
public static class Falantes
{
    /// <summary>Canal 1: o usuário da máquina.</summary>
    public const string Microfone = "MIC";

    /// <summary>Canal 2 sem diarização (Fase 1).</summary>
    public const string Outros = "OUT";

    /// <summary>Rótulo usado quando o falante ainda não tem nome.</summary>
    public static string RotuloPadrao(string id) => id switch
    {
        Microfone => "Você",
        Outros => "Outros",
        _ when id.Length > 1 && id[0] == 'F' && int.TryParse(id.AsSpan(1), out var n) => $"Falante {n}",
        _ => id,
    };
}
