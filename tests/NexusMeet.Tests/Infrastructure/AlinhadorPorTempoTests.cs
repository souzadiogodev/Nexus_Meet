using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Alinhamento;

namespace NexusMeet.Tests.Infrastructure;

public class AlinhadorPorTempoTests
{
    private static Segmento S(double inicio, Canal canal, string texto) =>
        new(TimeSpan.FromSeconds(inicio), TimeSpan.FromSeconds(inicio + 3), canal, texto);

    private readonly AlinhadorPorTempo alinhador = new();

    [Fact]
    public void Fase1_canal1_e_MIC_canal2_e_OUT()
    {
        var r = alinhador.Alinhar([S(5, Canal.Sistema, "Oi"), S(1, Canal.Microfone, "Bom dia")], []);

        Assert.Collection(
            r,
            s => Assert.Equal((Falantes.Microfone, "Bom dia"), (s.FalanteId, s.Texto)),
            s => Assert.Equal((Falantes.Outros, "Oi"), (s.FalanteId, s.Texto)));
    }

    [Theory]
    [InlineData("[MÚSICA]")]
    [InlineData(" [Música] ")]
    [InlineData("(risos)")]
    [InlineData("[BLANK_AUDIO] ...")]
    [InlineData("♪")]
    [InlineData("")]
    public void Descarta_alucinacoes_em_silencio(string texto) =>
        Assert.Empty(alinhador.Alinhar([S(0, Canal.Microfone, texto)], []));

    [Fact]
    public void Mantem_texto_com_marcacao_no_meio()
    {
        var r = alinhador.Alinhar([S(0, Canal.Microfone, "Vamos começar [risos] agora")], []);
        Assert.Single(r);
    }

    [Fact]
    public void Remove_eco_do_microfone_RN15()
    {
        var r = alinhador.Alinhar(
        [
            S(10.0, Canal.Sistema, "Antes disso, preciso que o ponto seja revisado."),
            S(10.6, Canal.Microfone, "antes disso preciso que o ponto seja revisado"),
            S(20.0, Canal.Microfone, "Combinado, eu reviso."),
        ], []);

        Assert.Equal(2, r.Count);
        Assert.DoesNotContain(r, s => s.Canal == Canal.Microfone && s.Inicio == TimeSpan.FromSeconds(10.6));
    }

    [Fact]
    public void Nao_remove_fala_parecida_distante_no_tempo()
    {
        var r = alinhador.Alinhar([S(10, Canal.Sistema, "Pode ser."), S(30, Canal.Microfone, "Pode ser.")], []);
        Assert.Equal(2, r.Count);
    }

    [Fact]
    public void Reuniao_longa_alinha_rapido()
    {
        // ~4 h com uma fala a cada 2 s em cada canal: antes era O(n²) comparações de Levenshtein
        var segmentos = new List<Segmento>();
        for (var i = 0; i < 7_200; i++)
        {
            segmentos.Add(S(i * 2, Canal.Microfone, $"Fala número {i} do microfone sobre o cronograma"));
            segmentos.Add(S((i * 2) + 1, Canal.Sistema, $"Resposta {i} do participante remoto sobre o ponto"));
        }

        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var r = alinhador.Alinhar(segmentos, []);

        Assert.Equal(segmentos.Count, r.Count);
        Assert.True(relogio.Elapsed < TimeSpan.FromSeconds(5), $"Demorou {relogio.Elapsed}");
    }

    [Fact]
    public void Fase2_usa_falante_de_maior_sobreposicao_RN14()
    {
        var trechos = new[]
        {
            new TrechoFalante(TimeSpan.FromSeconds(0), TimeSpan.FromSeconds(6), "F1"),
            new TrechoFalante(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(20), "F2"),
        };

        var r = alinhador.Alinhar([S(5, Canal.Sistema, "texto")], trechos);

        Assert.Equal("F2", r[0].FalanteId);
    }
}
