using NexusMeet.Core.Regras;

namespace NexusMeet.Tests.Core;

public class NomesSegurosTests
{
    [Theory]
    [InlineData("Alinhamento RH", "alinhamento-rh")]
    [InlineData("Revisão de Orçamento — Fase 2!", "revisao-de-orcamento-fase-2")]
    [InlineData("  ../../Windows/System32  ", "windows-system32")]
    [InlineData("!!!", "reuniao")]
    [InlineData("", "reuniao")]
    public void Slug_gera_texto_seguro(string titulo, string esperado) =>
        Assert.Equal(esperado, NomesSeguros.Slug(titulo));

    [Fact]
    public void Slug_limita_a_50_caracteres_sem_hifen_no_fim()
    {
        var slug = NomesSeguros.Slug(new string('a', 49) + " bbbb");
        Assert.True(slug.Length <= NomesSeguros.TamanhoMaximoSlug);
        Assert.False(slug.EndsWith('-'));
    }

    [Fact]
    public void IdReuniao_acrescenta_sufixo_em_colisao()
    {
        var inicio = new DateTimeOffset(2026, 12, 15, 14, 0, 0, TimeSpan.FromHours(-3));
        var existentes = new HashSet<string> { "2026-12-15_1400_alinhamento", "2026-12-15_1400_alinhamento-2" };

        var id = NomesSeguros.IdReuniao(inicio, "Alinhamento", existentes.Contains);

        Assert.Equal("2026-12-15_1400_alinhamento-3", id);
        Assert.True(NomesSeguros.IdValido(id));
    }

    [Theory]
    [InlineData("Construtora Alfa", "Construtora Alfa")]
    [InlineData("  Cliente   Beta ", "Cliente Beta")]
    [InlineData("NSI", "NSI")]
    [InlineData("Ação_Social-2", "Ação_Social-2")]
    public void NomeCliente_aceita_e_normaliza(string nome, string esperado) =>
        Assert.Equal(esperado, NomesSeguros.NomeCliente(nome));

    [Theory]
    [InlineData("..")]
    [InlineData("../fora")]
    [InlineData("a\\b")]
    [InlineData("C:")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData(".oculto")]
    [InlineData("")]
    [InlineData("cliente*")]
    public void NomeCliente_rejeita_nomes_perigosos(string nome) =>
        Assert.Throws<RegraNegocioException>(() => NomesSeguros.NomeCliente(nome));

    [Theory]
    [InlineData("../2026-12-15_1400_x")]
    [InlineData("2026-13-45_9999_x")]
    [InlineData("qualquer-coisa")]
    [InlineData("2026-12-15_1400_X")]
    public void IdValido_rejeita_formatos_invalidos(string id) =>
        Assert.False(NomesSeguros.IdValido(id));
}
