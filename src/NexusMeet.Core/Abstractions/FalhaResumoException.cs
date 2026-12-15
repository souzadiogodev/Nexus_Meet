namespace NexusMeet.Core.Abstractions;

/// <summary>Motivo de uma falha ao gerar a ata, independente do provedor usado.</summary>
public enum MotivoFalhaResumo
{
    Credencial,
    LimiteDeUso,
    Indisponivel,
    PedidoRecusado,
    SemConexao,
    ConteudoRecusado,
    EntradaGrandeDemais,
    RespostaVazia,
    Outro,
}

/// <summary>
/// Falha de um <see cref="IResumidor"/>. Cada implementação traduz os erros do seu provedor para
/// estes motivos, para quem usa o resumidor não depender de nenhum SDK.
/// </summary>
public sealed class FalhaResumoException : Exception
{
    public FalhaResumoException()
    {
    }

    public FalhaResumoException(string message)
        : base(message)
    {
    }

    public FalhaResumoException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public FalhaResumoException(MotivoFalhaResumo motivo, Exception? innerException = null)
        : base(motivo.ToString(), innerException)
    {
        Motivo = motivo;
    }

    public MotivoFalhaResumo Motivo { get; } = MotivoFalhaResumo.Outro;
}
