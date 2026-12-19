using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Alinhamento;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Exportacao;
using NexusMeet.Infrastructure.Gravacao;
using NexusMeet.Infrastructure.Persistencia;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.Tests.Infrastructure;

/// <summary>Fase 4 (RN26): regras do vídeo e a integração com a gravação de áudio, sem capturar nada de verdade.</summary>
public sealed class VideoTests : IDisposable
{
    private readonly string raiz = Directory.CreateTempSubdirectory("nexusmeet-video-").FullName;
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;
    private readonly OpcoesNexusMeet opcoes;
    private readonly RepositorioEmPastas repo;
    private readonly ArquivosVideo arquivos;

    public VideoTests()
    {
        opcoes = new OpcoesNexusMeet
        {
            PastaRaiz = Path.Combine(raiz, "sincronizada"),
            NomeMaquina = "pc-teste",
            Video = { MinimoEspacoLivreMb = 0, ApagarAposDias = 30, LimiteGb = 0 },
        };
        repo = new RepositorioEmPastas(Options.Create(opcoes), TimeProvider.System, NullLogger<RepositorioEmPastas>.Instance);
        arquivos = NovosArquivos(opcoes);
    }

    public void Dispose() => Directory.Delete(raiz, recursive: true);

    private ArquivosVideo NovosArquivos(OpcoesNexusMeet o) =>
        new(Options.Create(o), TimeProvider.System, NullLogger<ArquivosVideo>.Instance, Path.Combine(raiz, "local", "videos"));

    // ---------- Regras puras ----------

    [Fact]
    public void Proximo_arquivo_continua_a_numeracao()
    {
        Assert.Equal("video-001.mp4", RegrasVideo.ProximoArquivo([]));
        Assert.Equal("video-008.mp4", RegrasVideo.ProximoArquivo([@"C:\x\video-001.mp4", "video-007.mp4", "trechos.json", "video-abc.mp4"]));
    }

    [Theory]
    [InlineData(1483, 762, 720, 1400, 720)] // medido no notebook (Fase 4)
    [InlineData(640, 360, 720, 640, 360)]   // menor que o limite: não aumenta
    [InlineData(1001, 501, 720, 1000, 500)] // ímpar vira par (H.264)
    [InlineData(1920, 1080, 720, 1280, 720)]
    public void Tamanho_de_saida_mantem_proporcao_e_fica_par(int w, int h, int max, int esperadoW, int esperadoH) =>
        Assert.Equal((esperadoW, esperadoH), RegrasVideo.TamanhoSaida(w, h, max));

    [Fact]
    public void Config_fora_da_faixa_vira_o_limite()
    {
        var config = ConfigCaptura.De(new OpcoesVideo { Fps = 0, AlturaMaxima = 5000, Kbps = 50 });

        Assert.Equal(new ConfigCaptura(1, 1080, 100), config);
    }

    [Fact]
    public void Retencao_apaga_velhas_e_depois_as_mais_antigas_ate_caber_sem_tocar_na_em_uso()
    {
        var agora = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        var pastas = new List<PastaVideo>
        {
            new(@"C:\v\a\velha", agora.AddDays(-40), 100),
            new(@"C:\v\a\antiga", agora.AddDays(-10), 300),
            new(@"C:\v\a\media", agora.AddDays(-5), 300),
            new(@"C:\v\a\nova", agora.AddDays(-1), 300),
        };

        var soDias = RegrasVideo.PlanejarRetencao(pastas, agora, dias: 30, limiteBytes: 0, emUso: null);
        Assert.Equal([@"C:\v\a\velha"], soDias);

        // 1000 no total; limite 650: sai a velha (por dias) e a antiga (por espaço) → sobra 600
        var comLimite = RegrasVideo.PlanejarRetencao(pastas, agora, dias: 30, limiteBytes: 650, emUso: null);
        Assert.Equal([@"C:\v\a\velha", @"C:\v\a\antiga"], comLimite);

        // A pasta gravando agora nunca sai, mesmo sendo a mais antiga
        var emUso = RegrasVideo.PlanejarRetencao(pastas, agora, dias: 0, limiteBytes: 650, emUso: @"C:\v\a\velha");
        Assert.Equal([@"C:\v\a\antiga", @"C:\v\a\media"], emUso);
    }

    // ---------- Pasta local e índice ----------

