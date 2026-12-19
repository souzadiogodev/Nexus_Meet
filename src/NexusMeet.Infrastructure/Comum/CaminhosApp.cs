namespace NexusMeet.Infrastructure.Comum;

/// <summary>Pastas da aplicação: temporários (%TEMP%\NexusMeet) e modelos (relativos ao executável).</summary>
public static class CaminhosApp
{
    public static readonly string PastaTemporaria = Path.Combine(Path.GetTempPath(), "NexusMeet");

    /// <summary>Quantas pastas acima do executável procurar (bin\Release\net10.0-windows...\ fica 5 níveis abaixo da raiz do repositório).</summary>
    internal const int NiveisAcima = 6;

    /// <summary>
    /// Caminhos relativos partem da pasta do executável (docs/ARQUITETURA.md). Se o modelo não estiver lá,
    /// procura nas pastas acima: rodando do código-fonte, acha o <c>models/</c> da raiz do repositório sem copiar
    /// nem criar atalho. Se não achar em lugar nenhum, devolve o caminho ao lado do executável (é o que a
    /// mensagem de erro mostra).
    /// </summary>
    public static string ResolverModelo(string caminho) => ResolverModelo(caminho, AppContext.BaseDirectory);

    internal static string ResolverModelo(string caminho, string pastaBase)
    {
        if (Path.IsPathFullyQualified(caminho))
        {
            return caminho;
        }

        var aoLado = Path.GetFullPath(Path.Combine(pastaBase, caminho));
        if (File.Exists(aoLado))
        {
            return aoLado;
        }

        var pasta = Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pastaBase)));
        for (var i = 0; i < NiveisAcima && pasta is not null; i++, pasta = pasta.Parent)
        {
            var candidato = Path.GetFullPath(Path.Combine(pasta.FullName, caminho));
            if (File.Exists(candidato))
            {
                return candidato;
            }
        }

        return aoLado;
    }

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
