namespace NexusMeet.Infrastructure.Comum;

/// <summary>Pastas da aplicação: temporários (%TEMP%\NexusMeet) e modelos (relativos ao executável).</summary>
public static class CaminhosApp
{
    public static readonly string PastaTemporaria = Path.Combine(Path.GetTempPath(), "NexusMeet");

    /// <summary>Caminhos relativos partem da pasta do executável (docs/ARQUITETURA.md).</summary>
    public static string ResolverModelo(string caminho) =>
        Path.IsPathFullyQualified(caminho) ? caminho : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, caminho));

    /// <summary>Cria uma subpasta temporária exclusiva.</summary>
    public static string NovaPastaTemporaria() =>
        Directory.CreateDirectory(Path.Combine(PastaTemporaria, Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>Caminho exclusivo para um arquivo temporário (não cria o arquivo).</summary>
    public static string NovoArquivoTemporario(string extensao)
    {
        Directory.CreateDirectory(PastaTemporaria);
        return Path.Combine(PastaTemporaria, Guid.NewGuid().ToString("N") + extensao);
    }

    /// <summary>Apaga sobras de execuções anteriores (chamado ao iniciar a fila).</summary>
    public static void LimparTemporarios()
    {
        if (Directory.Exists(PastaTemporaria))
        {
            ApagarPasta(PastaTemporaria);
        }
    }

    /// <summary>Apaga sem lançar: arquivo preso (antivírus, indexador) fica para a próxima limpeza.</summary>
    public static void ApagarPasta(string pasta)
    {
        try
        {
            Directory.Delete(pasta, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
