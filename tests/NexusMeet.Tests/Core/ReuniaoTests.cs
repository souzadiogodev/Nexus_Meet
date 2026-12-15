using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;

namespace NexusMeet.Tests.Core;

public class ReuniaoTests
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 15, 14, 0, 0, TimeSpan.FromHours(-3));
    private static readonly TimeSpan Expiracao = TimeSpan.FromHours(6);
    private static readonly InfoAudio Audio = new("audio.wav", 1000, new string('a', 64));

    internal static Reuniao NovaGravada()
    {
        var r = Reuniao.Nova("2026-12-15_1400_teste", "Construtora Alfa", "Teste", true, "pc-escritorio", Agora);
        r.MarcarGravado(Audio, TimeSpan.FromMinutes(10), TipoReuniao.Online);
        return r;
    }

    [Fact]
    public void Nova_sem_consentimento_viola_RN02()
    {
        var ex = Assert.Throws<RegraNegocioException>(() =>
            Reuniao.Nova("2026-12-15_1400_teste", "Cliente", "Título", false, "pc", Agora));
        Assert.Equal("RN02", ex.Regra);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("   ")]
    [InlineData("linha\nquebrada")]
    public void Titulo_invalido_viola_RN03(string titulo)
    {
        var ex = Assert.Throws<RegraNegocioException>(() =>
            Reuniao.Nova("2026-12-15_1400_teste", "Cliente", titulo, true, "pc", Agora));
        Assert.Equal("RN03", ex.Regra);
    }

    [Fact]
    public void MarcarGravado_exige_hash_e_tamanho_RN07()
    {
        var r = Reuniao.Nova("2026-12-15_1400_teste", "Cliente", "Teste", true, "pc", Agora);
        Assert.Throws<RegraNegocioException>(() => r.MarcarGravado(Audio with { Sha256 = "" }, TimeSpan.Zero, TipoReuniao.Online));
        Assert.Throws<RegraNegocioException>(() => r.MarcarGravado(Audio with { Bytes = 0 }, TimeSpan.Zero, TipoReuniao.Online));
    }

    [Fact]
    public void Fluxo_completo_ate_Pronto()
    {
        var r = NovaGravada();
        r.Reservar("pc", Agora, Expiracao);
        Assert.Equal(StatusReuniao.Processando, r.Status);

        r.MarcarPronto("ggml-small", new Dictionary<string, string?> { ["MIC"] = "Ana", ["OUT"] = null });

        Assert.Equal(StatusReuniao.Pronto, r.Status);
        Assert.Null(r.Estado.ProcessandoDesde);
        Assert.Equal("Ana", r.NomeDoFalante("MIC"));
        Assert.Equal("Outros", r.NomeDoFalante("OUT"));
    }

    [Fact]
    public void Falhas_voltam_para_fila_ate_o_limite_RN13()
    {
        var r = NovaGravada();
        for (var i = 1; i <= 2; i++)
        {
            r.Reservar("pc", Agora, Expiracao);
            r.RegistrarFalha("erro", maxTentativas: 3);
            Assert.Equal(StatusReuniao.Gravado, r.Status);
        }

        r.Reservar("pc", Agora, Expiracao);
        r.RegistrarFalha("erro final", maxTentativas: 3);
        Assert.Equal(StatusReuniao.Erro, r.Status);
        Assert.Equal(3, r.Estado.Tentativas);

        r.PrepararReprocessamento();
        Assert.Equal(StatusReuniao.Gravado, r.Status);
        Assert.Equal(0, r.Estado.Tentativas);
    }

    [Fact]
    public void Reserva_de_outra_maquina_so_expira_depois_do_prazo_RN11()
    {
        var r = NovaGravada();
        r.Reservar("notebook-01", Agora, Expiracao);

        Assert.False(r.PodeSerReservada(Agora.AddHours(5), Expiracao));
        Assert.True(r.PodeSerReservada(Agora.AddHours(7), Expiracao));
    }

    [Fact]
    public void Reprocessar_sem_audio_viola_RN20()
    {
        var r = NovaGravada();
        r.Reservar("pc", Agora, Expiracao);
        r.MarcarPronto("m", new Dictionary<string, string?>());
        r.RegistrarAudioApagado();

        var ex = Assert.Throws<RegraNegocioException>(r.PrepararReprocessamento);
        Assert.Equal("RN20", ex.Regra);
    }

    [Fact]
    public void Erro_longo_e_truncado()
    {
        var r = NovaGravada();
        r.Reservar("pc", Agora, Expiracao);
        r.RegistrarFalha(new string('x', 5000), 1);
        Assert.Equal(Reuniao.TamanhoMaximoErro, r.Estado.Erro!.Length);
    }
}
