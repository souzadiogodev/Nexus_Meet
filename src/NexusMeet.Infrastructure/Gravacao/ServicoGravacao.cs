using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.Infrastructure.Gravacao;

/// <summary>Como terminou uma gravação.</summary>
public enum ResultadoParada
{
    Salva,
    DescartadaCurta,
}

/// <summary>
/// UC01/UC02: iniciar e parar a gravação de uma reunião. Fica fora da tela para as regras
/// (RN02 consentimento, RN08 duração mínima) valerem para qualquer interface e serem testáveis.
/// </summary>
public sealed class ServicoGravacao(IRepositorioReunioes repositorio, IGravador gravador, FilaProcessamento fila)
{
    public const string NomeAudio = "audio.wav";

    /// <summary>RN08: gravações mais curtas que isso são descartadas.</summary>
    public static readonly TimeSpan DuracaoMinima = TimeSpan.FromSeconds(10);

    /// <summary>Reunião sendo gravada agora (nulo se nenhuma).</summary>
    public Reuniao? EmAndamento { get; private set; }

    /// <summary>
    /// Cria a reunião e começa a gravar. Erros de regra viram <see cref="RegraNegocioException"/>;
    /// se o dispositivo falhar, a reunião criada é apagada e a exceção original sobe.
    /// </summary>
    public async Task<Reuniao> IniciarAsync(string cliente, string titulo, bool consentimento, CancellationToken ct)
    {
        if (EmAndamento is not null)
        {
            throw new RegraNegocioException("Já existe uma gravação em andamento.");
        }

        if (!consentimento)
        {
            throw new RegraNegocioException("RN02", "Confirme que os participantes concordaram com a gravação.");
        }

        Reuniao reuniao;
        try
        {
            reuniao = await repositorio.CriarAsync(cliente, titulo, consentimento: true, ct);
        }
        catch (ArgumentException ex)
        {
            throw new RegraNegocioException(ex.Message); // RN01/RN03: mensagem feita para o usuário
        }

        try
        {
            await gravador.IniciarAsync(Path.Combine(repositorio.ObterPasta(reuniao), NomeAudio), ct);
        }
        catch
        {
            await repositorio.ExcluirAsync(reuniao, CancellationToken.None);
            throw;
        }

        EmAndamento = reuniao;
        return reuniao;
    }

    /// <summary>
    /// Para a gravação. Se falhar, a reunião fica em "Gravando" e é reparada na próxima abertura (RN17).
    /// </summary>
    public async Task<ResultadoParada> PararAsync(CancellationToken ct)
    {
        var reuniao = EmAndamento ?? throw new InvalidOperationException("Nenhuma gravação em andamento.");
        try
        {
            var resultado = await gravador.PararAsync(ct);
            if (resultado.Duracao < DuracaoMinima)
            {
                await repositorio.ExcluirAsync(reuniao, ct);
                return ResultadoParada.DescartadaCurta;
            }

            reuniao.MarcarGravado(resultado.Audio, resultado.Duracao,
                resultado.SistemaTeveSom ? TipoReuniao.Online : TipoReuniao.Presencial);
            await repositorio.SalvarAsync(reuniao, ct);
            fila.Notificar();
            return ResultadoParada.Salva;
        }
        finally
        {
            EmAndamento = null;
        }
    }
}
