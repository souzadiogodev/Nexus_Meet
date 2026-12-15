using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Exportacao;
using NexusMeet.Infrastructure.Persistencia;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>
/// UC (Fase 2) / RN19: renomeia falantes de uma reunião pronta e regera o .md e o .json
/// a partir do transcricao.json. O áudio e os tempos não mudam.
/// </summary>
public sealed partial class EditorFalantes(
    IRepositorioReunioes repositorio,
    IEnumerable<IExportador> exportadores,
    ILogger<EditorFalantes> log)
{
    /// <summary>Limite de leitura do transcricao.json (uma reunião de 8 h fica bem abaixo disso).</summary>
    public const int TamanhoMaximoTranscricao = 50 * 1024 * 1024;

    private const int TamanhoMaximoTexto = 10_000;

    private readonly IReadOnlyList<IExportador> exportadoresLista = [.. exportadores];

    /// <summary>Lê os segmentos do transcricao.json, validando tudo (o arquivo vem da pasta sincronizada).</summary>
    public async Task<IReadOnlyList<Segmento>> LerSegmentosAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        var caminho = Path.Combine(repositorio.ObterPasta(reuniao), "transcricao.json");
        var json = await ArquivosSeguros.LerLimitadoAsync(caminho, TamanhoMaximoTranscricao, ct);
        var doc = JsonSerializer.Deserialize<TranscricaoJson>(json, MetaJson.Opcoes)
            ?? throw new InvalidDataException("transcricao.json vazio.");
        if (doc.Versao != JsonExportador.VersaoAtual || doc.ReuniaoId != reuniao.Id || doc.Segmentos is null)
        {
            throw new InvalidDataException("transcricao.json não corresponde a esta reunião.");
        }

        var segmentos = new List<Segmento>(doc.Segmentos.Count);
        foreach (var s in doc.Segmentos)
        {
            if (!Enum.TryParse<Canal>(s.Canal, ignoreCase: false, out var canal) || !Enum.IsDefined(canal)
                || !double.IsFinite(s.Inicio) || !double.IsFinite(s.Fim) || s.Inicio < 0 || s.Fim < s.Inicio
                || string.IsNullOrWhiteSpace(s.Falante) || s.Falante.Length > 20 || s.Texto is null || s.Texto.Length > TamanhoMaximoTexto)
            {
                throw new InvalidDataException("Segmento inválido no transcricao.json.");
            }

            segmentos.Add(new Segmento(TimeSpan.FromSeconds(s.Inicio), TimeSpan.FromSeconds(s.Fim), canal, s.Texto, s.Falante));
        }

        return segmentos;
    }

    /// <summary>Aplica os nomes (vazio = volta ao rótulo padrão) e regera os arquivos.</summary>
    public async Task RenomearAsync(string cliente, string id, IReadOnlyDictionary<string, string?> nomes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nomes);

        // Relê do disco: a fila ou outra máquina pode ter mudado a reunião
        var reuniao = await repositorio.ObterAsync(cliente, id, ct)
            ?? throw new RegraNegocioException("RN19", "Reunião não encontrada.");
        if (reuniao.Status != StatusReuniao.Pronto)
        {
            throw new RegraNegocioException("RN19", "Só é possível renomear falantes de reuniões prontas.");
        }

        var segmentos = await LerSegmentosAsync(reuniao, ct);
        foreach (var (falante, nome) in nomes)
        {
            reuniao.RenomearFalante(falante, nome);
        }

        var pasta = repositorio.ObterPasta(reuniao);
        foreach (var exportador in exportadoresLista)
        {
            await exportador.ExportarAsync(reuniao, segmentos, pasta, ct);
        }

        await repositorio.SalvarAsync(reuniao, ct);
        LogRenomeado(log, reuniao.Id, nomes.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Falantes renomeados na reunião {Id} ({Quantidade})")]
    private static partial void LogRenomeado(ILogger logger, string id, int quantidade);
}
