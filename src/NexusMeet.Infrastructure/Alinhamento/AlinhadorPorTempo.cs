using System.Text.RegularExpressions;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;

namespace NexusMeet.Infrastructure.Alinhamento;

/// <summary>
/// RN14: canal 1 → <see cref="Falantes.Microfone"/>; canal 2 → falante diarizado de maior sobreposição
/// ou <see cref="Falantes.Outros"/> sem diarização.
/// RN15: remove do canal 1 o eco de falas do canal 2.
/// Também descarta alucinações típicas do Whisper em silêncio ("[MÚSICA]", "(risos)"), confirmadas na Fase 0.
/// </summary>
public sealed partial class AlinhadorPorTempo : IAlinhador
{
    public static readonly TimeSpan JanelaEco = TimeSpan.FromSeconds(2);
    public const double SimilaridadeEco = 0.8;

    /// <summary>Textos maiores que isso não entram na comparação de eco (limita o custo do Levenshtein).</summary>
    private const int TamanhoMaximoComparacao = 400;

    public IReadOnlyList<Segmento> Alinhar(IReadOnlyList<Segmento> segmentos, IReadOnlyList<TrechoFalante> trechos)
    {
        ArgumentNullException.ThrowIfNull(segmentos);
        ArgumentNullException.ThrowIfNull(trechos);

        var validos = segmentos
            .Where(s => !SomenteMarcacoes(s.Texto))
            .Select(s => s with { Texto = s.Texto.Trim(), FalanteId = FalanteDe(s, trechos) })
            .ToList();

        // Ordenado por início: cada fala do mic só é comparada com as do sistema dentro da janela de 2 s
        // (busca binária), em vez de com todas — reuniões longas têm milhares de segmentos.
        var doSistema = validos.Where(s => s.Canal == Canal.Sistema).OrderBy(s => s.Inicio).ToList();
        var inicios = doSistema.Select(s => s.Inicio).ToList();
        validos.RemoveAll(s => s.Canal == Canal.Microfone && EhEco(s, doSistema, inicios));

        return [.. validos.OrderBy(s => s.Inicio).ThenBy(s => s.Canal)];
    }

    /// <summary>Texto vazio ou formado só por marcações entre colchetes/parênteses.</summary>
    internal static bool SomenteMarcacoes(string texto) =>
        string.IsNullOrWhiteSpace(RegexMarcacoes().Replace(texto, string.Empty).Trim(' ', '.', ',', '-', '♪'));

    /// <summary>Similaridade entre 0 e 1 (Levenshtein normalizado sobre o texto sem acentos e pontuação).</summary>
    internal static double Similaridade(string a, string b)
    {
        var x = NomesSeguros.Slug(a);
        var y = NomesSeguros.Slug(b);
        var maior = Math.Max(x.Length, y.Length);
        return maior == 0 ? 1 : 1 - ((double)Levenshtein(x, y) / maior);
    }

    private static string FalanteDe(Segmento s, IReadOnlyList<TrechoFalante> trechos)
    {
        if (s.Canal == Canal.Microfone)
        {
            return Falantes.Microfone;
        }

        var melhor = trechos
            .Select(t => (Trecho: t, Tempo: s.Sobreposicao(t)))
            .Where(x => x.Tempo > TimeSpan.Zero)
            .OrderByDescending(x => x.Tempo)
            .FirstOrDefault();

        return melhor.Trecho?.FalanteId ?? Falantes.Outros;
    }

    private static bool EhEco(Segmento doMic, List<Segmento> doSistema, List<TimeSpan> inicios)
    {
        if (doMic.Texto.Length > TamanhoMaximoComparacao)
        {
            return false;
        }

        var i = inicios.BinarySearch(doMic.Inicio - JanelaEco);
        for (i = i < 0 ? ~i : i; i < doSistema.Count && doSistema[i].Inicio < doMic.Inicio + JanelaEco; i++)
        {
            var s = doSistema[i];
            if (s.Texto.Length <= TamanhoMaximoComparacao && Similaridade(s.Texto, doMic.Texto) >= SimilaridadeEco)
            {
                return true;
            }
        }

        return false;
    }

    private static int Levenshtein(string a, string b)
    {
        var anterior = new int[b.Length + 1];
        var atual = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            anterior[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            atual[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var custo = a[i - 1] == b[j - 1] ? 0 : 1;
                atual[j] = Math.Min(Math.Min(atual[j - 1] + 1, anterior[j] + 1), anterior[j - 1] + custo);
            }

            (anterior, atual) = (atual, anterior);
        }

        return anterior[b.Length];
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RegexMarcacoes();
}
