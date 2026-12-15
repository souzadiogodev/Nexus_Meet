using System.Text;

namespace NexusMeet.Infrastructure.Comum;

/// <summary>Escrita atômica e caminhos protegidos contra path traversal.</summary>
internal static class ArquivosSeguros
{
    /// <summary>Tamanho máximo aceito para JSON lido do disco (defesa contra arquivos adulterados).</summary>
    public const long TamanhoMaximoJson = 50L * 1024 * 1024;

    /// <summary>Grava em <c>arquivo.tmp</c> e renomeia: quem lê nunca vê um arquivo pela metade (RNF06).</summary>
    public static async Task GravarAtomicoAsync(string caminho, string conteudo, CancellationToken ct)
    {
        var temporario = caminho + ".tmp";
        await using (var fluxo = new FileStream(temporario, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.Asynchronous))
        await using (var escritor = new StreamWriter(fluxo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            await escritor.WriteAsync(conteudo.AsMemory(), ct);
        }

        File.Move(temporario, caminho, overwrite: true);
    }

    /// <summary>Lê um texto pequeno do disco, recusando arquivos grandes demais.</summary>
    public static async Task<string> LerLimitadoAsync(string caminho, long limiteBytes, CancellationToken ct)
    {
        var info = new FileInfo(caminho);
        if (info.Length > limiteBytes)
        {
            throw new InvalidDataException($"Arquivo {info.Name} maior que o limite permitido.");
        }

        return await File.ReadAllTextAsync(caminho, Encoding.UTF8, ct);
    }

    /// <summary>Junta partes a uma raiz e garante que o resultado continua dentro dela.</summary>
    /// <exception cref="UnauthorizedAccessException">O caminho escaparia da raiz.</exception>
    public static string CombinarDentroDe(string raiz, params string[] partes)
    {
        var raizCompleta = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raiz));
        foreach (var parte in partes)
        {
            if (string.IsNullOrWhiteSpace(parte) || Path.IsPathRooted(parte) || parte.Contains(':', StringComparison.Ordinal)
                || parte.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0 || parte is "." or "..")
            {
                throw new UnauthorizedAccessException("Nome de pasta inválido.");
            }
        }

        var resultado = Path.GetFullPath(Path.Combine([raizCompleta, .. partes]));
        if (!resultado.StartsWith(raizCompleta + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("O caminho sairia da pasta raiz.");
        }

        return resultado;
    }
}
