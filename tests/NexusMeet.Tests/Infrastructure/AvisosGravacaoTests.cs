using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Alinhamento;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Exportacao;
using NexusMeet.Infrastructure.Gravacao;
using NexusMeet.Infrastructure.Persistencia;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.Tests.Infrastructure;

/// <summary>RN27: avisos de silêncio, parada por silêncio e lembrete de gravação longa.</summary>
public sealed class AvisosGravacaoTests
{
    private static readonly TimeSpan Leitura = TimeSpan.FromMilliseconds(250);
    private static readonly NiveisAudio Silencio = new(0.005f, 0f);
    private static readonly NiveisAudio Fala = new(0.3f, 0f);
    private static readonly NiveisAudio SomDoSistema = new(0f, 0.2f);

    private static readonly ConfigAvisosGravacao Padrao = ConfigAvisosGravacao.De(new OpcoesAudio());

    /// <summary>Simula leituras de 250 ms de <paramref name="de"/> até <paramref name="ate"/> e devolve os avisos com o instante.</summary>
    private static List<(TimeSpan Quando, AvisoGravacao Aviso)> Simular(MonitorGravacao monitor, TimeSpan de, TimeSpan ate, Func<TimeSpan, NiveisAudio> niveis)
    {
        var avisos = new List<(TimeSpan, AvisoGravacao)>();
        for (var t = de; t < ate; t += Leitura)
        {
            var aviso = monitor.Registrar(t, niveis(t));
            if (aviso != AvisoGravacao.Nenhum)
            {
                avisos.Add((t, aviso));
            }
        }

        return avisos;
    }

    private static TimeSpan Min(double m) => TimeSpan.FromMinutes(m);

    [Fact]
    public void Padroes_avisam_com_10_min_param_com_30_e_lembram_com_2_h()
    {
        Assert.Equal(new ConfigAvisosGravacao(Min(10), Min(30), TimeSpan.FromHours(2), TimeSpan.FromHours(1)), Padrao);
    }

    [Fact]
    public void Silencio_avisa_uma_vez_e_depois_pede_para_parar()
    {
        var monitor = new MonitorGravacao(Padrao);

        var avisos = Simular(monitor, TimeSpan.Zero, Min(40), _ => Silencio);

        Assert.Equal([AvisoGravacao.Silencio, AvisoGravacao.PararPorSilencio], avisos.Select(a => a.Aviso));
        Assert.InRange(avisos[0].Quando, Min(10), Min(10.6));
        Assert.InRange(avisos[1].Quando, Min(30), Min(30.6));
    }

    [Fact]
    public void Fala_depois_do_aviso_tira_o_aviso_e_zera_a_contagem()
    {
        var monitor = new MonitorGravacao(Padrao);
        Simular(monitor, TimeSpan.Zero, Min(12), _ => Silencio);

        var avisos = Simular(monitor, Min(12), Min(13), _ => Fala);

        Assert.Equal([AvisoGravacao.SilencioTerminou], avisos.Select(a => a.Aviso));
        Assert.Equal(TimeSpan.Zero, monitor.Silencio);
        Assert.Empty(Simular(monitor, Min(13), Min(20), _ => Silencio)); // recomeçou do zero: só 7 min
    }

    [Fact]
    public void Som_do_sistema_tambem_conta_como_reuniao_acontecendo()
    {
        var monitor = new MonitorGravacao(Padrao);

        Assert.Empty(Simular(monitor, TimeSpan.Zero, Min(40), _ => SomDoSistema));
    }

    [Fact]
    public void Clique_isolado_nao_zera_o_silencio()
    {
        var monitor = new MonitorGravacao(Padrao);

        // uma leitura com som a cada 30 s (tecla, porta): menos de 10% da janela
        var avisos = Simular(monitor, TimeSpan.Zero, Min(11), t => t.Ticks % TimeSpan.FromSeconds(30).Ticks == 0 ? Fala : Silencio);

        Assert.Contains(avisos, a => a.Aviso == AvisoGravacao.Silencio);
    }

    [Fact]
    public void Alguns_segundos_de_fala_por_janela_mantem_a_gravacao_sem_aviso()
    {
        var monitor = new MonitorGravacao(Padrao);

        // 5 s de fala a cada 30 s
        var avisos = Simular(monitor, TimeSpan.Zero, Min(40), t => t.TotalSeconds % 30 < 5 ? Fala : Silencio);

        Assert.Empty(avisos);
    }

