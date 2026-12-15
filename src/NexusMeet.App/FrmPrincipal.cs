using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Ata;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Diarizacao;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.App;

/// <summary>
/// Tela principal (UC01, UC02, UC04, UC05): nova reunião, gravar/parar, lista e bandeja.
/// Eventos do gravador e da fila chegam em outras threads e são repassados à UI com BeginInvoke.
/// </summary>
internal sealed partial class FrmPrincipal : Form
{
    private const string NomeAudio = "audio.wav";
    private static readonly TimeSpan DuracaoMinima = TimeSpan.FromSeconds(10); // RN08

    private readonly IRepositorioReunioes repositorio;
    private readonly IGravador gravador;
    private readonly FilaProcessamento fila;
    private readonly EditorFalantes editorFalantes;
    private readonly ILeitorTranscricao leitor;
    private readonly RepositorioVozes vozes;
    private readonly ServicoAta ata;
    private readonly CadastroVozes? cadastroVozes;
    private readonly OpcoesNexusMeet opcoes;
    private readonly ILogger<FrmPrincipal> log;

    private readonly ComboBox cmbCliente = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 260, MaxLength = 60 };
    private readonly TextBox txtTitulo = new() { Width = 360, MaxLength = Reuniao.TamanhoMaximoTitulo, PlaceholderText = "Ex.: Alinhamento do cronograma" };
    private readonly CheckBox chkConsentimento = new() { AutoSize = true, Text = "Os participantes foram avisados e concordaram com a gravação" };
    private readonly Button btnGravar = new() { Width = 140, Height = 40, Text = "● Gravar", Enabled = false };
    private readonly Label lblTempo = new() { AutoSize = true, Text = "00:00:00", Font = new Font("Segoe UI", 16f, FontStyle.Bold) };
    private readonly ProgressBar barMic = new() { Width = 200, Height = 12, Maximum = 100 };
    private readonly ProgressBar barSistema = new() { Width = 200, Height = 12, Maximum = 100 };
    private readonly ListView lista = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly ToolStripStatusLabel lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Recuperando pendências..." };
    private readonly NotifyIcon bandeja = new() { Text = "Nexus Meet", Icon = SystemIcons.Application, Visible = true };
    private readonly System.Windows.Forms.Timer relogio = new() { Interval = 500 };
    private readonly System.Windows.Forms.Timer atualizacao = new() { Interval = 30_000 };
    private readonly ToolStripMenuItem menuGravar = new("Gravar");

    private Reuniao? gravando;
    private Stopwatch cronometro = new();
    private bool ocupado;          // evita cliques duplos durante Iniciar/Parar
    private bool saindo;
    private bool recarregando;

    public FrmPrincipal(IRepositorioReunioes repositorio, IGravador gravador, FilaProcessamento fila, EditorFalantes editorFalantes, ILeitorTranscricao leitor,
        RepositorioVozes vozes, CadastroVozes cadastroVozes, ServicoAta ata,
        IOptions<OpcoesNexusMeet> opcoes, ILogger<FrmPrincipal> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.repositorio = repositorio;
        this.gravador = gravador;
        this.fila = fila;
        this.editorFalantes = editorFalantes;
        this.leitor = leitor;
        this.vozes = vozes;
        this.ata = ata;
        var d = opcoes.Value.Diarizacao;
        this.cadastroVozes = d.Ativa && SherpaDiarizador.ModelosDisponiveis(d) ? cadastroVozes : null;
        this.opcoes = opcoes.Value;
        this.log = log;

        Text = "Nexus Meet";
        Font = new Font("Segoe UI", 10f);
        MinimumSize = new Size(820, 520);
        Size = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = SystemIcons.Application;

        MontarLayout();
        AssinarEventos();
    }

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
        formulario.Controls.Add(chkConsentimento, 1, 2);

        var niveis = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
        niveis.Controls.Add(Rotulo("Você (mic)"), 0, 0);
        niveis.Controls.Add(barMic, 1, 0);
        niveis.Controls.Add(Rotulo("Outros (sistema)"), 0, 1);
        niveis.Controls.Add(barSistema, 1, 1);

        var controles = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        controles.Controls.AddRange([btnGravar, lblTempo, niveis]);
        lblTempo.Margin = new Padding(16, 6, 16, 0);
        formulario.Controls.Add(controles, 1, 3);

        lista.Columns.Add("Data", 130);
        lista.Columns.Add("Cliente", 160);
        lista.Columns.Add("Título", 300);
        lista.Columns.Add("Duração", 80);
        lista.Columns.Add("Status", 200);

        var menuLista = new ContextMenuStrip();
        var abrirTranscricao = menuLista.Items.Add("Abrir transcrição", null, (_, _) => AbrirSelecionada(transcricao: true));
        menuLista.Items.Add("Abrir pasta", null, (_, _) => AbrirSelecionada(transcricao: false));
        var renomear = menuLista.Items.Add("Nomear falantes...", null, async (_, _) => await NomearFalantesAsync());
        var abrirAta = menuLista.Items.Add("Abrir ata", null, (_, _) => AbrirAta());
        var gerarAta = menuLista.Items.Add("Gerar ata (Claude)", null, async (_, _) => await GerarAtaAsync());
        var reprocessar = menuLista.Items.Add("Reprocessar", null, async (_, _) => await ReprocessarAsync());
        menuLista.Items.Add(new ToolStripSeparator());
        var excluir = menuLista.Items.Add("Excluir reunião...", null, async (_, _) => await ExcluirAsync());
        menuLista.Opening += (_, e) =>
        {
            var r = Selecionada();
            e.Cancel = r is null;
            if (r is null)
            {
                return;
            }

            // Reunião em gravação ou transcrição não é editada pela tela (evita sobrescrever o trabalho da fila)
            var livre = r.Status is not (StatusReuniao.Gravando or StatusReuniao.Processando);
            abrirTranscricao.Enabled = r.Status == StatusReuniao.Pronto;
            renomear.Enabled = r.Status == StatusReuniao.Pronto;
            abrirAta.Enabled = File.Exists(ata.CaminhoAta(r));
            gerarAta.Visible = ata.Ativa; // só aparece se o usuário ligou o envio para a API (RN25)
            gerarAta.Enabled = r.Status == StatusReuniao.Pronto;
            reprocessar.Enabled = livre && r.Status is StatusReuniao.Erro or StatusReuniao.Pronto;
            excluir.Enabled = livre;
        };
        lista.ContextMenuStrip = menuLista;
        lista.DoubleClick += (_, _) => AbrirSelecionada(transcricao: Selecionada()?.Status == StatusReuniao.Pronto);

        var rodape = new StatusStrip();
        rodape.Items.Add(lblStatus);
        var linkVozes = new ToolStripStatusLabel("Vozes cadastradas") { IsLink = true };
        linkVozes.Click += (_, _) => AbrirVozes();
        rodape.Items.Add(linkVozes);

        Controls.Add(lista);
        Controls.Add(formulario);
        Controls.Add(rodape);

        var menuBandeja = new ContextMenuStrip();
        menuBandeja.Items.Add("Abrir", null, (_, _) => Restaurar());
        menuBandeja.Items.Add(menuGravar);
        menuBandeja.Items.Add("Vozes cadastradas...", null, (_, _) => AbrirVozes());
        menuBandeja.Items.Add(new ToolStripSeparator());
        menuBandeja.Items.Add("Sair", null, (_, _) => Sair());
        menuGravar.Click += async (_, _) => await AlternarGravacaoAsync();
        bandeja.ContextMenuStrip = menuBandeja;
        bandeja.DoubleClick += (_, _) => Restaurar();
    }

    private static Label Rotulo(string texto) => new() { Text = texto, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) };

    private void AssinarEventos()
    {
        btnGravar.Click += async (_, _) => await AlternarGravacaoAsync();
        relogio.Tick += (_, _) => lblTempo.Text = cronometro.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        atualizacao.Tick += async (_, _) => await RecarregarAsync(); // reuniões vindas de outra máquina pelo sync

        gravador.NiveisAlterados += AoMudarNiveis;
        gravador.ParadaAutomatica += AoPararAutomaticamente;
        fila.ReuniaoAtualizada += AoAtualizarReuniao;
    }

    /// <summary>Remove as assinaturas: o gravador e a fila vivem mais que a janela.</summary>
    private void CancelarEventos()
    {
        gravador.NiveisAlterados -= AoMudarNiveis;
        gravador.ParadaAutomatica -= AoPararAutomaticamente;
        fila.ReuniaoAtualizada -= AoAtualizarReuniao;
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            // Gravar só depois da recuperação: ela repara reuniões em "Gravando" e não pode tocar na nova
            await fila.Recuperacao;
            await CarregarClientesAsync();
            await RecarregarAsync();
            btnGravar.Enabled = true;
            atualizacao.Start();
            AtualizarStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "carregar", ex.GetType().Name);
            Avisar("Não foi possível ler a pasta de reuniões. Verifique a PastaRaiz no appsettings.json.", MessageBoxIcon.Error);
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
            if (gravando is null)
            {
                await IniciarAsync();
            }
            else
            {
                await PararAsync();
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
        var cliente = cmbCliente.Text.Trim();
        if (cliente.Length == 0)
        {
            Avisar("Informe o cliente.", MessageBoxIcon.Information);
            cmbCliente.Focus();
            return;
        }

        if (!chkConsentimento.Checked) // RN02
        {
            Avisar("Confirme que os participantes concordaram com a gravação.", MessageBoxIcon.Information);
            chkConsentimento.Focus();
            return;
        }

        Reuniao reuniao;
        try
        {
            reuniao = await repositorio.CriarAsync(cliente, txtTitulo.Text, consentimento: true, CancellationToken.None);
        }
        catch (Exception ex) when (ex is RegraNegocioException or ArgumentException)
        {
            Avisar(ex.Message, MessageBoxIcon.Information); // RN01/RN03: mensagem feita para o usuário
            return;
        }

        try
        {
            await gravador.IniciarAsync(Path.Combine(repositorio.ObterPasta(reuniao), NomeAudio), CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, "iniciar gravação", ex.GetType().Name);
            await repositorio.ExcluirAsync(reuniao, CancellationToken.None);
            Avisar("Não foi possível iniciar a gravação. Verifique o microfone e tente de novo.", MessageBoxIcon.Error);
            return;
        }

        gravando = reuniao;
        cronometro = Stopwatch.StartNew();
        relogio.Start();
        cmbCliente.Enabled = txtTitulo.Enabled = chkConsentimento.Enabled = false;
        btnGravar.Text = "■ Parar";
        menuGravar.Text = "Parar gravação";
        bandeja.Text = "Nexus Meet: gravando";
        await RecarregarAsync();
    }

    private async Task PararAsync()
    {
        var reuniao = gravando!;
        relogio.Stop();
        try
        {
            var resultado = await gravador.PararAsync(CancellationToken.None);
            if (resultado.Duracao < DuracaoMinima) // RN08
            {
                await repositorio.ExcluirAsync(reuniao, CancellationToken.None);
                Notificar("Gravação descartada", "Gravações com menos de 10 segundos não são salvas.");
            }
            else
            {
                reuniao.MarcarGravado(resultado.Audio, resultado.Duracao,
                    resultado.SistemaTeveSom ? TipoReuniao.Online : TipoReuniao.Presencial);
                await repositorio.SalvarAsync(reuniao, CancellationToken.None);
                fila.Notificar();
                Notificar("Gravação salva", "A transcrição começa em segundo plano.");
                txtTitulo.Clear();
                chkConsentimento.Checked = false;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A reunião fica em "Gravando" e é reparada na próxima abertura (RN17); o áudio não se perde
            LogFalha(log, "parar gravação", ex.GetType().Name);
            Avisar("A gravação foi interrompida com erro. O áudio será recuperado ao abrir o app novamente.", MessageBoxIcon.Warning);
        }
        finally
        {
            gravando = null;
            barMic.Value = barSistema.Value = 0;
            cmbCliente.Enabled = txtTitulo.Enabled = chkConsentimento.Enabled = true;
            btnGravar.Text = "● Gravar";
            menuGravar.Text = "Gravar";
            bandeja.Text = "Nexus Meet";
        }

        await CarregarClientesAsync();
        await RecarregarAsync();
    }

    private void AoMudarNiveis(object? sender, NiveisAudio n) => NaUi(() =>
    {
        barMic.Value = Percentual(n.Microfone);
        barSistema.Value = Percentual(n.Sistema);
    });

    private void AoPararAutomaticamente(object? sender, string motivo) => NaUiAssincrono(async () =>
    {
        Notificar("Gravação encerrada automaticamente", motivo);
        if (gravando is not null && !ocupado)
        {
            await AlternarGravacaoAsync();
        }
    });

    private static int Percentual(float pico) => (int)Math.Clamp(Math.Sqrt(Math.Clamp(pico, 0f, 1f)) * 100, 0, 100);

    // ---------- Fila e lista ----------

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

        await RecarregarAsync();
    });

    private async Task RecarregarAsync()
    {
        if (recarregando)
        {
            return;
        }

        recarregando = true;
        try
        {
            var reunioes = await repositorio.ListarAsync(null, CancellationToken.None);
            var selecionada = Selecionada()?.Id;
            lista.BeginUpdate();
            lista.Items.Clear();
            foreach (var r in reunioes)
            {
                var item = new ListViewItem(
                [
                    r.Estado.Inicio.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture),
                    r.Cliente,
                    r.Titulo,
                    r.Estado.Duracao?.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) ?? "",
                    TextoStatus(r),
                ])
                { Tag = r };
                if (r.Id == selecionada)
                {
                    item.Selected = true;
                }

                lista.Items.Add(item);
            }

            lista.EndUpdate();
            AtualizarStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "listar", ex.GetType().Name); // pasta do sync indisponível: tenta no próximo ciclo
        }
        finally
        {
            recarregando = false;
        }
    }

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

    private string TextoStatus(Reuniao r) => r.Status switch
    {
        StatusReuniao.Gravando when r.Id == gravando?.Id => "● Gravando",
        StatusReuniao.Gravando => "Gravação interrompida",
        StatusReuniao.Gravado => r.Estado.Tentativas > 0 ? $"Na fila (tentativa {r.Estado.Tentativas + 1})" : "Na fila",
        StatusReuniao.Processando => $"Transcrevendo ({r.Estado.Maquina})",
        StatusReuniao.Pronto => "Pronta",
        StatusReuniao.Erro => "Erro: " + (r.Estado.Erro ?? "desconhecido"),
        _ => r.Status.ToString(),
    };

    private void AtualizarStatus()
    {
        var naFila = lista.Items.Cast<ListViewItem>().Count(i => ((Reuniao)i.Tag!).Status == StatusReuniao.Gravado);
        lblStatus.Text = (gravando is not null ? "Gravando. " : "")
            + (fila.Ocupada ? "Transcrevendo em segundo plano. " : "")
            + $"{naFila} na fila. Pasta: {opcoes.PastaRaiz}";
    }

    private Reuniao? Selecionada() => lista.SelectedItems.Count == 1 ? lista.SelectedItems[0].Tag as Reuniao : null;

    private void AbrirSelecionada(bool transcricao)
    {
        if (Selecionada() is not { } r)
        {
            return;
        }

        var pasta = repositorio.ObterPasta(r);
        var alvo = transcricao ? Path.Combine(pasta, "transcricao.md") : pasta;
        if (!File.Exists(alvo) && !Directory.Exists(alvo))
        {
            Avisar("Arquivo não encontrado (pode ainda estar sincronizando).", MessageBoxIcon.Information);
            return;
        }

        // Caminho vem do repositório (sempre dentro da raiz); abre com o programa padrão do Windows
        Process.Start(new ProcessStartInfo(alvo) { UseShellExecute = true })?.Dispose();
    }

    private void AbrirAta()
    {
        if (Selecionada() is { } r && File.Exists(ata.CaminhoAta(r)))
        {
            Process.Start(new ProcessStartInfo(ata.CaminhoAta(r)) { UseShellExecute = true })?.Dispose();
        }
    }

    private async Task GerarAtaAsync()
    {
        if (Selecionada() is not { } r)
        {
            return;
        }

        lblStatus.Text = "Gerando a ata...";
        UseWaitCursor = true;
        var resultado = await ata.GerarAsync(r.Cliente, r.Id, CancellationToken.None);
        UseWaitCursor = false;
        AtualizarStatus();
        if (resultado.Sucesso)
        {
            AbrirAta();
        }
        else
        {
            Avisar(resultado.Mensagem, MessageBoxIcon.Information);
        }
    }

    private async Task NomearFalantesAsync()
    {
        if (Selecionada() is not { } sel)
        {
            return;
        }

        // Relê do disco para editar a versão atual
        var r = await repositorio.ObterAsync(sel.Cliente, sel.Id, CancellationToken.None);
        if (r?.Status != StatusReuniao.Pronto)
        {
            await RecarregarAsync();
            return;
        }

        using var tela = new FrmFalantes(editorFalantes, leitor, r, cadastroVozes);
        if (tela.ShowDialog(this) == DialogResult.OK)
        {
            await RecarregarAsync();
        }
    }

    private void AbrirVozes()
    {
        Restaurar();
        using var tela = new FrmVozes(vozes);
        tela.ShowDialog(this);
    }

    private async Task ReprocessarAsync()
    {
        if (Selecionada() is not { } sel)
        {
            return;
        }

        try
        {
            // Relê do disco: a fila (ou outra máquina) pode ter mudado o status desde a listagem
            var r = await repositorio.ObterAsync(sel.Cliente, sel.Id, CancellationToken.None);
            if (r is null)
            {
                return;
            }

            r.PrepararReprocessamento(); // UC05
            await repositorio.SalvarAsync(r, CancellationToken.None);
            fila.Notificar();
        }
        catch (RegraNegocioException ex)
        {
            Avisar(ex.Message, MessageBoxIcon.Information);
        }

        await RecarregarAsync();
    }

    private async Task ExcluirAsync()
    {
        if (Selecionada() is not { } r || r.Status is StatusReuniao.Gravando or StatusReuniao.Processando)
        {
            return;
        }

        var resposta = MessageBox.Show(this,
            $"Apagar a reunião \"{r.Titulo}\" ({r.Cliente}) com áudio e transcrição?\nNão é possível desfazer.",
            "Excluir reunião", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (resposta == DialogResult.Yes)
        {
            await repositorio.ExcluirAsync(r, CancellationToken.None); // RN22
            await RecarregarAsync();
        }
    }

    // ---------- Janela e bandeja ----------

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
        {
            Hide(); // continua gravando/transcrevendo na bandeja
        }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!saindo && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // o X só esconde; sair pelo menu da bandeja
            Hide();
            Notificar("Nexus Meet continua aberto", "Para sair, use o ícone perto do relógio.");
            return;
        }

        if (gravando is not null)
        {
            // Finaliza o WAV antes de sair (RN07); depois fecha de verdade
            e.Cancel = true;
            await AlternarGravacaoAsync();
            Close();
        }
    }

    private void Sair()
    {
        if (gravando is not null && MessageBox.Show(this, "Há uma gravação em andamento. Parar e sair?", "Nexus Meet",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        saindo = true;
        Close();
    }

    private void Restaurar()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void Notificar(string titulo, string texto) => bandeja.ShowBalloonTip(4000, titulo, texto, ToolTipIcon.Info);

    private void Avisar(string texto, MessageBoxIcon icone) => MessageBox.Show(this, texto, "Nexus Meet", MessageBoxButtons.OK, icone);

    /// <summary>Repassa para a thread de UI; ignora se a janela já foi fechada.</summary>
    private void NaUi(Action acao)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(acao);
        }
        catch (InvalidOperationException)
        {
            // janela fechando
        }
    }

    /// <summary>Versão assíncrona: nome próprio para não cair na sobrecarga errada (recursão infinita).</summary>
    private void NaUiAssincrono(Func<Task> acao) => NaUi((Action)(async () =>
    {
        try
        {
            await acao();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFalha(log, "atualizar a tela", ex.GetType().Name);
        }
    }));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelarEventos();
            relogio.Dispose();
            atualizacao.Dispose();
            bandeja.Visible = false;
            bandeja.Dispose();
        }

        base.Dispose(disposing);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao {Acao} ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string acao, string tipo);
}
