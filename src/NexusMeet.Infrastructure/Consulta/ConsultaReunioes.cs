using System.Globalization;
using System.Text;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.Infrastructure.Consulta;

public sealed record ResumoReuniao(
    string Id, string Cliente, string Titulo, DateTimeOffset Data, string? Duracao, string Status, string Tipo,
    IReadOnlyList<string> Participantes);

public sealed record Ocorrencia(string ReuniaoId, string Cliente, string Titulo, DateTimeOffset Data, string Tempo, string Falante, string Trecho);

/// <param name="ProximoSegmento">Onde continuar a leitura; nulo quando chegou ao fim.</param>
public sealed record PaginaTranscricao(ResumoReuniao Reuniao, string Texto, int TotalSegmentos, int? ProximoSegmento);

/// <summary>
/// Consultas somente leitura sobre as reuniões (Fase 3: servidor MCP). Só devolve <b>texto</b>:
/// nenhum caminho de arquivo nem áudio sai daqui (RN21). Todos os tamanhos de resposta são limitados.
/// </summary>
public sealed class ConsultaReunioes(IRepositorioReunioes repositorio, EditorFalantes leitor)
{
    public const int LimiteMaximo = 100;
    public const int MaximoCaracteres = 100_000;
    private const int MaximoPorReuniao = 10;
    private const int TamanhoTrecho = 300;

    private static readonly CompareInfo Comparador = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;

    public Task<IReadOnlyList<string>> ListarClientesAsync(CancellationToken ct) => repositorio.ListarClientesAsync(ct);

    public async Task<IReadOnlyList<ResumoReuniao>> ListarAsync(string? cliente, DateOnly? desde, DateOnly? ate, int limite, CancellationToken ct)
    {
        var reunioes = await repositorio.ListarAsync(Vazio(cliente), ct);
        return [.. reunioes
            .Where(r => desde is null || DateOnly.FromDateTime(r.Estado.Inicio.LocalDateTime) >= desde)
            .Where(r => ate is null || DateOnly.FromDateTime(r.Estado.Inicio.LocalDateTime) <= ate)
            .Take(Math.Clamp(limite, 1, LimiteMaximo))
            .Select(Resumir)];
    }

    /// <summary>Busca sem diferenciar maiúsculas nem acentos ("reuniao" acha "Reunião"), só em reuniões prontas.</summary>
    public async Task<IReadOnlyList<Ocorrencia>> BuscarAsync(string texto, string? cliente, int limite, CancellationToken ct)
    {
        var termo = (texto ?? "").Trim();
        if (termo.Length is < 2 or > 200)
        {
            throw new ArgumentException("O texto da busca deve ter de 2 a 200 caracteres.", nameof(texto));
        }

        limite = Math.Clamp(limite, 1, LimiteMaximo);
        var resultado = new List<Ocorrencia>();
        foreach (var r in await repositorio.ListarAsync(Vazio(cliente), ct))
        {
            if (r.Status != StatusReuniao.Pronto)
            {
                continue;
            }

            IReadOnlyList<Segmento> segmentos;
            try
            {
                segmentos = await leitor.LerSegmentosAsync(r, ct);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                continue; // transcrição sincronizando ou inválida: ignora esta reunião
            }

            foreach (var s in segmentos.Where(s => Comparador.IndexOf(s.Texto, termo, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).Take(MaximoPorReuniao))
            {
                resultado.Add(new Ocorrencia(r.Id, r.Cliente, r.Titulo, r.Estado.Inicio, Tempo(s.Inicio),
                    r.NomeDoFalante(s.FalanteId ?? Falantes.Outros), Cortar(s.Texto, TamanhoTrecho)));
                if (resultado.Count >= limite)
                {
                    return resultado;
                }
            }
        }

        return resultado;
    }

    /// <summary>Texto da reunião em páginas (reuniões longas passam de 100 mil caracteres).</summary>
    public async Task<PaginaTranscricao?> ObterAsync(string cliente, string id, int aPartirDoSegmento, int maxCaracteres, CancellationToken ct)
    {
        var r = await repositorio.ObterAsync(cliente, id, ct);
        if (r is null)
        {
            return null;
        }

        if (r.Status != StatusReuniao.Pronto)
        {
            return new PaginaTranscricao(Resumir(r), $"(Transcrição ainda não disponível: {TextoStatus(r.Status)}.)", 0, null);
        }

        var segmentos = await leitor.LerSegmentosAsync(r, ct);
        maxCaracteres = Math.Clamp(maxCaracteres, 1_000, MaximoCaracteres);
        var i = Math.Clamp(aPartirDoSegmento, 0, segmentos.Count);
        var texto = new StringBuilder();
        for (; i < segmentos.Count; i++)
        {
            var s = segmentos[i];
            var linha = $"[{Tempo(s.Inicio)}] {r.NomeDoFalante(s.FalanteId ?? Falantes.Outros)}: {s.Texto}\n";
            if (texto.Length > 0 && texto.Length + linha.Length > maxCaracteres)
            {
                break;
            }

            texto.Append(linha);
        }

        return new PaginaTranscricao(Resumir(r), texto.ToString(), segmentos.Count, i < segmentos.Count ? i : null);
    }

    private static ResumoReuniao Resumir(Reuniao r) => new(
        r.Id, r.Cliente, r.Titulo, r.Estado.Inicio,
        r.Estado.Duracao?.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
        TextoStatus(r.Status), r.Estado.Tipo == TipoReuniao.Online ? "online" : "presencial",
        [.. r.Estado.Falantes.Keys.Select(r.NomeDoFalante)]);

    private static string TextoStatus(StatusReuniao s) => s switch
    {
        StatusReuniao.Gravando => "gravando",
        StatusReuniao.Gravado => "na fila",
        StatusReuniao.Processando => "transcrevendo",
        StatusReuniao.Pronto => "pronta",
        _ => "erro",
    };

    private static string Tempo(TimeSpan t) => t.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    private static string Cortar(string texto, int max) => texto.Length <= max ? texto : string.Concat(texto.AsSpan(0, max), "...");

    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
