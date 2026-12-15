using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>
/// UC (Fase 2) / RN19: renomeia falantes de uma reunião pronta e regera o .md e o .json
/// a partir da transcrição já salva. O áudio e os tempos não mudam.
/// </summary>
public sealed partial class EditorFalantes(
    IRepositorioReunioes repositorio,
    ILeitorTranscricao leitor,
    IEnumerable<IExportador> exportadores,
    ILogger<EditorFalantes> log)
{
    private readonly IReadOnlyList<IExportador> exportadoresLista = [.. exportadores];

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

        var segmentos = await leitor.LerAsync(reuniao, ct);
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