    [Fact]
    public void Lembra_com_2_h_e_depois_a_cada_hora()
    {
        var monitor = new MonitorGravacao(Padrao);

        var avisos = Simular(monitor, TimeSpan.Zero, TimeSpan.FromHours(4.5), t => t.TotalSeconds % 30 < 5 ? Fala : Silencio);

        Assert.Equal(3, avisos.Count);
        Assert.All(avisos, a => Assert.Equal(AvisoGravacao.Lembrete, a.Aviso));
        Assert.Equal([2, 3, 4], avisos.Select(a => (int)a.Quando.TotalHours));
    }

    [Fact]
    public void Zero_desliga_os_avisos()
    {
        var desligado = ConfigAvisosGravacao.De(new OpcoesAudio { MinutosSilencioAviso = 0, MinutosSilencioParar = 0, HorasLembreteGravacao = 0 });
        var monitor = new MonitorGravacao(desligado);

        Assert.Empty(Simular(monitor, TimeSpan.Zero, TimeSpan.FromHours(3), _ => Silencio));
    }

    [Fact]
    public void Aviso_maior_que_a_parada_vira_a_parada()
    {
        var config = ConfigAvisosGravacao.De(new OpcoesAudio { MinutosSilencioAviso = 60, MinutosSilencioParar = 20 });

        Assert.Equal(Min(20), config.SilencioAviso);
        Assert.Equal(Min(20), config.SilencioParada);
    }

    [Fact]
    public async Task Servico_acompanha_os_niveis_so_durante_a_gravacao()
    {
        var raiz = Directory.CreateTempSubdirectory("nexusmeet-avisos-").FullName;
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var opcoes = new OpcoesNexusMeet { PastaRaiz = raiz, NomeMaquina = "pc-teste" };
            var repo = new RepositorioEmPastas(Options.Create(opcoes), TimeProvider.System, NullLogger<RepositorioEmPastas>.Instance);
            var fila = new FilaProcessamento(
                new ProcessadorReuniao(repo, new TranscritorVazio(), new AlinhadorPorTempo(), [new MarkdownExportador()], new CompressorOpus(),
                    Options.Create(opcoes), TimeProvider.System, NullLogger<ProcessadorReuniao>.Instance),
                Options.Create(opcoes), NullLogger<FilaProcessamento>.Instance);
            var gravador = new GravadorComNiveis();
            var servico = new ServicoGravacao(repo, gravador, fila, opcoes: Options.Create(opcoes));

            Assert.Equal(0, gravador.Assinantes);
            await servico.IniciarAsync("Cliente", "Reunião", consentimento: true, ct);
            Assert.Equal(1, gravador.Assinantes);
            gravador.Emitir(Fala); // não pode lançar na thread de gravação

            await servico.PararAsync(ct);
            Assert.Equal(0, gravador.Assinantes);
            Assert.Equal(TimeSpan.Zero, servico.Duracao);
        }
        finally
        {
            Directory.Delete(raiz, recursive: true);
        }
    }

    private sealed class GravadorComNiveis : IGravador
    {
        private EventHandler<NiveisAudio>? niveis;

        public int Assinantes => niveis?.GetInvocationList().Length ?? 0;

        public event EventHandler<NiveisAudio>? NiveisAlterados
        {
            add => niveis += value;
            remove => niveis -= value;
        }

        public event EventHandler<string>? ParadaAutomatica { add { } remove { } }

        public bool Gravando => false;

        public string? Microfone { get; set; }

        public void Emitir(NiveisAudio n) => niveis?.Invoke(this, n);

        public Task IniciarAsync(string caminhoAudio, CancellationToken ct) => Task.CompletedTask;

        public Task<ResultadoGravacao> PararAsync(CancellationToken ct) =>
            Task.FromResult(new ResultadoGravacao(new InfoAudio("audio.wav", 1000, new string('a', 64)), TimeSpan.FromMinutes(5), SistemaTeveSom: true));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TranscritorVazio : ITranscritor
    {
        public string Modelo => "nenhum";

        public Task<IReadOnlyList<Segmento>> TranscreverAsync(string caminhoAudio, Canal canal, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Segmento>>([]);

        public void LiberarRecursos()
        {
        }
    }
}
