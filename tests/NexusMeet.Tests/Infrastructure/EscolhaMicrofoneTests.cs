using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Tests.Infrastructure;

public sealed class EscolhaMicrofoneTests : IDisposable
{
    // Nomes reais do notebook da Fase 0: o fone Bluetooth expõe dois microfones parecidos
    private static readonly string[] Dispositivos =
    [
        "Grupo de microfones (Realtek(R) Audio)",
        "Headset (thinkplus-GM2 pro)",
        "Headset (thinkplus-GM2 pro Hands-Free)",
    ];

    private readonly string pasta = Directory.CreateTempSubdirectory("nexusmeet-pref-").FullName;

    public void Dispose() => Directory.Delete(pasta, recursive: true);

    private string Arquivo => Path.Combine(pasta, "preferencias.json");

    // ---------- Escolha do dispositivo ----------

    [Fact]
    public void Nome_exato_tem_prioridade_sobre_parte_do_nome()
    {
        // A escolha da tela é o nome completo; com dois "Headset (...)" parecidos, tem que pegar exatamente o escolhido
        Assert.Equal("Headset (thinkplus-GM2 pro)", DispositivosAudio.Escolher(Dispositivos, "Headset (thinkplus-GM2 pro)"));
        Assert.Equal("Headset (thinkplus-GM2 pro Hands-Free)", DispositivosAudio.Escolher(Dispositivos, "headset (THINKPLUS-GM2 PRO HANDS-FREE)"));
    }

    [Fact]
    public void Parte_do_nome_continua_valendo_para_o_appsettings()
    {
        Assert.Equal("Grupo de microfones (Realtek(R) Audio)", DispositivosAudio.Escolher(Dispositivos, "Realtek"));
    }

    [Fact]
    public void Dispositivo_desconectado_retorna_nulo()
    {
        Assert.Null(DispositivosAudio.Escolher(Dispositivos, "Microfone USB"));
        Assert.Null(DispositivosAudio.Escolher([], "Realtek"));
    }

    [Fact]
    public void Erro_de_microfone_ausente_explica_o_que_fazer()
    {
        var ex = new MicrofoneNaoEncontradoException("Microfone USB");

        Assert.Equal("Microfone USB", ex.Nome);
        Assert.Contains("Microfone USB", ex.Message, StringComparison.Ordinal);
        Assert.Contains("escolha outro", ex.Message, StringComparison.Ordinal);
    }

    // ---------- Preferências desta máquina ----------

    [Fact]
    public void Sem_arquivo_nao_ha_preferencia()
    {
        Assert.Null(new PreferenciasLocais(Arquivo).Microfone);
    }

    [Fact]
    public void Escolha_do_microfone_sobrevive_a_reabertura()
    {
        new PreferenciasLocais(Arquivo).SalvarMicrofone("Grupo de microfones (Realtek(R) Audio)");

        Assert.Equal("Grupo de microfones (Realtek(R) Audio)", new PreferenciasLocais(Arquivo).Microfone);
    }

    [Fact]
    public void Padrao_do_windows_fica_salvo_como_vazio()
    {
        var preferencias = new PreferenciasLocais(Arquivo);
        preferencias.SalvarMicrofone("Headset (thinkplus-GM2 pro)");

        preferencias.SalvarMicrofone(null);

        Assert.Equal(string.Empty, new PreferenciasLocais(Arquivo).Microfone); // diferente de "sem preferência" (null)
    }

    [Fact]
    public void Arquivo_corrompido_vale_como_sem_preferencia()
    {
        File.WriteAllText(Arquivo, "{ isto não é json");

        var preferencias = new PreferenciasLocais(Arquivo);

        Assert.Null(preferencias.Microfone);
        preferencias.SalvarMicrofone("Realtek"); // e dá para salvar por cima
        Assert.Equal("Realtek", preferencias.Microfone);
    }

    [Fact]
    public void Nome_longo_demais_e_rejeitado()
    {
        var preferencias = new PreferenciasLocais(Arquivo);

        Assert.Throws<ArgumentException>(() => preferencias.SalvarMicrofone(new string('x', PreferenciasLocais.TamanhoMaximoNome + 1)));
        Assert.Null(preferencias.Microfone);
    }

    [Fact]
    public void Cria_a_pasta_se_nao_existir()
    {
        var caminho = Path.Combine(pasta, "sub", "preferencias.json");

        new PreferenciasLocais(caminho).SalvarMicrofone("Realtek");

        Assert.True(File.Exists(caminho));
        Assert.False(File.Exists(caminho + ".tmp"));
    }
}
