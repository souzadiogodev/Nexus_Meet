namespace NexusMeet.Core.Regras;

/// <summary>Violação de uma regra de negócio (RNxx de docs/REGRAS-DE-NEGOCIO.md).</summary>
public sealed class RegraNegocioException : Exception
{
    public RegraNegocioException()
    {
    }

    public RegraNegocioException(string message)
        : base(message)
    {
    }

    public RegraNegocioException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public RegraNegocioException(string regra, string message)
        : base($"{regra}: {message}")
    {
        Regra = regra;
    }

    /// <summary>Identificador da regra, por exemplo "RN02".</summary>
    public string? Regra { get; }
}
