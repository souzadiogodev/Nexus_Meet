using System.Globalization;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Video;

/// <summary>Configuração já validada de uma captura (fora da faixa vira o limite mais próximo).</summary>
public sealed record ConfigCaptura(int Fps, int AlturaMaxima, int Kbps)
{
    public static ConfigCaptura De(OpcoesVideo opcoes)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        return new(Math.Clamp(opcoes.Fps, 1, 30), Math.Clamp(opcoes.AlturaMaxima, 240, 1080), Math.Clamp(opcoes.Kbps, 100, 8000));
    }
}

/// <summary>Uma pasta de vídeos de reunião, como a retenção a enxerga.</summary>
public sealed record PastaVideo(string Caminho, DateTimeOffset Criada, long Bytes);

/// <summary>Regras puras do vídeo (sem Windows nem disco), para serem testadas.</summary>
public static class RegrasVideo
{
    public const string Prefixo = "video-";
    public const string Extensao = ".mp4";

    /// <summary>Próximo nome livre: video-001.mp4, video-002.mp4... Continua a numeração ao religar o vídeo.</summary>
    public static string ProximoArquivo(IEnumerable<string> existentes)
    {
        ArgumentNullException.ThrowIfNull(existentes);
        var maior = 0;
        foreach (var nome in existentes.Select(Path.GetFileName))
        {
            if (nome is not null
                && nome.StartsWith(Prefixo, StringComparison.OrdinalIgnoreCase)
                && nome.EndsWith(Extensao, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(nome.AsSpan(Prefixo.Length, nome.Length - Prefixo.Length - Extensao.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                maior = Math.Max(maior, n);
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Prefixo}{maior + 1:000}{Extensao}");
    }

    /// <summary>Mantém a proporção, limita a altura e arredonda para par (exigência do H.264).</summary>
    public static (int Largura, int Altura) TamanhoSaida(int largura, int altura, int alturaMaxima)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(largura, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(altura, 1);
        var h = Math.Min(altura, alturaMaxima);
        var w = (int)Math.Round(largura * (double)h / altura);
        return (Math.Max(2, w & ~1), Math.Max(2, h & ~1));
    }

    /// <summary>
    /// Quais pastas apagar: primeiro as mais velhas que <paramref name="dias"/>; depois, se o total ainda passar de
    /// <paramref name="limiteBytes"/>, as mais antigas até caber. A pasta em uso (vídeo gravando) nunca é apagada.
    /// </summary>
    public static IReadOnlyList<string> PlanejarRetencao(
        IReadOnlyList<PastaVideo> pastas, DateTimeOffset agora, int dias, long limiteBytes, string? emUso)
    {
        ArgumentNullException.ThrowIfNull(pastas);
        var candidatas = pastas
            .Where(p => emUso is null || !string.Equals(Path.GetFullPath(p.Caminho), Path.GetFullPath(emUso), StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Criada)
            .ToList();
        var apagar = new List<string>();
        var total = pastas.Sum(p => p.Bytes);

        if (dias > 0)
        {
            var limite = agora - TimeSpan.FromDays(dias);
            foreach (var p in candidatas.Where(p => p.Criada < limite))
            {
                apagar.Add(p.Caminho);
                total -= p.Bytes;
            }
        }

        if (limiteBytes > 0)
        {
            foreach (var p in candidatas.Where(p => !apagar.Contains(p.Caminho)))
            {
                if (total <= limiteBytes)
                {
                    break;
                }

                apagar.Add(p.Caminho);
                total -= p.Bytes;
            }
        }

        return apagar;
    }
}
