using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>
/// RN20 / LGPD: apaga o áudio de reuniões prontas mais antigas que <c>ApagarAudioAposDias</c>.
/// A transcrição e o meta.json ficam. Só reuniões <b>prontas</b>: áudio com erro ou na fila nunca é apagado.
/// </summary>
public sealed partial class ServicoRetencao(
    IRepositorioReunioes repositorio,
    IOptions<OpcoesNexusMeet> opcoes,
    TimeProvider relogio,
    ILogger<ServicoRetencao> log,
    ArquivosVideo? videos = null)
{
    private readonly OpcoesRetencao config = opcoes.Value.Retencao;

    /// <summary>
    /// Retorna quantos áudios foram apagados. 0 em <c>ApagarAudioAposDias</c> desliga a retenção do áudio.
    /// Aproveita para aplicar a retenção dos vídeos locais (RN26), que tem regras próprias.
    /// </summary>
    public async Task<int> ApagarAudiosAntigosAsync(CancellationToken ct)
    {
        try
        {
            videos?.AplicarRetencao();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalhaVideo(log, ex.GetType().Name);
        }

        if (config.ApagarAudioAposDias <= 0)
        {
            return 0;
        }

        var limite = relogio.GetUtcNow() - TimeSpan.FromDays(config.ApagarAudioAposDias);
        var apagados = 0;
        foreach (var r in await repositorio.ListarAsync(null, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (r.Status != StatusReuniao.Pronto || r.Estado.Inicio >= limite || r.Estado.Audio?.Arquivo is not { } arquivo)
            {
                continue;
            }

            try
            {
                // O nome vem do meta.json (pasta sincronizada): só apaga dentro da pasta da própria reunião
                var caminho = ArquivosSeguros.CombinarDentroDe(repositorio.ObterPasta(r), arquivo);
                // Primeiro o arquivo, depois o meta: se o meta falhar, a próxima execução só registra
                File.Delete(caminho);
                r.RegistrarAudioApagado();
                await repositorio.SalvarAsync(r, ct);
                apagados++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFalha(log, r.Id, ex.GetType().Name); // arquivo em uso ou sincronizando: tenta amanhã
            }
        }

        if (apagados > 0)
        {
            LogApagados(log, apagados, config.ApagarAudioAposDias);
        }

        return apagados;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retenção de vídeo falhou ({Tipo})")]
    private static partial void LogFalhaVideo(ILogger logger, string tipo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retenção: {Quantidade} áudios com mais de {Dias} dias apagados")]
    private static partial void LogApagados(ILogger logger, int quantidade, int dias);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retenção: não foi possível apagar o áudio da reunião {Id} ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string id, string tipo);
}
