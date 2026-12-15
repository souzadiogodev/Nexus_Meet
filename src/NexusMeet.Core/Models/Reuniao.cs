using NexusMeet.Core.Regras;

namespace NexusMeet.Core.Models;

/// <summary>Dados persistidos de uma reunião (espelho do meta.json).</summary>
public sealed record EstadoReuniao
{
    public required int Versao { get; init; }
    public required string Id { get; init; }
    public required string Cliente { get; init; }
    public required string Titulo { get; init; }
    public required DateTimeOffset Inicio { get; init; }
    public TimeSpan? Duracao { get; init; }
    public TipoReuniao Tipo { get; init; }
    public required StatusReuniao Status { get; init; }
    public required bool Consentimento { get; init; }
    public required string MaquinaGravacao { get; init; }
    public string? Maquina { get; init; }
    public DateTimeOffset? ProcessandoDesde { get; init; }
    public int Tentativas { get; init; }
    public string? ModeloWhisper { get; init; }
    public InfoAudio? Audio { get; init; }
    public IReadOnlyDictionary<string, string?> Falantes { get; init; } = new Dictionary<string, string?>();
    public string? Erro { get; init; }
}

/// <summary>
/// Reunião e suas transições de status. Cada método aplica as regras de negócio citadas.
/// </summary>
public sealed class Reuniao
{
    public const int VersaoAtual = 1;
    public const int TamanhoMinimoTitulo = 3;
    public const int TamanhoMaximoTitulo = 100;
    public const int TamanhoMaximoErro = 500;

    private Reuniao(EstadoReuniao estado) => Estado = estado;

    public EstadoReuniao Estado { get; private set; }

    public string Id => Estado.Id;
    public string Cliente => Estado.Cliente;
    public string Titulo => Estado.Titulo;
    public StatusReuniao Status => Estado.Status;

    /// <summary>Cria uma reunião em <see cref="StatusReuniao.Gravando"/> (UC01).</summary>
    public static Reuniao Nova(string id, string cliente, string titulo, bool consentimento, string maquina, DateTimeOffset inicio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(maquina);

        if (!consentimento)
        {
            throw new RegraNegocioException("RN02", "É preciso confirmar o consentimento dos participantes antes de gravar.");
        }

        return new Reuniao(new EstadoReuniao
        {
            Versao = VersaoAtual,
            Id = id,
            Cliente = NomesSeguros.NomeCliente(cliente),
            Titulo = ValidarTitulo(titulo),
            Inicio = inicio,
            Status = StatusReuniao.Gravando,
            Consentimento = true,
            MaquinaGravacao = maquina,
        });
    }

    /// <summary>Reconstrói uma reunião lida do disco, validando o essencial.</summary>
    public static Reuniao Restaurar(EstadoReuniao estado)
    {
        ArgumentNullException.ThrowIfNull(estado);
        if (estado.Versao is < 1 or > VersaoAtual)
        {
            throw new RegraNegocioException($"Versão de meta.json não suportada: {estado.Versao}.");
        }

        if (!NomesSeguros.IdValido(estado.Id))
        {
            throw new RegraNegocioException("RN05", "Identificador de reunião inválido.");
        }

        NomesSeguros.NomeCliente(estado.Cliente);
        ValidarTitulo(estado.Titulo);
        return new Reuniao(estado);
    }

    /// <summary>Normaliza e valida o título (RN03).</summary>
    public static string ValidarTitulo(string titulo)
    {
        var limpo = (titulo ?? string.Empty).Trim();
        if (limpo.Length is < TamanhoMinimoTitulo or > TamanhoMaximoTitulo)
        {
            throw new RegraNegocioException("RN03", $"O título deve ter de {TamanhoMinimoTitulo} a {TamanhoMaximoTitulo} caracteres.");
        }

        if (limpo.Any(char.IsControl))
        {
            throw new RegraNegocioException("RN03", "O título não pode conter caracteres de controle.");
        }

        return limpo;
    }

    /// <summary>UC02 / RN07: áudio fechado, com tamanho e hash, passa a <see cref="StatusReuniao.Gravado"/>.</summary>
    public void MarcarGravado(InfoAudio audio, TimeSpan duracao, TipoReuniao tipo)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ExigirStatus("RN07", StatusReuniao.Gravando);
        if (audio.Arquivo is null || audio.Bytes <= 0 || audio.Sha256.Length != 64)
        {
            throw new RegraNegocioException("RN07", "O áudio precisa estar fechado, com tamanho e hash registrados.");
        }

