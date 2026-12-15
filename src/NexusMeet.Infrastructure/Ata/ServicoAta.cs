using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.Infrastructure.Ata;

/// <summary>Resultado para a tela: sucesso ou uma mensagem clara (sem detalhes técnicos nem caminhos).</summary>
public sealed record ResultadoAta(bool Sucesso, string Mensagem);

/// <summary>
/// Fase 3: gera ata.md na pasta da reunião usando o <see cref="IResumidor"/>. Só funciona com a opção
/// ligada (RN25). Falhas nunca afetam a reunião nem a transcrição.
/// </summary>
public sealed partial class ServicoAta(
    IRepositorioReunioes repositorio,
    EditorFalantes leitor,
    IResumidor resumidor,
    IOptions<OpcoesNexusMeet> opcoes,
    ILogger<ServicoAta> log)
{
    public const string NomeArquivo = "ata.md";

    private readonly OpcoesAta config = opcoes.Value.Ata;

    public bool Ativa => config.Ativa;

    public bool GerarAoTranscrever => config.Ativa && config.GerarAoTranscrever;

    public string CaminhoAta(Reuniao reuniao) => Path.Combine(repositorio.ObterPasta(reuniao), NomeArquivo);

    /// <summary>Relê a reunião do disco antes de gerar.</summary>
    public async Task<ResultadoAta> GerarAsync(string cliente, string id, CancellationToken ct)
    {
        var reuniao = await repositorio.ObterAsync(cliente, id, ct);
        return reuniao is null ? new(false, "Reunião não encontrada.") : await GerarAsync(reuniao, ct);
    }

    public async Task<ResultadoAta> GerarAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        if (!config.Ativa)
        {
            return new(false, "A ata automática está desligada (Ata:Ativa no appsettings.json).");
        }

        if (reuniao.Status != StatusReuniao.Pronto)
        {
            return new(false, "A reunião ainda não foi transcrita.");
        }

        try
        {
            var segmentos = await leitor.LerSegmentosAsync(reuniao, ct);
            if (segmentos.Count == 0)
            {
                return new(false, "A transcrição está vazia.");
            }

            var ata = await resumidor.GerarAtaAsync(reuniao, segmentos, ct);
            var cabecalho = $"# Ata: {reuniao.Titulo}\n\n_Gerada automaticamente a partir da transcrição. Confira antes de enviar._\n\n";
            await ArquivosSeguros.GravarAtomicoAsync(CaminhoAta(reuniao), cabecalho + ata + "\n", ct);
            LogGerada(log, reuniao.Id);
            return new(true, "Ata gerada.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, reuniao.Id, ex.GetType().Name);
            return new(false, Mensagem(ex));
        }
    }

    private static string Mensagem(Exception ex) => ex switch
    {
        FalhaResumoException f => f.Motivo switch
        {
            MotivoFalhaResumo.Credencial => "Credencial da API ausente ou inválida. Rode \"ant auth login\" ou defina ANTHROPIC_API_KEY.",
            MotivoFalhaResumo.LimiteDeUso => "Limite de uso da API atingido. Tente de novo em alguns minutos.",
            MotivoFalhaResumo.Indisponivel => "A API está indisponível agora. Tente mais tarde.",
            MotivoFalhaResumo.PedidoRecusado => "A API recusou o pedido (verifique o modelo configurado e os créditos da conta).",
            MotivoFalhaResumo.SemConexao => "Sem conexão com a API.",
            MotivoFalhaResumo.ConteudoRecusado => "O modelo recusou gerar a ata desta reunião.",
            MotivoFalhaResumo.EntradaGrandeDemais => "Reunião longa demais para gerar a ata automaticamente.",
            MotivoFalhaResumo.RespostaVazia => "A resposta veio vazia.",
            _ => "A API devolveu um erro.",
        },
        IOException or InvalidDataException or UnauthorizedAccessException => "Não foi possível ler a transcrição ou gravar a ata.",
        _ => "Não foi possível gerar a ata.",
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Ata gerada para a reunião {Id}")]
    private static partial void LogGerada(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ata da reunião {Id} não gerada ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string id, string tipo);
}
