using System.Diagnostics;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.Infrastructure.Gravacao;

/// <summary>Como terminou uma gravação.</summary>
public enum ResultadoParada
{
    Salva,
    DescartadaCurta,
}

/// <summary>Um aviso da gravação em andamento, com o silêncio e a duração no momento (RN27).</summary>
public sealed class AvisoGravacaoEventArgs(AvisoGravacao tipo, TimeSpan silencio, TimeSpan duracao) : EventArgs
{
    public AvisoGravacao Tipo { get; } = tipo;

    public TimeSpan Silencio { get; } = silencio;

    public TimeSpan Duracao { get; } = duracao;
}

/// <summary>
/// UC01/UC02: iniciar e parar a gravação de uma reunião. Fica fora da tela para as regras
/// (RN02 consentimento, RN08 duração mínima, RN26 vídeo) valerem para qualquer interface e serem testáveis.
/// </summary>
/// <remarks>
/// O vídeo (Fase 4) é opcional: sem <paramref name="gravadorVideo"/> e <paramref name="arquivosVideo"/>, tudo funciona
/// como antes. Com eles, o vídeo só liga durante uma gravação de áudio, e nenhuma falha dele impede parar o áudio.
/// </remarks>
public sealed class ServicoGravacao(
    IRepositorioReunioes repositorio,
    IGravador gravador,
    FilaProcessamento fila,
    IGravadorVideo? gravadorVideo = null,
    ArquivosVideo? arquivosVideo = null,
    IOptions<OpcoesNexusMeet>? opcoes = null)
{
    public const string NomeAudio = "audio.wav";

    /// <summary>RN08: gravações mais curtas que isso são descartadas.</summary>
    public static readonly TimeSpan DuracaoMinima = TimeSpan.FromSeconds(10);

    private readonly Stopwatch tempoAudio = new();

    /// <summary>Sem configuração (testes antigos), os avisos ficam desligados.</summary>
    private readonly ConfigAvisosGravacao configAvisos = opcoes is null
        ? new ConfigAvisosGravacao(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero)
        : ConfigAvisosGravacao.De(opcoes.Value.Audio);

    private MonitorGravacao? monitor;

    /// <summary>
    /// RN27: silêncio prolongado, fim do silêncio, parada por silêncio ou lembrete de duração.
    /// Dispara na thread de gravação; a tela repassa para a thread de UI.
    /// </summary>
    public event EventHandler<AvisoGravacaoEventArgs>? Aviso;

    /// <summary>Reunião sendo gravada agora (nulo se nenhuma).</summary>
    public Reuniao? EmAndamento { get; private set; }

    /// <summary>Duração da gravação em andamento (zero se nenhuma).</summary>
    public TimeSpan Duracao => EmAndamento is null ? TimeSpan.Zero : tempoAudio.Elapsed;

    /// <summary>O recurso de vídeo existe nesta máquina e está ligado no appsettings.json.</summary>
    public bool VideoDisponivel => gravadorVideo is { Suportado: true } && arquivosVideo is { Ativo: true };

    public bool GravandoVideo => gravadorVideo?.Gravando == true;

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

        tempoAudio.Restart();
        EmAndamento = reuniao;
        monitor = new MonitorGravacao(configAvisos);
        gravador.NiveisAlterados += AoMudarNiveis;
        return reuniao;
    }

    /// <summary>Chamado na thread de gravação (a cada ~250 ms); só ela toca no <see cref="monitor"/>.</summary>
    private void AoMudarNiveis(object? sender, NiveisAudio niveis)
    {
        if (monitor is not { } atual)
        {
            return;
        }

        var tipo = atual.Registrar(tempoAudio.Elapsed, niveis);
        if (tipo != AvisoGravacao.Nenhum)
        {
            Aviso?.Invoke(this, new AvisoGravacaoEventArgs(tipo, atual.Silencio, tempoAudio.Elapsed));
        }
    }

    /// <summary>
    /// Para a gravação. Se falhar, a reunião fica em "Gravando" e é reparada na próxima abertura (RN17).
    /// O vídeo, se estiver ligado, para antes; uma falha nele não impede salvar o áudio.
    /// </summary>
    public async Task<ResultadoParada> PararAsync(CancellationToken ct)
    {
        var reuniao = EmAndamento ?? throw new InvalidOperationException("Nenhuma gravação em andamento.");
        gravador.NiveisAlterados -= AoMudarNiveis;
        monitor = null;
        try
        {
            await PararVideoSemFalharAsync(ct);
            var resultado = await gravador.PararAsync(ct);
            if (resultado.Duracao < DuracaoMinima)
            {
                await repositorio.ExcluirAsync(reuniao, ct);
                ApagarVideosSemFalhar(reuniao); // RN08: descartada, com vídeo e tudo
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
            tempoAudio.Stop();
            EmAndamento = null;
        }
    }

    // ---------- Vídeo (Fase 4, RN26) ----------

    public IReadOnlyList<JanelaCaptura> ListarJanelas() => VideoDisponivel ? gravadorVideo!.ListarJanelas() : [];

    /// <summary>Liga o vídeo da janela. Só durante uma gravação de áudio, e só com espaço em disco.</summary>
    public async Task IniciarVideoAsync(JanelaCaptura janela, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(janela);
        if (!VideoDisponivel)
        {
            throw new RegraNegocioException("RN26", "A gravação de vídeo não está disponível nesta máquina.");
        }

        var reuniao = EmAndamento ?? throw new RegraNegocioException("RN26", "O vídeo só pode ser ligado durante uma gravação.");
        if (gravadorVideo!.Gravando)
        {
            return;
        }

        if (!arquivosVideo!.EspacoSuficiente())
        {
            throw new RegraNegocioException("RN26", "Pouco espaço livre em disco para gravar vídeo. O áudio continua.");
        }

        var pasta = arquivosVideo.PastaDa(reuniao);
        Directory.CreateDirectory(pasta);
        arquivosVideo.PastaEmUso = pasta;
        try
        {
            await gravadorVideo.IniciarAsync(janela, pasta, tempoAudio.Elapsed, ct);
        }
        catch
        {
            arquivosVideo.PastaEmUso = null;
            throw;
        }
    }

    /// <summary>Desliga o vídeo e registra os trechos. O áudio continua gravando.</summary>
    public async Task<IReadOnlyList<TrechoVideo>> PararVideoAsync(CancellationToken ct)
    {
        if (gravadorVideo is null || arquivosVideo is null || !gravadorVideo.Gravando)
        {
            return [];
        }

        try
        {
            var trechos = await gravadorVideo.PararAsync(ct);
            if (EmAndamento is { } reuniao)
            {
                await arquivosVideo.RegistrarAsync(reuniao, trechos, ct);
            }

            return trechos;
        }
        finally
        {
            arquivosVideo.PastaEmUso = null;
        }
    }

    private async Task PararVideoSemFalharAsync(CancellationToken ct)
    {
        try
        {
            await PararVideoAsync(ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            // O vídeo pode ter ficado incompleto, mas o áudio precisa ser salvo de qualquer jeito
        }
    }

    private void ApagarVideosSemFalhar(Reuniao reuniao)
    {
        try
        {
            arquivosVideo?.ApagarDa(reuniao);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // fica para a retenção de vídeo
        }
    }
}