        Estado = Estado with { Status = StatusReuniao.Gravado, Audio = audio, Duracao = duracao, Tipo = tipo };
    }

    /// <summary>RN23: troca o áudio pela versão comprimida, só depois de pronta e com o novo arquivo fechado e com hash.</summary>
    public void SubstituirAudio(InfoAudio novo)
    {
        ArgumentNullException.ThrowIfNull(novo);
        ExigirStatus("RN23", StatusReuniao.Pronto);
        if (novo.Arquivo is null || novo.Bytes <= 0 || novo.Sha256.Length != 64)
        {
            throw new RegraNegocioException("RN23", "O novo áudio precisa estar fechado, com tamanho e hash registrados.");
        }

        Estado = Estado with { Audio = novo };
    }

    /// <summary>RN09 / RN11: pode ser reservada se está gravada ou se a reserva de outra máquina expirou.</summary>
    public bool PodeSerReservada(DateTimeOffset agora, TimeSpan expiracaoReserva) => Status switch
    {
        StatusReuniao.Gravado => Estado.Audio?.Arquivo is not null,
        StatusReuniao.Processando => Estado.ProcessandoDesde is { } desde && agora - desde > expiracaoReserva,
        _ => false,
    };

    /// <summary>RN10: reserva para processamento nesta máquina.</summary>
    public void Reservar(string maquina, DateTimeOffset agora, TimeSpan expiracaoReserva)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(maquina);
        if (!PodeSerReservada(agora, expiracaoReserva))
        {
            throw new RegraNegocioException("RN09", $"A reunião não pode ser processada no status {Status}.");
        }

        Estado = Estado with { Status = StatusReuniao.Processando, Maquina = maquina, ProcessandoDesde = agora };
    }

    /// <summary>RN16: transcrição exportada com sucesso.</summary>
    public void MarcarPronto(string modeloWhisper, IReadOnlyDictionary<string, string?> falantes)
    {
        ExigirStatus("RN16", StatusReuniao.Processando);
        Estado = Estado with
        {
            Status = StatusReuniao.Pronto,
            ModeloWhisper = modeloWhisper,
            Falantes = new Dictionary<string, string?>(falantes),
            ProcessandoDesde = null,
            Erro = null,
        };
    }

    /// <summary>RN13: registra uma falha; volta para a fila ou vai para <see cref="StatusReuniao.Erro"/>.</summary>
    public void RegistrarFalha(string erro, int maxTentativas)
    {
        ExigirStatus("RN13", StatusReuniao.Processando);
        var tentativas = Estado.Tentativas + 1;
        Estado = Estado with
        {
            Tentativas = tentativas,
            Status = tentativas >= maxTentativas ? StatusReuniao.Erro : StatusReuniao.Gravado,
            Erro = Limitar(erro),
            Maquina = null,
            ProcessandoDesde = null,
        };
    }

    /// <summary>UC05 / RN13: reprocessamento manual zera as tentativas.</summary>
    public void PrepararReprocessamento()
    {
        ExigirStatus("RN13", StatusReuniao.Erro, StatusReuniao.Pronto);
        if (Estado.Audio?.Arquivo is null)
        {
            throw new RegraNegocioException("RN20", "O áudio desta reunião já foi apagado pela retenção.");
        }

        Estado = Estado with { Status = StatusReuniao.Gravado, Tentativas = 0, Erro = null, Maquina = null, ProcessandoDesde = null };
    }

    /// <summary>RN18: processamento interrompido nesta máquina volta para a fila.</summary>
    public void RecuperarProcessamento()
    {
        ExigirStatus("RN18", StatusReuniao.Processando);
        Estado = Estado with { Status = StatusReuniao.Gravado, Maquina = null, ProcessandoDesde = null };
    }

    /// <summary>UC06: gravação com áudio irrecuperável.</summary>
    public void MarcarAudioCorrompido(string detalhe)
    {
        ExigirStatus("RN17", StatusReuniao.Gravando);
        Estado = Estado with { Status = StatusReuniao.Erro, Erro = Limitar($"Áudio corrompido: {detalhe}") };
    }

    /// <summary>RN19: altera só o nome exibido do falante.</summary>
    public void RenomearFalante(string falanteId, string? nome)
    {
        if (!Estado.Falantes.ContainsKey(falanteId))
        {
            throw new RegraNegocioException("RN19", "Falante não encontrado nesta reunião.");
        }

        var limpo = string.IsNullOrWhiteSpace(nome) ? null : nome.Trim();
        if (limpo is { Length: > 60 } || (limpo?.Any(char.IsControl) ?? false))
        {
            throw new RegraNegocioException("RN19", "Nome de falante inválido (até 60 caracteres).");
        }

        Estado = Estado with { Falantes = new Dictionary<string, string?>(Estado.Falantes) { [falanteId] = limpo } };
    }

    /// <summary>RN20: retenção apaga o áudio e mantém a transcrição.</summary>
    public void RegistrarAudioApagado()
    {
        if (Estado.Audio is null)
        {
            return;
        }

        Estado = Estado with { Audio = Estado.Audio with { Arquivo = null } };
    }

    /// <summary>Nome a exibir para um falante: o nome definido ou o rótulo padrão.</summary>
    public string NomeDoFalante(string falanteId) =>
        Estado.Falantes.TryGetValue(falanteId, out var nome) && !string.IsNullOrWhiteSpace(nome)
            ? nome
            : Models.Falantes.RotuloPadrao(falanteId);

    private void ExigirStatus(string regra, params StatusReuniao[] permitidos)
    {
        if (!permitidos.Contains(Status))
        {
            throw new RegraNegocioException(regra, $"Operação não permitida no status {Status}.");
        }
    }

    private static string Limitar(string texto) =>
        texto.Length <= TamanhoMaximoErro ? texto : texto[..TamanhoMaximoErro];
}
