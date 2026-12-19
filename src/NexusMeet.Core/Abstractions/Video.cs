namespace NexusMeet.Core.Abstractions;

/// <summary>Uma janela aberta que pode ser gravada em vídeo (Fase 4).</summary>
public sealed record JanelaCaptura(nint Handle, string Titulo, string Processo)
{
    public override string ToString() => $"{Titulo} ({Processo})";
}

/// <summary>Um trecho de vídeo já fechado. Tempos em relação ao início do áudio da reunião.</summary>
public sealed record TrechoVideo(string Arquivo, TimeSpan Inicio, TimeSpan Fim, long Bytes);

/// <summary>
/// Fase 4 (opcional): grava uma janela em vídeo, em trechos, enquanto o áudio grava.
/// Roda separado do <see cref="IGravador"/>: se o vídeo falhar, o áudio continua (RN26).
/// </summary>
public interface IGravadorVideo : IAsyncDisposable
{
    /// <summary>Este Windows consegue capturar janelas.</summary>
    bool Suportado { get; }

    bool Gravando { get; }

    /// <summary>Tamanho atual do trecho em gravação (0 se nenhum).</summary>
    long BytesTrechoAtual { get; }

    /// <summary>
    /// O vídeo parou sozinho (janela fechada, erro do encoder ou pouco espaço em disco). O áudio não é afetado.
    /// A tela deve chamar <see cref="PararAsync"/> para recolher os trechos.
    /// </summary>
    event EventHandler<string>? ParadaAutomatica;

    IReadOnlyList<JanelaCaptura> ListarJanelas();

    /// <summary>Começa a gravar a janela na pasta. Se a janela mudar de tamanho, abre outro trecho sozinho.</summary>
    Task IniciarAsync(JanelaCaptura janela, string pasta, TimeSpan inicioNoAudio, CancellationToken ct);

    /// <summary>Para e devolve os trechos gravados desde o <see cref="IniciarAsync"/>.</summary>
    Task<IReadOnlyList<TrechoVideo>> PararAsync(CancellationToken ct);
}