    [Fact]
    public void Pasta_de_video_dentro_da_PastaRaiz_e_recusada()
    {
        var o = new OpcoesNexusMeet { PastaRaiz = Path.Combine(raiz, "sincronizada"), Video = { Pasta = Path.Combine(raiz, "sincronizada", "videos") } };

        var recusada = NovosArquivos(o);

        Assert.Equal(Path.Combine(raiz, "local", "videos"), recusada.Raiz);
        Assert.False(recusada.Raiz.StartsWith(o.PastaRaiz, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Indice_acumula_trechos_e_corrompido_vale_vazio()
    {
        var r = await repo.CriarAsync("Construtora Alfa", "Reunião com vídeo", true, ct);
        await arquivos.RegistrarAsync(r, [new TrechoVideo("video-001.mp4", TimeSpan.Zero, TimeSpan.FromSeconds(15), 1000)], ct);
        await arquivos.RegistrarAsync(r, [new TrechoVideo("video-002.mp4", TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(45), 2000)], ct);

        var lidos = await arquivos.ListarAsync(r, ct);
        Assert.Equal(["video-001.mp4", "video-002.mp4"], lidos.Select(t => t.Arquivo));
        Assert.Equal(TimeSpan.FromSeconds(30), lidos[1].Inicio);

        // O vídeo não vai para a pasta sincronizada nem para o meta.json
        Assert.False(arquivos.PastaDa(r).StartsWith(opcoes.PastaRaiz, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(".mp4", await File.ReadAllTextAsync(Path.Combine(repo.ObterPasta(r), "meta.json"), ct), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateFiles(repo.ObterPasta(r), "*.mp4"));

        await File.WriteAllTextAsync(Path.Combine(arquivos.PastaDa(r), ArquivosVideo.NomeIndice), "{ quebrado", ct);
        Assert.Empty(await arquivos.ListarAsync(r, ct));
    }

    [Fact]
    public async Task Retencao_apaga_pasta_velha_do_disco()
    {
        var velha = await repo.CriarAsync("Construtora Alfa", "Reunião velha", true, ct);
        var nova = await repo.CriarAsync("Construtora Alfa", "Reunião nova", true, ct);
        foreach (var r in new[] { velha, nova })
        {
            Directory.CreateDirectory(arquivos.PastaDa(r));
            await File.WriteAllBytesAsync(Path.Combine(arquivos.PastaDa(r), "video-001.mp4"), new byte[10], ct);
        }

        Directory.SetCreationTimeUtc(arquivos.PastaDa(velha), DateTime.UtcNow.AddDays(-31));

        Assert.Equal(1, arquivos.AplicarRetencao());
        Assert.False(arquivos.TemVideos(velha));
        Assert.True(arquivos.TemVideos(nova));
    }

    // ---------- Integração com a gravação de áudio ----------

    [Fact]
    public async Task Video_so_liga_durante_a_gravacao()
    {
        var gravacao = Gravacao(new GravadorVideoFalso());

        await Assert.ThrowsAsync<RegraNegocioException>(() => gravacao.IniciarVideoAsync(Janela, ct));
    }

    [Fact]
    public async Task Parar_o_audio_para_o_video_e_registra_os_trechos()
    {
        var video = new GravadorVideoFalso();
        var gravacao = Gravacao(video);
        var r = await gravacao.IniciarAsync("Construtora Alfa", "Com vídeo", true, ct);
        await gravacao.IniciarVideoAsync(Janela, ct);
        Assert.Equal(arquivos.PastaDa(r), arquivos.PastaEmUso);

        Assert.Equal(ResultadoParada.Salva, await gravacao.PararAsync(ct));

        Assert.False(video.Gravando);
        Assert.Null(arquivos.PastaEmUso);
        Assert.Single(await arquivos.ListarAsync(r, ct));
    }

    [Fact]
    public async Task Falha_do_video_nao_impede_salvar_o_audio()
    {
        var gravacao = Gravacao(new GravadorVideoFalso(falharAoParar: true));
        var r = await gravacao.IniciarAsync("Construtora Alfa", "Vídeo quebra", true, ct);
        await gravacao.IniciarVideoAsync(Janela, ct);

        Assert.Equal(ResultadoParada.Salva, await gravacao.PararAsync(ct));

        Assert.Equal(StatusReuniao.Gravado, (await repo.ObterAsync(r.Cliente, r.Id, ct))!.Status);
        Assert.Null(arquivos.PastaEmUso);
    }

    [Fact]
    public async Task Falha_ao_ligar_o_video_mantem_o_audio_gravando()
    {
        var gravacao = Gravacao(new GravadorVideoFalso(falharAoIniciar: true));
        await gravacao.IniciarAsync("Construtora Alfa", "Janela fechou", true, ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => gravacao.IniciarVideoAsync(Janela, ct));

        Assert.NotNull(gravacao.EmAndamento);
        Assert.Null(arquivos.PastaEmUso);
        Assert.Equal(ResultadoParada.Salva, await gravacao.PararAsync(ct));
    }

    [Fact]
    public async Task Gravacao_curta_descarta_o_video_junto_RN08()
    {
        var gravacao = Gravacao(new GravadorVideoFalso(), duracaoAudio: TimeSpan.FromSeconds(5));
        var r = await gravacao.IniciarAsync("Construtora Alfa", "Curta", true, ct);
        await gravacao.IniciarVideoAsync(Janela, ct);

        Assert.Equal(ResultadoParada.DescartadaCurta, await gravacao.PararAsync(ct));

        Assert.False(Directory.Exists(arquivos.PastaDa(r)));
    }

    [Fact]
    public async Task Excluir_reuniao_apaga_os_videos_RN22()
    {
        var gravacao = Gravacao(new GravadorVideoFalso());
        var r = await gravacao.IniciarAsync("Construtora Alfa", "Para excluir", true, ct);
        await gravacao.IniciarVideoAsync(Janela, ct);
        await gravacao.PararAsync(ct);
        Assert.True(arquivos.TemVideos(r));

        var acoes = new AcoesReuniao(repo, Fila(), arquivos);
        await acoes.ExcluirAsync((await repo.ObterAsync(r.Cliente, r.Id, ct))!, ct);

        Assert.False(Directory.Exists(arquivos.PastaDa(r)));
    }

    [Fact]
    public void Sem_suporte_ou_desligado_o_video_nao_aparece()
    {
        Assert.False(Gravacao(new GravadorVideoFalso(suportado: false)).VideoDisponivel);
        Assert.False(new ServicoGravacao(repo, new GravadorFalso(TimeSpan.FromMinutes(1)), Fila()).VideoDisponivel);

        var desligado = new OpcoesNexusMeet { PastaRaiz = opcoes.PastaRaiz, Video = { Ativo = false } };
        Assert.False(new ServicoGravacao(repo, new GravadorFalso(TimeSpan.FromMinutes(1)), Fila(), new GravadorVideoFalso(), NovosArquivos(desligado)).VideoDisponivel);
    }

    private static readonly JanelaCaptura Janela = new(42, "Reunião - Teams", "ms-teams");

    private ServicoGravacao Gravacao(GravadorVideoFalso video, TimeSpan? duracaoAudio = null) =>
        new(repo, new GravadorFalso(duracaoAudio ?? TimeSpan.FromMinutes(5)), Fila(), video, arquivos);

    private FilaProcessamento Fila() => new(
        new ProcessadorReuniao(repo, new TranscritorVazio(), new AlinhadorPorTempo(), [new MarkdownExportador()], new CompressorOpus(),
            Options.Create(opcoes), TimeProvider.System, NullLogger<ProcessadorReuniao>.Instance),
        Options.Create(opcoes), NullLogger<FilaProcessamento>.Instance);

    private sealed class TranscritorVazio : ITranscritor
    {
        public string Modelo => "nenhum";

        public Task<IReadOnlyList<Segmento>> TranscreverAsync(string caminhoAudio, Canal canal, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Segmento>>([]);

        public void LiberarRecursos()
        {
        }
    }

    private sealed class GravadorFalso(TimeSpan duracao) : IGravador
    {
        public event EventHandler<NiveisAudio>? NiveisAlterados { add { } remove { } }

        public event EventHandler<string>? ParadaAutomatica { add { } remove { } }

        public bool Gravando => false;

        public string? Microfone { get; set; }

        public Task IniciarAsync(string caminhoAudio, CancellationToken ct) => Task.CompletedTask;

        public Task<ResultadoGravacao> PararAsync(CancellationToken ct) =>
            Task.FromResult(new ResultadoGravacao(new InfoAudio("audio.wav", 1000, new string('a', 64)), duracao, SistemaTeveSom: true));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Escreve um .mp4 de mentira na pasta, como o gravador de verdade faria.</summary>
    private sealed class GravadorVideoFalso(bool suportado = true, bool falharAoIniciar = false, bool falharAoParar = false) : IGravadorVideo
    {
        private string? pasta;
        private TimeSpan inicio;

        public bool Suportado => suportado;

        public bool Gravando => pasta is not null;

        public long BytesTrechoAtual => Gravando ? 10 : 0;

        public event EventHandler<string>? ParadaAutomatica { add { } remove { } }

        public IReadOnlyList<JanelaCaptura> ListarJanelas() => [Janela];

        public async Task IniciarAsync(JanelaCaptura janela, string pasta, TimeSpan inicioNoAudio, CancellationToken ct)
        {
            if (falharAoIniciar)
            {
                throw new InvalidOperationException("A janela escolhida não está mais aberta.");
            }

            await File.WriteAllBytesAsync(Path.Combine(pasta, "video-001.mp4"), new byte[10], ct);
            this.pasta = pasta;
            inicio = inicioNoAudio;
        }

        public Task<IReadOnlyList<TrechoVideo>> PararAsync(CancellationToken ct)
        {
            pasta = null;
            return falharAoParar
                ? throw new IOException("encoder travou")
                : Task.FromResult<IReadOnlyList<TrechoVideo>>([new TrechoVideo("video-001.mp4", inicio, inicio + TimeSpan.FromSeconds(5), 10)]);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
