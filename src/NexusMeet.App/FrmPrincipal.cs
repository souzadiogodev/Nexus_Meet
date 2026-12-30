using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Diarizacao;
using NexusMeet.Infrastructure.Gravacao;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.App;

/// <summary>
/// Tela principal (UC01, UC02): nova reunião, gravar/parar e bandeja. A lista fica no <see cref="PainelReunioes"/>
/// e as regras de gravação no <see cref="ServicoGravacao"/>. Eventos do gravador e da fila chegam em outras
/// threads e são repassados à UI com BeginInvoke.
/// </summary>
internal sealed partial class FrmPrincipal : Form
{
    private readonly ServicoGravacao gravacao;
    private readonly IRepositorioReunioes repositorio;
    private readonly IGravador gravador;
    private readonly IGravadorVideo gravadorVideo;
    private readonly FilaProcessamento fila;
    private readonly PainelReunioes painel;
    private readonly RepositorioVozes vozes;
    private readonly PreferenciasLocais preferencias;
    private readonly OpcoesNexusMeet opcoes;
    private readonly ILogger<FrmPrincipal> log;

    private readonly ComboBox cmbCliente = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 260, MaxLength = 60 };
    private readonly TextBox txtTitulo = new() { Width = 360, MaxLength = Core.Models.Reuniao.TamanhoMaximoTitulo, PlaceholderText = "Ex.: Alinhamento do cronograma" };
    private readonly ComboBox cmbMicrofone = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    private readonly CheckBox chkConsentimento = new() { AutoSize = true, Text = "Os participantes foram avisados e concordaram com a gravação" };
    private readonly Button btnGravar = new() { Width = 140, Height = 40, Text = "● Gravar", Enabled = false };
    private readonly Label lblTempo = new() { AutoSize = true, Text = "00:00:00", Font = new Font("Segoe UI", 16f, FontStyle.Bold) };
    private readonly ProgressBar barMic = new() { Width = 200, Height = 12, Maximum = 100 };
    private readonly ProgressBar barSistema = new() { Width = 200, Height = 12, Maximum = 100 };
    private readonly ToolStripStatusLabel lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Recuperando pendências..." };
    private readonly Icon iconeApp = Ui.CriarIcone();
    private readonly NotifyIcon bandeja = new() { Text = Ui.Titulo, Visible = true };
    private readonly System.Windows.Forms.Timer relogio = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer atualizacao = new() { Interval = 30_000 };
    private readonly ToolStripMenuItem menuGravar = new("Gravar");
    private readonly ComboBox cmbJanela = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    private readonly Button btnVideo = new() { AutoSize = true, Height = 30, Text = "▶ Gravar vídeo", Enabled = false };
    private readonly Label lblVideo = new() { AutoSize = true, Margin = new Padding(0, 2, 0, 0), Text = "Liga durante a gravação; fica só nesta máquina." };
    private bool ocupadoVideo;     // evita cliques duplos durante ligar/desligar o vídeo

    // RN27: faixa de aviso (silêncio, gravação longa) e ícone vermelho enquanto grava
    private readonly FlowLayoutPanel pnlAviso = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Visible = false, BackColor = Color.FromArgb(255, 244, 206), Padding = new Padding(12, 6, 12, 6) };
    private readonly Label lblAviso = new() { AutoSize = true, Margin = new Padding(0, 8, 12, 0), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
    private readonly Button btnAvisoParar = new() { AutoSize = true, Height = 30, Text = "■ Parar gravação" };
    private readonly Button btnAvisoOcultar = new() { AutoSize = true, Height = 30, Text = "Continuar gravando" };
    private readonly Icon iconeGravando = Atencao.CriarIconeGravando();

    private Stopwatch cronometro = new();
    private bool ocupado;          // evita cliques duplos durante Iniciar/Parar
    private bool saindo;           // saída confirmada: o próximo Close fecha de verdade
    private bool confirmandoSaida; // evita duas perguntas de saída ao mesmo tempo
    private bool tentouPararAoSair;
    private bool carregandoMicrofones; // repovoar a lista não conta como escolha do usuário

    public FrmPrincipal(ServicoGravacao gravacao, IRepositorioReunioes repositorio, IGravador gravador, IGravadorVideo gravadorVideo, FilaProcessamento fila,
        PainelReunioes painel, RepositorioVozes vozes, PreferenciasLocais preferencias, IOptions<OpcoesNexusMeet> opcoes, ILogger<FrmPrincipal> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.gravacao = gravacao;
        this.repositorio = repositorio;
        this.gravador = gravador;
        this.gravadorVideo = gravadorVideo;
        this.fila = fila;
        this.painel = painel;
        this.vozes = vozes;
        this.preferencias = preferencias;
        this.opcoes = opcoes.Value;
        this.log = log;

        Text = Ui.Titulo;
        Font = new Font("Segoe UI", 10f);
        MinimumSize = new Size(820, 520);
        Size = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = bandeja.Icon = iconeApp;

        MontarLayout();
        AssinarEventos();
    }

    private bool Gravando => gravacao.EmAndamento is not null;

    // ---------- Layout ----------

    private void MontarLayout()
    {
        var formulario = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
        formulario.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        formulario.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        formulario.Controls.Add(Rotulo("Cliente"), 0, 0);
        formulario.Controls.Add(cmbCliente, 1, 0);
        formulario.Controls.Add(Rotulo("Título"), 0, 1);
        formulario.Controls.Add(txtTitulo, 1, 1);
        formulario.Controls.Add(Rotulo("Microfone"), 0, 2);
        formulario.Controls.Add(cmbMicrofone, 1, 2);
        formulario.Controls.Add(chkConsentimento, 1, 3);

        var niveis = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
        niveis.Controls.Add(Rotulo("Você (mic)"), 0, 0);
        niveis.Controls.Add(barMic, 1, 0);
        niveis.Controls.Add(Rotulo("Outros (sistema)"), 0, 1);
        niveis.Controls.Add(barSistema, 1, 1);

        var controles = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        controles.Controls.AddRange([btnGravar, lblTempo, niveis]);
        lblTempo.Margin = new Padding(16, 6, 16, 0);
        formulario.Controls.Add(controles, 1, 6);

        // Fase 4 (RN26): vídeo opcional da janela da chamada
        if (gravacao.VideoDisponivel)
        {
            var video = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            video.Controls.AddRange([cmbJanela, btnVideo]);
            btnVideo.Margin = new Padding(8, 0, 0, 0);
            formulario.Controls.Add(Rotulo("Vídeo"), 0, 4);
            formulario.Controls.Add(video, 1, 4);
            formulario.Controls.Add(lblVideo, 1, 5); // linha própria: ao lado do botão o texto era cortado
        }

        pnlAviso.Controls.AddRange([lblAviso, btnAvisoParar, btnAvisoOcultar]);
        btnAvisoOcultar.Margin = new Padding(8, 3, 0, 0);

        var rodape = new StatusStrip();
        rodape.Items.Add(lblStatus);
        var linkVozes = new ToolStripStatusLabel("Vozes cadastradas") { IsLink = true };
        linkVozes.Click += (_, _) => AbrirVozes();
        rodape.Items.Add(linkVozes);

        Controls.Add(painel);
        Controls.Add(formulario);
        Controls.Add(pnlAviso); // adicionado por último entre os Dock.Top: fica no topo
        Controls.Add(rodape);

        var menuBandeja = new ContextMenuStrip();
        menuBandeja.Items.Add("Abrir", null, (_, _) => Restaurar());
        menuBandeja.Items.Add(menuGravar);
        menuBandeja.Items.Add("Vozes cadastradas...", null, (_, _) => AbrirVozes());
        menuBandeja.Items.Add(new ToolStripSeparator());
        menuBandeja.Items.Add("Sair", null, (_, _) => Sair());
        bandeja.ContextMenuStrip = menuBandeja;
        bandeja.DoubleClick += (_, _) => Restaurar();
        bandeja.BalloonTipClicked += (_, _) => Restaurar(); // "clique aqui para parar"
    }

    private static Label Rotulo(string texto) => new() { Text = texto, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) };

    private void AssinarEventos()
    {
        btnGravar.Click += async (_, _) => await AlternarGravacaoAsync();
        menuGravar.Click += async (_, _) => await AlternarGravacaoAsync();
        relogio.Tick += (_, _) =>
        {
            lblTempo.Text = cronometro.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
            MostrarTempoNoTitulo();
            if (gravacao.GravandoVideo)
            {
                lblVideo.Text = $"● gravando vídeo · trecho atual {Megabytes(gravadorVideo.BytesTrechoAtual)}";
            }
        };
        btnVideo.Click += async (_, _) => await AlternarVideoAsync();
        cmbJanela.DropDown += (_, _) => CarregarJanelas(); // janela aberta depois aparece na hora
        atualizacao.Tick += async (_, _) => await painel.RecarregarAsync(); // reuniões vindas de outra máquina pelo sync
        painel.Atualizada += (_, _) => AtualizarStatus();
        cmbMicrofone.DropDown += (_, _) => CarregarMicrofones(); // fone conectado com o app aberto aparece na hora
        cmbMicrofone.SelectedIndexChanged += (_, _) => AoEscolherMicrofone();
        btnAvisoParar.Click += async (_, _) => await AlternarGravacaoAsync();
        btnAvisoOcultar.Click += (_, _) => pnlAviso.Visible = false;

        gravador.NiveisAlterados += AoMudarNiveis;
        gravador.ParadaAutomatica += AoPararAutomaticamente;
        gravadorVideo.ParadaAutomatica += AoPararVideoAutomaticamente;
        gravacao.Aviso += AoAvisoGravacao;
        fila.ReuniaoAtualizada += AoAtualizarReuniao;
    }

    /// <summary>Remove as assinaturas: o gravador e a fila vivem mais que a janela.</summary>
    private void CancelarEventos()
    {
        gravador.NiveisAlterados -= AoMudarNiveis;
        gravador.ParadaAutomatica -= AoPararAutomaticamente;
        gravadorVideo.ParadaAutomatica -= AoPararVideoAutomaticamente;
        gravacao.Aviso -= AoAvisoGravacao;
        fila.ReuniaoAtualizada -= AoAtualizarReuniao;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (preferencias.Microfone is { } salvo)
        {
            gravador.Microfone = salvo.Length == 0 ? null : salvo; // vazio = "Padrão do Windows" escolhido na tela
        }

        CarregarMicrofones();
        CarregarJanelas();
        try
        {
            // Gravar só depois da recuperação: ela repara reuniões em "Gravando" e não pode tocar na nova
            await fila.Recuperacao;
            await CarregarClientesAsync();
            await painel.RecarregarAsync();
            btnGravar.Enabled = true;
            atualizacao.Start();
            AtualizarStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "carregar", ex.GetType().Name);
            Ui.Avisar(this, "Não foi possível ler a pasta de reuniões. Verifique a PastaRaiz no appsettings.json.", MessageBoxIcon.Error);
        }
    }

    // ---------- Gravação ----------

    private async Task AlternarGravacaoAsync()
    {
        if (ocupado || !btnGravar.Enabled)
        {
            return;
        }

        ocupado = true;
        btnGravar.Enabled = false;
        try
        {
            if (Gravando)
            {
                await PararAsync();
            }
            else
            {
                await IniciarAsync();
            }
        }
        finally
        {
            ocupado = false;
            btnGravar.Enabled = true;
            AtualizarStatus();
        }
    }

    private async Task IniciarAsync()
    {
        if (cmbCliente.Text.Trim().Length == 0)
        {
            Ui.Avisar(this, "Informe o cliente.", MessageBoxIcon.Information);
            cmbCliente.Focus();
            return;
        }

        try
        {
            var reuniao = await gravacao.IniciarAsync(cmbCliente.Text.Trim(), txtTitulo.Text, chkConsentimento.Checked, CancellationToken.None);
            painel.IdGravando = reuniao.Id;
        }
        catch (RegraNegocioException ex)
        {
            Ui.Avisar(this, ex.Message, MessageBoxIcon.Information); // RN01–RN03: mensagem feita para o usuário
            return;
        }
        catch (MicrofoneNaoEncontradoException ex)
        {
            Ui.Avisar(this, ex.Message, MessageBoxIcon.Information);
            CarregarMicrofones();
            cmbMicrofone.Focus();
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, "iniciar gravação", ex.GetType().Name);
            Ui.Avisar(this, "Não foi possível iniciar a gravação. Verifique o microfone e tente de novo.", MessageBoxIcon.Error);
            return;
        }

        cronometro = Stopwatch.StartNew();
        relogio.Start();
        MostrarGravando(true);
        await painel.RecarregarAsync();
    }

    private async Task PararAsync()
    {
        relogio.Stop();
        try
        {
            if (await gravacao.PararAsync(CancellationToken.None) == ResultadoParada.DescartadaCurta)
            {
                Notificar("Gravação descartada", "Gravações com menos de 10 segundos não são salvas.");
            }
            else
            {
                Notificar("Gravação salva", "A transcrição começa em segundo plano.");
                txtTitulo.Clear();
                chkConsentimento.Checked = false;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A reunião fica em "Gravando" e é reparada na próxima abertura (RN17); o áudio não se perde
            LogFalha(log, "parar gravação", ex.GetType().Name);
            Ui.Avisar(this, "A gravação foi interrompida com erro. O áudio será recuperado ao abrir o app novamente.", MessageBoxIcon.Warning);
        }
        finally
        {
            painel.IdGravando = null;
            MostrarGravando(false);
        }

        await CarregarClientesAsync();
        await painel.RecarregarAsync();
    }

    private void MostrarGravando(bool sim)
    {
        cmbCliente.Enabled = txtTitulo.Enabled = chkConsentimento.Enabled = cmbMicrofone.Enabled = !sim;
        btnGravar.Text = sim ? "■ Parar" : "● Gravar";
        menuGravar.Text = sim ? "Parar gravação" : "Gravar";
        // RN27: dá para ver que está gravando mesmo com a janela escondida (ícone vermelho, título, dica da bandeja)
        bandeja.Icon = Icon = sim ? iconeGravando : iconeApp;
        MostrarTempoNoTitulo();
        MostrarVideo();
        if (!sim)
        {
            barMic.Value = barSistema.Value = 0;
            pnlAviso.Visible = false;
        }
    }

    /// <summary>"● Gravando 01:23:45 · Cliente – Título" no título da janela (barra de tarefas) e na dica da bandeja.</summary>
    private void MostrarTempoNoTitulo()
    {
        if (gravacao.EmAndamento is not { } reuniao)
        {
            Text = Ui.Titulo;
            bandeja.Text = Ui.Titulo;
            return;
        }

        var tempo = gravacao.Duracao.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        var texto = $"● Gravando {tempo} · {reuniao.Cliente} – {reuniao.Titulo}";
        if (Text != texto + " — " + Ui.Titulo)
        {
            Text = texto + " — " + Ui.Titulo;
            bandeja.Text = texto.Length <= 127 ? texto : texto[..126] + "…"; // limite do Windows para a dica
        }
    }

    private string NomeReuniaoAtual() => gravacao.EmAndamento is { } r ? $"{r.Cliente} – {r.Titulo}" : "";

    private static string Duracao(TimeSpan tempo) => tempo.TotalHours >= 1
        ? $"{(int)tempo.TotalHours} h {tempo.Minutes:00} min"
        : $"{Math.Max(1, (int)tempo.TotalMinutes)} min";

    private void MostrarAviso(string texto)
    {
        lblAviso.Text = texto;
        pnlAviso.Visible = true;
        Atencao.Piscar(this);
    }

    /// <summary>RN27: silêncio prolongado, parada por silêncio e lembrete de gravação longa.</summary>
    private void AoAvisoGravacao(object? sender, AvisoGravacaoEventArgs e) => NaUiAssincrono(async () =>
    {
        if (!Gravando)
        {
            return;
        }

        switch (e.Tipo)
        {
            case AvisoGravacao.Silencio:
                MostrarAviso($"Ninguém fala há {Duracao(e.Silencio)}. A reunião acabou?");
                Notificar($"Silêncio há {Duracao(e.Silencio)}", $"{NomeReuniaoAtual()} continua gravando. Se a reunião acabou, clique aqui para parar.");
                break;
            case AvisoGravacao.SilencioTerminou:
                pnlAviso.Visible = false;
                break;
            case AvisoGravacao.Lembrete:
                MostrarAviso($"Gravando há {Duracao(e.Duracao)}. A reunião ainda está acontecendo?");
                Notificar($"Gravando há {Duracao(e.Duracao)}", $"{NomeReuniaoAtual()}. Se a reunião acabou, clique aqui para parar.");
                break;
            case AvisoGravacao.PararPorSilencio when !ocupado:
                var nome = NomeReuniaoAtual();
                await AlternarGravacaoAsync();
                Notificar("Gravação parada por silêncio", $"{nome}: {Duracao(e.Silencio)} sem som. O áudio foi salvo e vai ser transcrito.");
                break;
        }
    });

    private void AoMudarNiveis(object? sender, NiveisAudio n) => Ui.NaUi(this, () =>
    {
        barMic.Value = Percentual(n.Microfone);
        barSistema.Value = Percentual(n.Sistema);
    });

    private void AoPararAutomaticamente(object? sender, string motivo) => NaUiAssincrono(async () =>
    {
        Notificar("Gravação encerrada automaticamente", motivo);
        if (Gravando && !ocupado)
        {
            await AlternarGravacaoAsync();
        }
    });

    // ---------- Vídeo (Fase 4, RN26) ----------

    /// <summary>Liga ou desliga o vídeo. Nada aqui interrompe o áudio: o pior caso é ficar sem vídeo.</summary>
    private async Task AlternarVideoAsync()
    {
        if (ocupadoVideo || ocupado || !Gravando)
        {
            return;
        }

        ocupadoVideo = true;
        btnVideo.Enabled = false;
        try
        {
            if (gravacao.GravandoVideo)
            {
                var trechos = await gravacao.PararVideoAsync(CancellationToken.None);
                lblVideo.Text = $"Vídeo salvo: {trechos.Count} trecho(s), {Megabytes(trechos.Sum(t => t.Bytes))}. Pode ligar de novo.";
            }
            else if (cmbJanela.SelectedItem is not JanelaCaptura janela)
            {
                Ui.Avisar(this, "Escolha a janela da chamada (Teams, Meet, Zoom...).", MessageBoxIcon.Information);
                cmbJanela.Focus();
            }
            else
            {
                await gravacao.IniciarVideoAsync(janela, CancellationToken.None);
            }
        }
        catch (RegraNegocioException ex)
        {
            Ui.Avisar(this, ex.Message, MessageBoxIcon.Information);
        }
        catch (InvalidOperationException ex)
        {
            LogFalha(log, "ligar o vídeo", ex.GetType().Name);
            Ui.Avisar(this, ex.Message + " O áudio continua gravando.", MessageBoxIcon.Information); // mensagens do gravador são para o usuário
            CarregarJanelas();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, "gravar vídeo", ex.GetType().Name);
            Ui.Avisar(this, "Não foi possível gravar o vídeo. O áudio continua gravando.", MessageBoxIcon.Warning);
        }
        finally
        {
            ocupadoVideo = false;
            MostrarVideo();
        }
    }

    private void MostrarVideo()
    {
        var gravandoVideo = gravacao.GravandoVideo;
        btnVideo.Enabled = Gravando && !ocupadoVideo;
        btnVideo.Text = gravandoVideo ? "■ Parar vídeo" : "▶ Gravar vídeo";
        cmbJanela.Enabled = !gravandoVideo;
        if (!Gravando)
        {
            lblVideo.Text = "Liga durante a gravação; fica só nesta máquina.";
        }
    }

    private void AoPararVideoAutomaticamente(object? sender, string motivo) => NaUiAssincrono(async () =>
    {
        if (gravacao.GravandoVideo)
        {
            await gravacao.PararVideoAsync(CancellationToken.None); // registra os trechos que já foram gravados
        }

        Notificar("Vídeo parado", motivo);
        lblVideo.Text = motivo;
        MostrarVideo();
    });

    private void CarregarJanelas()
    {
        if (!gravacao.VideoDisponivel)
        {
            return;
        }

        var anterior = cmbJanela.SelectedItem as JanelaCaptura;
        var janelas = gravacao.ListarJanelas();
        cmbJanela.Items.Clear();
        cmbJanela.Items.AddRange([.. janelas]);
        cmbJanela.SelectedItem = janelas.FirstOrDefault(j => j.Handle == anterior?.Handle);
    }

    private static string Megabytes(long bytes) => (bytes / 1024.0 / 1024.0).ToString("N1", CultureInfo.CurrentCulture) + " MB";

    // ---------- Microfone ----------

    /// <summary>Uma linha da lista: Nome null = padrão do Windows.</summary>
    private sealed record OpcaoMicrofone(string? Nome, string Texto)
    {
        public override string ToString() => Texto;
    }

    private void CarregarMicrofones()
    {
        carregandoMicrofones = true;
        try
        {
            var nomes = DispositivosAudio.ListarMicrofones();
            var padrao = DispositivosAudio.NomeMicrofonePadrao();
            var lista = new List<OpcaoMicrofone> { new(null, padrao is null ? "Padrão do Windows" : $"Padrão do Windows ({padrao})") };
            lista.AddRange(nomes.Select(n => new OpcaoMicrofone(n, n)));

            var selecionada = lista[0];
            if (gravador.Microfone is { } escolhido)
            {
                var nome = DispositivosAudio.Escolher(nomes, escolhido);
                selecionada = nome is null ? new OpcaoMicrofone(escolhido, $"{escolhido} (não conectado)") : lista.First(o => o.Nome == nome);
                if (nome is null)
                {
                    lista.Add(selecionada);
                }
            }

            cmbMicrofone.Items.Clear();
            cmbMicrofone.Items.AddRange([.. lista]);
            cmbMicrofone.SelectedItem = selecionada;
        }
        finally
        {
            carregandoMicrofones = false;
        }
    }

    private void AoEscolherMicrofone()
    {
        if (carregandoMicrofones || cmbMicrofone.SelectedItem is not OpcaoMicrofone opcao)
        {
            return;
        }

        gravador.Microfone = opcao.Nome;
        try
        {
            preferencias.SalvarMicrofone(opcao.Nome); // lembra a escolha nesta máquina
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "salvar a escolha do microfone", ex.GetType().Name); // vale até fechar o app
        }
    }

    private static int Percentual(float pico) => (int)Math.Clamp(Math.Sqrt(Math.Clamp(pico, 0f, 1f)) * 100, 0, 100);

    // ---------- Fila e status ----------

    private void AoAtualizarReuniao(object? sender, ReuniaoAtualizada e) => NaUiAssincrono(async () =>
    {
        if (e.Resultado == ResultadoProcessamento.Pronto)
        {
            Notificar("Transcrição pronta", "Clique duas vezes na reunião para abrir.");
        }
        else if (e.Resultado == ResultadoProcessamento.Erro)
        {
            Notificar("Transcrição falhou", "Veja o status na lista; é possível reprocessar.");
        }

        await painel.RecarregarAsync();
    });

    private async Task CarregarClientesAsync()
    {
        var atual = cmbCliente.Text;
        var nomes = opcoes.Clientes.Concat(await repositorio.ListarClientesAsync(CancellationToken.None))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        cmbCliente.Items.Clear();
        cmbCliente.Items.AddRange(nomes);
        cmbCliente.Text = atual;
    }

    private void AtualizarStatus()
    {
        lblStatus.Text = (Gravando ? "Gravando. " : "")
            + (fila.Ocupada ? "Transcrevendo em segundo plano. " : "")
            + $"{painel.NaFila} na fila. Pasta: {opcoes.PastaRaiz}";
    }

    private void AbrirVozes()
    {
        Restaurar();
        using var tela = new FrmVozes(vozes);
        tela.ShowDialog(this);
    }

    // ---------- Janela e bandeja ----------

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized && Visible)
        {
            Hide(); // continua gravando/transcrevendo na bandeja
            if (Gravando)
            {
                Notificar("A gravação continua", $"{NomeReuniaoAtual()} segue gravando em segundo plano (ícone vermelho perto do relógio).");
            }
        }
    }

    /// <summary>
    /// RN27: o X fecha o app de verdade. Com gravação em andamento, pergunta antes e, ao fechar, para e salva.
    /// Com transcrição na fila, oferece deixar rodando em segundo plano (ela só roda com o app aberto).
    /// Desligamento do Windows não pergunta: para e salva a gravação.
    /// </summary>
    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        // None = WM_CLOSE vindo de outro programa (ex.: "fechar janela" de um utilitário): pergunta igual ao X
        if (!saindo && e.CloseReason is CloseReason.UserClosing or CloseReason.None)
        {
            e.Cancel = true;
            await ConfirmarSaidaAsync();
            return;
        }

        saindo = true;
        if ((Gravando || ocupado) && !tentouPararAoSair)
        {
            tentouPararAoSair = true; // se parar falhar, fecha mesmo assim: o WAV é reparado na próxima abertura (RN17)
            // Finaliza o WAV antes de sair (RN07); depois fecha de verdade
            e.Cancel = true;
            await PararParaSairAsync();
            Close();
        }
    }

    private async void Sair() => await ConfirmarSaidaAsync();

    private async Task ConfirmarSaidaAsync()
    {
        if (confirmandoSaida)
        {
            return;
        }

        confirmandoSaida = true;
        try
        {
            Restaurar();
            if (Gravando)
            {
                var escolha = PerguntarGravacao();
                if (escolha == EscolhaSaida.Cancelar)
                {
                    return;
                }

                await PararParaSairAsync();
                if (escolha == EscolhaSaida.SegundoPlano)
                {
                    EsconderTranscrevendo();
                    return;
                }
            }
            else if (await AguardandoTranscricaoAsync() is var aguardando && (fila.Ocupada || aguardando > 0))
            {
                var escolha = PerguntarTranscricao(fila.Ocupada, aguardando);
                if (escolha == EscolhaSaida.Cancelar)
                {
                    return;
                }

                if (escolha == EscolhaSaida.SegundoPlano)
                {
                    EsconderTranscrevendo();
                    return;
                }
            }

            saindo = true;
            Close();
        }
        finally
        {
            confirmandoSaida = false;
        }
    }

    private enum EscolhaSaida
    {
        Cancelar,
        SegundoPlano,
        Fechar,
    }

    private EscolhaSaida PerguntarGravacao()
    {
        var segundoPlano = new TaskDialogButton("Parar e transcrever em segundo plano");
        var fechar = new TaskDialogButton("Parar e fechar o Nexus Meet");
        var continuar = new TaskDialogButton("Continuar gravando");
        var pagina = new TaskDialogPage
        {
            Caption = Ui.Titulo,
            Heading = "Há uma reunião sendo gravada",
            Text = $"{NomeReuniaoAtual()}\nGravando há {Duracao(gravacao.Duracao)}.\n\nAo parar, o áudio é salvo.",
            Footnote = "A transcrição só roda com o Nexus Meet aberto. Se fechar, ela começa na próxima vez que você abrir o app.",
            Icon = TaskDialogIcon.Warning,
            Buttons = { segundoPlano, fechar, continuar },
            DefaultButton = segundoPlano,
            AllowCancel = true, // Esc = continuar gravando
        };

        var resposta = TaskDialog.ShowDialog(this, pagina);
        return resposta == segundoPlano ? EscolhaSaida.SegundoPlano
            : resposta == fechar ? EscolhaSaida.Fechar
            : EscolhaSaida.Cancelar;
    }

    /// <summary>Reuniões esperando transcrição, lidas do disco (a lista da tela pode estar atrasada).</summary>
    private async Task<int> AguardandoTranscricaoAsync()
    {
        try
        {
            return await fila.ContarPendentesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "contar a fila", ex.GetType().Name);
            return painel.NaFila;
        }
    }

    private EscolhaSaida PerguntarTranscricao(bool transcrevendo, int aguardando)
    {
        var situacao = (transcrevendo, aguardando) switch
        {
            (true, 0) => "Uma reunião está sendo transcrita agora.",
            (true, 1) => "Uma reunião está sendo transcrita agora e outra está esperando.",
            (true, _) => $"Uma reunião está sendo transcrita agora e outras {aguardando} estão esperando.",
            (false, 1) => "Uma reunião está esperando para ser transcrita.",
            _ => $"{aguardando} reuniões estão esperando para ser transcritas.",
        };
        var consequencia = transcrevendo
            ? "Se fechar agora, a que está sendo transcrita recomeça do zero na próxima vez que você abrir o app."
            : "Se fechar agora, elas são transcritas na próxima vez que você abrir o app.";
        var segundoPlano = new TaskDialogButton("Continuar em segundo plano");
        var fechar = new TaskDialogButton("Fechar mesmo assim");
        var pagina = new TaskDialogPage
        {
            Caption = Ui.Titulo,
            Heading = "Ainda há transcrição para fazer",
            Text = $"{situacao}\n\nA transcrição só roda com o Nexus Meet aberto. {consequencia}",
            Icon = TaskDialogIcon.Information,
            Buttons = { segundoPlano, fechar, TaskDialogButton.Cancel },
            DefaultButton = segundoPlano,
            AllowCancel = true,
        };

        var resposta = TaskDialog.ShowDialog(this, pagina);
        return resposta == segundoPlano ? EscolhaSaida.SegundoPlano
            : resposta == fechar ? EscolhaSaida.Fechar
            : EscolhaSaida.Cancelar;
    }

    private void EsconderTranscrevendo()
    {
        Hide();
        Notificar("Transcrevendo em segundo plano", "O Nexus Meet continua perto do relógio. Para sair, use o menu do ícone.");
    }

    /// <summary>Para e salva a gravação; se um Parar já estiver em curso, espera ele terminar.</summary>
    private async Task PararParaSairAsync()
    {
        while (ocupado)
        {
            await Task.Delay(100);
        }

        if (Gravando)
        {
            await AlternarGravacaoAsync();
        }
    }

    private void Restaurar()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void Notificar(string titulo, string texto) => bandeja.ShowBalloonTip(4000, titulo, texto, ToolTipIcon.Info);

    /// <summary>Versão assíncrona do NaUi: nome próprio para não cair na sobrecarga errada (recursão infinita).</summary>
    private void NaUiAssincrono(Func<Task> acao) => Ui.NaUi(this, async () =>
    {
        try
        {
            await acao();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, "atualizar a tela", ex.GetType().Name);
        }
    });

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelarEventos();
            relogio.Dispose();
            atualizacao.Dispose();
            bandeja.Visible = false;
            bandeja.Dispose();
            iconeGravando.Dispose();
            iconeApp.Dispose();
        }

        base.Dispose(disposing);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao {Acao} ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string acao, string tipo);
}
