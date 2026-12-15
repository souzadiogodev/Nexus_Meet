using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Transcricao;

namespace NexusMeet.Tests.Infrastructure;

public sealed class DecodificacaoWhisperTests
{
    [Fact]
    public void Padrao_usa_beam_search()
    {
        var opcoes = new OpcoesWhisper();

        Assert.Equal(DecodificacaoWhisper.FeixePadrao, opcoes.TamanhoFeixe);
        Assert.True(DecodificacaoWhisper.NormalizarFeixe(opcoes.TamanhoFeixe) > 1, "O padrão não pode ser greedy (loop de repetição na Fase 0).");
    }

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    [InlineData(8, 8)]
    [InlineData(50, DecodificacaoWhisper.FeixeMaximo)]
    public void Normaliza_feixe_entre_1_e_o_maximo(int configurado, int esperado)
    {
        Assert.Equal(esperado, DecodificacaoWhisper.NormalizarFeixe(configurado));
    }

    [Fact]
    public void ComFeixe_rejeita_construtor_nulo()
    {
        Assert.Throws<ArgumentNullException>(() => DecodificacaoWhisper.ComFeixe(null!, 5));
    }
}
