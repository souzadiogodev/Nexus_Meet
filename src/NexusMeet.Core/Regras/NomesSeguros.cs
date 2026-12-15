using System.Globalization;
using System.Text;

namespace NexusMeet.Core.Regras;

/// <summary>
/// Gera e valida nomes que viram pastas no disco.
/// Protege contra path traversal e nomes reservados do Windows (ver regras de segurança).
/// </summary>
public static class NomesSeguros
{
    public const int TamanhoMaximoSlug = 50;
    public const int TamanhoMaximoCliente = 60;

    private static readonly HashSet<string> Reservados = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// RN05: título em minúsculas, sem acentos, com espaços e caracteres inválidos trocados por '-', até 50 caracteres.
    /// </summary>
    public static string Slug(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var sb = new StringBuilder(texto.Length);
        var ultimoHifen = true;
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var minusculo = char.ToLowerInvariant(c);
            if (char.IsAsciiLetterLower(minusculo) || char.IsAsciiDigit(minusculo))
            {
                sb.Append(minusculo);
                ultimoHifen = false;
            }
            else if (!ultimoHifen)
            {
                sb.Append('-');
                ultimoHifen = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length > TamanhoMaximoSlug)
        {
            slug = slug[..TamanhoMaximoSlug].TrimEnd('-');
        }

        return slug.Length == 0 ? "reuniao" : slug;
    }

    /// <summary>
    /// Normaliza e valida o nome de um cliente (vira nome de pasta).
    /// Aceita letras (com acento), números, espaço, '-', '_' e '.'; rejeita '..', nomes reservados e separadores.
    /// </summary>
    /// <exception cref="RegraNegocioException">Nome inválido.</exception>
    public static string NomeCliente(string nome)
    {
        ArgumentNullException.ThrowIfNull(nome);
        var limpo = string.Join(' ', nome.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        if (limpo.Length is 0 or > TamanhoMaximoCliente)
        {
            throw new RegraNegocioException("RN01", $"O nome do cliente deve ter de 1 a {TamanhoMaximoCliente} caracteres.");
        }

        foreach (var c in limpo)
        {
            if (!(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.'))
            {
                throw new RegraNegocioException("RN01", $"O nome do cliente contém um caractere não permitido: '{c}'.");
            }
        }

        if (limpo.StartsWith('.') || limpo.EndsWith('.') || limpo.Contains("..", StringComparison.Ordinal))
        {
            throw new RegraNegocioException("RN01", "O nome do cliente não pode começar ou terminar com ponto nem conter '..'.");
        }

        var baseNome = limpo.Split('.')[0].Trim();
        if (Reservados.Contains(baseNome))
        {
            throw new RegraNegocioException("RN01", $"'{limpo}' é um nome reservado do Windows.");
        }

        return limpo;
    }

    /// <summary>Identificador da reunião: <c>AAAA-MM-DD_HHmm_slug</c>, com sufixo -2, -3... em caso de colisão (RN05).</summary>
    public static string IdReuniao(DateTimeOffset inicio, string titulo, Func<string, bool> jaExiste)
    {
        ArgumentNullException.ThrowIfNull(jaExiste);
        var baseId = $"{inicio.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture)}_{Slug(titulo)}";
        if (!jaExiste(baseId))
        {
            return baseId;
        }

        for (var n = 2; n < 1000; n++)
        {
            var candidato = $"{baseId}-{n}";
            if (!jaExiste(candidato))
            {
                return candidato;
            }
        }

        throw new RegraNegocioException("RN05", "Não foi possível gerar um identificador único para a reunião.");
    }

    /// <summary>Confere se um id lido do disco tem o formato esperado (defesa contra arquivos adulterados).</summary>
    public static bool IdValido(string id) =>
        id.Length is >= 17 and <= 80
        && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_')
        && DateTime.TryParseExact(id[..15], "yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
