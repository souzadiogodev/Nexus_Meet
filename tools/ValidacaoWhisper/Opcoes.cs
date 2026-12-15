using System.Globalization;
using NexusMeet.Infrastructure.Transcricao;

namespace NexusMeet.Tools.ValidacaoWhisper;

/// <summary>Opções de linha de comando, já validadas.</summary>
internal sealed record Opcoes(
    FileInfo Modelo,
    FileInfo Audio,
    string Idioma,
    int? Canal,
    int Threads,
    FileInfo? Saida,
    string? Sha256Esperado,
    int Feixe)
{
    public const string Ajuda = """
        Uso:
          ValidacaoWhisper --modelo <ggml-*.bin> --audio <arquivo.wav> [opções]

        Opções:
          --idioma <código>     Idioma da fala (padrão: pt)
          --canal <1|2>         Transcreve só um canal de um WAV estéreo (1 = mic, 2 = sistema)
          --threads <n>         Threads da CPU (padrão: núcleos lógicos)
          --saida <arquivo.md>  Salva a transcrição neste arquivo (padrão: só no console)
          --sha256 <hash>       Confere o hash do modelo antes de usar
          --feixe <1-8>         Hipóteses do beam search (padrão: 5, igual ao app; 1 = greedy)
          --ajuda               Mostra esta ajuda
        """;

    private static readonly string[] ExtensoesAudio = [".wav", ".mp3", ".m4a", ".flac"];

    /// <summary>Lê e valida os argumentos. Lança <see cref="ArgumentException"/> com mensagem amigável.</summary>
    public static Opcoes Ler(string[] args)
    {
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var chave = args[i];
            if (!chave.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Argumento inesperado: '{chave}'.");
            }

            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Faltou o valor de '{chave}'.");
            }

            valores[chave[2..]] = args[++i];
        }

        var conhecidas = new[] { "modelo", "audio", "idioma", "canal", "threads", "saida", "sha256", "feixe" };
        var desconhecida = valores.Keys.FirstOrDefault(k => !conhecidas.Contains(k, StringComparer.OrdinalIgnoreCase));
        if (desconhecida is not null)
        {
            throw new ArgumentException($"Opção desconhecida: '--{desconhecida}'.");
        }

        var modelo = ArquivoExistente(valores, "modelo", [".bin"]);
        var audio = ArquivoExistente(valores, "audio", ExtensoesAudio);

        var idioma = valores.GetValueOrDefault("idioma", "pt");
        if (idioma.Length is < 2 or > 5 || !idioma.All(char.IsAsciiLetterLower))
        {
            throw new ArgumentException("Idioma inválido. Use um código como 'pt' ou 'en'.");
        }

        int? canal = null;
        if (valores.TryGetValue("canal", out var textoCanal))
        {
            canal = textoCanal switch
            {
                "1" => 1,
                "2" => 2,
                _ => throw new ArgumentException("Canal deve ser 1 ou 2."),
            };
        }

        var threads = Environment.ProcessorCount;
        if (valores.TryGetValue("threads", out var textoThreads)
            && (!int.TryParse(textoThreads, NumberStyles.None, CultureInfo.InvariantCulture, out threads)
                || threads < 1 || threads > 256))
        {
            throw new ArgumentException("Threads deve ser um número entre 1 e 256.");
        }

        FileInfo? saida = null;
        if (valores.TryGetValue("saida", out var textoSaida))
        {
            saida = new FileInfo(Path.GetFullPath(textoSaida));
            if (!string.Equals(saida.Extension, ".md", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A saída deve ser um arquivo .md.");
            }

            if (saida.Directory is { Exists: false })
            {
                throw new ArgumentException("A pasta da saída não existe.");
            }
        }

        string? sha = null;
        if (valores.TryGetValue("sha256", out var textoSha))
        {
            sha = textoSha.Trim().ToLowerInvariant();
            if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigitLower))
            {
                throw new ArgumentException("SHA-256 inválido: esperado 64 caracteres hexadecimais.");
            }
        }

        var feixe = DecodificacaoWhisper.FeixePadrao;
        if (valores.TryGetValue("feixe", out var textoFeixe)
            && (!int.TryParse(textoFeixe, NumberStyles.None, CultureInfo.InvariantCulture, out feixe)
                || feixe < 1 || feixe > DecodificacaoWhisper.FeixeMaximo))
        {
            throw new ArgumentException($"Feixe deve ser um número entre 1 e {DecodificacaoWhisper.FeixeMaximo}.");
        }

        return new Opcoes(modelo, audio, idioma, canal, threads, saida, sha, feixe);
    }

    private static FileInfo ArquivoExistente(Dictionary<string, string> valores, string chave, string[] extensoes)
    {
        if (!valores.TryGetValue(chave, out var caminho))
        {
            throw new ArgumentException($"Informe --{chave}.");
        }

        var arquivo = new FileInfo(Path.GetFullPath(caminho));
        if (!arquivo.Exists)
        {
            throw new ArgumentException($"Arquivo de --{chave} não encontrado: {arquivo.Name}");
        }

        if (!extensoes.Contains(arquivo.Extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Extensão não suportada em --{chave}: {arquivo.Extension} (aceitas: {string.Join(", ", extensoes)}).");
        }

        return arquivo;
    }
}
