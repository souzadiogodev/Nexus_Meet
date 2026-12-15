using System.Globalization;
using System.Text;
using System.Text.Json;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Persistencia;

namespace NexusMeet.Infrastructure.Exportacao;

/// <summary>transcricao.json: formato para código e MCP (docs/MODELO-DE-DADOS.md).</summary>
public sealed class JsonExportador(TimeProvider relogio) : IExportador
{
    public const int VersaoAtual = 1;

    public const string Arquivo = "transcricao.json";

    public string NomeArquivo => Arquivo;

    public async Task ExportarAsync(Reuniao reuniao, IReadOnlyList<Segmento> segmentos, string pasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        ArgumentNullException.ThrowIfNull(segmentos);

        var documento = new TranscricaoJson(
            VersaoAtual,
            reuniao.Id,
            reuniao.Estado.ModeloWhisper,
            relogio.GetLocalNow(),
            [.. segmentos.Select(s => new SegmentoJson(
                Math.Round(s.Inicio.TotalSeconds, 2),
                Math.Round(s.Fim.TotalSeconds, 2),
                s.Canal.ToString(),
                s.FalanteId ?? Falantes.Outros,
                s.Texto))]);

        var json = JsonSerializer.Serialize(documento, MetaJson.Opcoes);
        await ArquivosSeguros.GravarAtomicoAsync(Path.Combine(pasta, NomeArquivo), json, ct);
    }
}

internal sealed record TranscricaoJson(int Versao, string ReuniaoId, string? Modelo, DateTimeOffset GeradoEm, IReadOnlyList<SegmentoJson> Segmentos);

internal sealed record SegmentoJson(double Inicio, double Fim, string Canal, string Falante, string Texto);

/// <summary>transcricao.md: formato para leitura humana e para o Claude.</summary>
public sealed class MarkdownExportador : IExportador
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public string NomeArquivo => "transcricao.md";

    public async Task ExportarAsync(Reuniao reuniao, IReadOnlyList<Segmento> segmentos, string pasta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        ArgumentNullException.ThrowIfNull(segmentos);
        await ArquivosSeguros.GravarAtomicoAsync(Path.Combine(pasta, NomeArquivo), Gerar(reuniao, segmentos), ct);
    }

    internal static string Gerar(Reuniao reuniao, IReadOnlyList<Segmento> segmentos)
    {
        var e = reuniao.Estado;
        var participantes = segmentos
            .Select(s => s.FalanteId ?? Falantes.Outros)
            .Distinct()
            .Select(reuniao.NomeDoFalante);

        var duracao = e.Duracao is { } d ? $" · **Duração:** {Math.Max(1, (int)Math.Round(d.TotalMinutes))} min" : string.Empty;

        var md = new StringBuilder()
            .Append("# ").AppendLine(Escapar(e.Titulo))
            .Append(PtBr, $"**Cliente:** {Escapar(e.Cliente)} · **Data:** {e.Inicio.ToString("dd/MM/yyyy HH:mm", PtBr)}{duracao}").AppendLine("  ")
            .Append("**Participantes:** ").AppendLine(string.Join(", ", participantes.Select(Escapar)))
            .AppendLine()
            .AppendLine("---")
            .AppendLine();

        foreach (var s in segmentos)
        {
            var nome = Escapar(reuniao.NomeDoFalante(s.FalanteId ?? Falantes.Outros));
            md.Append(PtBr, $"[{s.Inicio:hh\\:mm\\:ss}] **{nome}:** {Escapar(s.Texto)}").AppendLine().AppendLine();
        }

        return md.ToString();
    }

    /// <summary>Evita que texto transcrito ou digitado vire formatação/HTML no Markdown.</summary>
    private static string Escapar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto)
        {
            if (c is '\\' or '*' or '_' or '`' or '#' or '[' or ']' or '<' or '>' or '|')
            {
                sb.Append('\\');
            }

            sb.Append(char.IsControl(c) ? ' ' : c);
        }

        return sb.ToString();
    }
}
