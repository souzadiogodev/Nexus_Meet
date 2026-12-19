using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>Ações do usuário sobre uma reunião já gravada (UC05 reprocessar, RN22 excluir).</summary>
public sealed class AcoesReuniao(IRepositorioReunioes repositorio, FilaProcessamento fila, ArquivosVideo? videos = null)
{
    /// <summary>Reunião em gravação ou transcrição não é alterada pela tela (não sobrescreve o trabalho da fila).</summary>
    public static bool Livre(Reuniao reuniao) =>
        reuniao?.Status is not (StatusReuniao.Gravando or StatusReuniao.Processando);

    public static bool PodeReprocessar(Reuniao reuniao) =>
        Livre(reuniao) && reuniao.Status is StatusReuniao.Erro or StatusReuniao.Pronto;

    /// <summary>Relê do disco (a fila ou outra máquina pode ter mudado o status) e devolve para a fila.</summary>
    public async Task ReprocessarAsync(string cliente, string id, CancellationToken ct)
    {
        var reuniao = await repositorio.ObterAsync(cliente, id, ct)
            ?? throw new RegraNegocioException("Reunião não encontrada.");
        reuniao.PrepararReprocessamento();
        await repositorio.SalvarAsync(reuniao, ct);
        fila.Notificar();
    }

    public async Task ExcluirAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        if (!Livre(reuniao))
        {
            throw new RegraNegocioException("RN22", "Não é possível excluir uma reunião em gravação ou transcrição.");
        }

        await repositorio.ExcluirAsync(reuniao, ct);
        videos?.ApagarDa(reuniao); // RN22 e RN26: os vídeos locais vão junto
    }
}
