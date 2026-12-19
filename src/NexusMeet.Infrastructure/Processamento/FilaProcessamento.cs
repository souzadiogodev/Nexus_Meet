using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>Aviso para a tela: uma reunião mudou de status.</summary>
public sealed record ReuniaoAtualizada(string Cliente, string Id, ResultadoProcessamento Resultado);

/// <summary>
/// Serviço em segundo plano: ao iniciar recupera pendências (UC06) e depois processa,
/// uma por vez, as reuniões gravadas (UC03). Roda fora da thread de UI.
/// </summary>
public sealed partial class FilaProcessamento(
    ProcessadorReuniao processador,
    IOptions<OpcoesNexusMeet> opcoes,
    ILogger<FilaProcessamento> log,
    ServicoRetencao? retencao = null,
    Ata.ServicoAta? ata = null) : BackgroundService
{
    private readonly SemaphoreSlim sinal = new(0, 1);
    private readonly OpcoesProcessamento config = opcoes.Value.Processamento;

    /// <summary>Disparado na thread da fila; a tela deve repassar para a thread de UI.</summary>
    public event EventHandler<ReuniaoAtualizada>? ReuniaoAtualizada;

    /// <summary>Recuperação concluída; a tela pode listar as reuniões.</summary>
    public Task Recuperacao => recuperacao.Task;

    /// <summary>Indica se há reunião sendo processada agora.</summary>
    public bool Ocupada => ocupada;

    /// <summary>
    /// Reuniões que esta fila ainda vai processar (mesmo critério do ciclo), lidas do disco agora.
    /// A tela usa ao fechar o app (RN27), sem depender da lista exibida, que pode estar atrasada.
    /// </summary>
    public async Task<int> ContarPendentesAsync(CancellationToken ct) => (await processador.ListarPendentesAsync(ct)).Count;

    private volatile bool ocupada;

    private readonly TaskCompletionSource recuperacao = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Acorda a fila (ex.: logo depois de parar uma gravação ou de pedir reprocessamento).</summary>
    public void Notificar()
    {
        if (sinal.CurrentCount == 0)
        {
            try
            {
                sinal.Release();
            }
            catch (SemaphoreFullException)
            {
                // já sinalizada
            }
        }
    }

    public override void Dispose()
    {
        sinal.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            Comum.CaminhosApp.LimparTemporarios();
            await processador.RecuperarAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogErroCiclo(log, ex.GetType().Name);
        }
        finally
        {
            recuperacao.TrySetResult();
        }

        var intervalo = TimeSpan.FromSeconds(Math.Max(5, config.SegundosEntreVerificacoes));
        var proximaRetencao = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            // RN20: uma vez ao abrir e depois a cada 24 h
            if (retencao is not null && DateTime.UtcNow >= proximaRetencao)
            {
                proximaRetencao = DateTime.UtcNow.AddHours(24);
                await AplicarRetencaoAsync(stoppingToken);
            }

            if (config.AutoProcessar)
            {
                await ProcessarPendentesAsync(stoppingToken);
            }

            try
            {
                await sinal.WaitAsync(intervalo, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ProcessarPendentesAsync(CancellationToken ct)
    {
        try
        {
            var processou = false;
            foreach (var reuniao in await processador.ListarPendentesAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                ocupada = true;
                var resultado = await processador.ProcessarAsync(reuniao, ct);
                ocupada = false;
                processou = true;
                Avisar(new ReuniaoAtualizada(reuniao.Cliente, reuniao.Id, resultado));

                // Fase 3 (opcional): ata automática; falha não afeta a reunião
                if (resultado == ResultadoProcessamento.Pronto && ata is { GerarAoTranscrever: true })
                {
                    await ata.GerarAsync(reuniao.Cliente, reuniao.Id, ct);
                    Avisar(new ReuniaoAtualizada(reuniao.Cliente, reuniao.Id, resultado));
                }
            }

            // Fila vazia: devolve a memória do modelo (centenas de MB) até a próxima reunião
            if (processou)
            {
                processador.LiberarRecursos();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // encerrando o app
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Pasta raiz indisponível (sync, disco removido...): a fila continua viva e tenta no próximo ciclo
            LogErroCiclo(log, ex.GetType().Name);
        }
        finally
        {
            ocupada = false;
        }
    }

    private async Task AplicarRetencaoAsync(CancellationToken ct)
    {
        try
        {
            await retencao!.ApagarAudiosAntigosAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // encerrando o app
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogErroCiclo(log, "retenção: " + ex.GetType().Name);
        }
    }

    /// <summary>
    /// Chama cada assinante isoladamente: um com defeito (ex.: a tela) não derruba a fila
    /// nem impede que os outros sejam avisados.
    /// </summary>
    private void Avisar(ReuniaoAtualizada aviso)
    {
        if (ReuniaoAtualizada is not { } evento)
        {
            return;
        }

        foreach (var assinante in evento.GetInvocationList().Cast<EventHandler<ReuniaoAtualizada>>())
        {
            try
            {
                assinante(this, aviso);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                LogErroCiclo(log, "assinante: " + ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ciclo da fila falhou ({Tipo}); nova tentativa no próximo ciclo")]
    private static partial void LogErroCiclo(ILogger logger, string tipo);
}
