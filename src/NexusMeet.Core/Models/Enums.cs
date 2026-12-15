namespace NexusMeet.Core.Models;

/// <summary>Ciclo de vida da reunião (ver docs/DIAGRAMA-DE-CLASSES.md).</summary>
public enum StatusReuniao
{
    Gravando,
    Gravado,
    Processando,
    Pronto,
    Erro,
}

public enum TipoReuniao
{
    Online,
    Presencial,
}

/// <summary>Canal de áudio: 1 = microfone, 2 = sistema (RN06).</summary>
public enum Canal
{
    Microfone = 1,
    Sistema = 2,
}

public enum OrigemFalante
{
    Microfone,
    Sistema,
    Diarizado,
}
