using System.Globalization;
using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Ata;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Infrastructure.Video;

namespace NexusMeet.App;

/// <summary>Lista de reuniões e o menu de cada uma (UC04, UC05, RN19, RN22, ata).</summary>
internal sealed partial class PainelReunioes : UserControl
{
    private readonly IRepositorioReunioes repositorio;
    private readonly AcoesReuniao acoes;
    private readonly ServicoAta ata;
    private readonly EditorFalantes editorFalantes;
    private readonly ILeitorTranscricao leitor;
    private readonly CadastroVozesOpcional cadastroVozes;
    private readonly ArquivosVideo videos;
    private readonly ILogger<PainelReunioes> log;
    private readonly ListView lista = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private bool recarregando;
    private bool recarregarDeNovo;

    public PainelReunioes(IRepositorioReunioes repositorio, AcoesReuniao acoes, ServicoAta ata, EditorFalantes editorFalantes,
        ILeitorTranscricao leitor, CadastroVozesOpcional cadastroVozes, ArquivosVideo videos, ILogger<PainelReunioes> log)
    {
        this.repositorio = repositorio;
        this.acoes = acoes;
        this.ata = ata;
        this.editorFalantes = editorFalantes;
        this.leitor = leitor;
        this.cadastroVozes = cadastroVozes;
        this.videos = videos;
        this.log = log;
        Dock = DockStyle.Fill;
        MontarLista();
        Controls.Add(lista);
    }

    /// <summary>Recarregou a lista ou mudou algo que afeta a barra de status.</summary>
    public event EventHandler? Atualizada;

    /// <summary>Id da reunião sendo gravada (para mostrar "● Gravando").</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? IdGravando { get; set; }

    public int NaFila => lista.Items.Cast<ListViewItem>().Count(i => ((Reuniao)i.Tag!).Status == StatusReuniao.Gravado);

    private Reuniao? Selecionada => lista.SelectedItems.Count == 1 ? lista.SelectedItems[0].Tag as Reuniao : null;

    private void MontarLista()
    {
        foreach (var titulo in (string[])["Data", "Cliente", "Título", "Duração", "Status"])
        {
            lista.Columns.Add(titulo);
        }

        lista.HandleCreated += (_, _) => AjustarColunas();
        lista.DpiChangedAfterParent += (_, _) => AjustarColunas();
        lista.ClientSizeChanged += (_, _) => AjustarColunaTitulo();

        var menu = new ContextMenuStrip();
        var abrirTranscricao = menu.Items.Add("Abrir transcrição", null, (_, _) => AbrirSelecionada(transcricao: true));
        menu.Items.Add("Abrir pasta", null, (_, _) => AbrirSelecionada(transcricao: false));
        var abrirVideos = menu.Items.Add("Abrir vídeos (só nesta máquina)", null, (_, _) => AbrirVideos());
        var renomear = menu.Items.Add("Nomear falantes...", null, async (_, _) => await NomearFalantesAsync());
        var abrirAta = menu.Items.Add("Abrir ata", null, (_, _) => AbrirAta());
        var gerarAta = menu.Items.Add("Gerar ata (Claude)", null, async (_, _) => await GerarAtaAsync());
        var reprocessar = menu.Items.Add("Reprocessar", null, async (_, _) => await ReprocessarAsync());
        menu.Items.Add(new ToolStripSeparator());
        var excluir = menu.Items.Add("Excluir reunião...", null, async (_, _) => await ExcluirAsync());
        menu.Opening += (_, e) =>
        {
            var r = Selecionada;
            e.Cancel = r is null;
            if (r is null)
            {
                return;
            }

            var pronta = r.Status == StatusReuniao.Pronto;
            abrirTranscricao.Enabled = renomear.Enabled = gerarAta.Enabled = pronta;
            abrirAta.Enabled = File.Exists(ata.CaminhoAta(r));
            abrirVideos.Visible = videos.Ativo || videos.TemVideos(r);
            abrirVideos.Enabled = videos.TemVideos(r);
            gerarAta.Visible = ata.Ativa; // só aparece se o usuário ligou o envio para a API (RN25)
            reprocessar.Enabled = AcoesReuniao.PodeReprocessar(r);
            excluir.Enabled = AcoesReuniao.Livre(r);
        };
        lista.ContextMenuStrip = menu;
        lista.DoubleClick += (_, _) => AbrirSelecionada(transcricao: Selecionada?.Status == StatusReuniao.Pronto);
    }

    /// <summary>Mede pelo texto: larguras fixas em pixels cortavam a hora em telas com escala acima de 100%.</summary>
    private void AjustarColunas()
    {
        lista.Columns[0].Width = LarguraDe("00/00/0000 00:00");
        lista.Columns[1].Width = LogicalToDeviceUnits(140);
        lista.Columns[3].Width = Math.Max(LarguraDe("Duração"), LarguraDe("00:00:00"));
        lista.Columns[4].Width = LarguraDe("Transcrevendo (pc-escritorio)");
        AjustarColunaTitulo();
    }

    private int LarguraDe(string texto) => TextRenderer.MeasureText(texto, lista.Font).Width + LogicalToDeviceUnits(12);

    /// <summary>O título ocupa o que sobrar da janela.</summary>
    private void AjustarColunaTitulo()
    {
        var outras = lista.Columns.Cast<ColumnHeader>().Where(c => c.Index != 2).Sum(c => c.Width);
        var largura = Math.Max(LogicalToDeviceUnits(160), lista.ClientSize.Width - outras);
        if (lista.Columns[2].Width != largura)
        {
            lista.Columns[2].Width = largura;
        }
    }

    public async Task RecarregarAsync()
    {
        if (recarregando)
        {
            // Pedido no meio de outro recarregamento: o que está em curso pode ter lido o disco antes da mudança
            recarregarDeNovo = true;
            return;
        }

        recarregando = true;
        recarregarDeNovo = false;
        try
        {
            var reunioes = await repositorio.ListarAsync(null, CancellationToken.None);
            var selecionada = Selecionada?.Id;
            lista.BeginUpdate();
            lista.Items.Clear();
            foreach (var r in reunioes)
            {
                lista.Items.Add(new ListViewItem(
                [
                    r.Estado.Inicio.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture),
                    r.Cliente,
                    r.Titulo,
                    r.Estado.Duracao?.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture) ?? "",
                    TextoStatus(r),
                ])
                { Tag = r, Selected = r.Id == selecionada });
            }

            lista.EndUpdate();
            Atualizada?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFalha(log, "listar", ex.GetType().Name); // pasta do sync indisponível: tenta no próximo ciclo
        }
        finally
        {
            recarregando = false;
        }

        if (recarregarDeNovo)
        {
            await RecarregarAsync();
        }
    }

    private string TextoStatus(Reuniao r) => r.Status switch
    {
        StatusReuniao.Gravando when r.Id == IdGravando => "● Gravando",
        StatusReuniao.Gravando => "Gravação interrompida",
        StatusReuniao.Gravado => r.Estado.Tentativas > 0 ? $"Na fila (tentativa {r.Estado.Tentativas + 1})" : "Na fila",
        StatusReuniao.Processando => $"Transcrevendo ({r.Estado.Maquina})",
        StatusReuniao.Pronto => "Pronta",
        StatusReuniao.Erro => "Erro: " + (r.Estado.Erro ?? "desconhecido"),
        _ => r.Status.ToString(),
    };

    private void AbrirSelecionada(bool transcricao)
    {
        if (Selecionada is not { } r)
        {
            return;
        }

        // Caminho vem do repositório (sempre dentro da raiz)
        var pasta = repositorio.ObterPasta(r);
        var alvo = transcricao ? Path.Combine(pasta, "transcricao.md") : pasta;
        if (File.Exists(alvo) || Directory.Exists(alvo))
        {
            Ui.Abrir(alvo);
        }
        else
        {
            Ui.Avisar(FindForm(), "Arquivo não encontrado (pode ainda estar sincronizando).", MessageBoxIcon.Information);
        }
    }

    /// <summary>RN26: os vídeos ficam fora da pasta da reunião, numa pasta local desta máquina.</summary>
    private void AbrirVideos()
    {
        if (Selecionada is { } r && videos.TemVideos(r))
        {
            Ui.Abrir(videos.PastaDa(r));
        }
    }

    private void AbrirAta()
    {
        if (Selecionada is { } r && File.Exists(ata.CaminhoAta(r)))
        {
            Ui.Abrir(ata.CaminhoAta(r));
        }
    }

    private async Task GerarAtaAsync()
    {
        if (Selecionada is not { } r)
        {
            return;
        }

        UseWaitCursor = true;
        var resultado = await ata.GerarAsync(r.Cliente, r.Id, CancellationToken.None);
        UseWaitCursor = false;
        if (resultado.Sucesso)
        {
            AbrirAta();
        }
        else
        {
            Ui.Avisar(FindForm(), resultado.Mensagem, MessageBoxIcon.Information);
        }
    }

    private async Task NomearFalantesAsync()
    {
        if (Selecionada is not { } sel)
        {
            return;
        }

        // Relê do disco para editar a versão atual
        var r = await repositorio.ObterAsync(sel.Cliente, sel.Id, CancellationToken.None);
        if (r?.Status == StatusReuniao.Pronto)
        {
            using var tela = new FrmFalantes(editorFalantes, leitor, r, cadastroVozes.Valor);
            tela.ShowDialog(FindForm());
        }

        await RecarregarAsync();
    }

    private async Task ReprocessarAsync()
    {
        if (Selecionada is not { } r)
        {
            return;
        }

        try
        {
            await acoes.ReprocessarAsync(r.Cliente, r.Id, CancellationToken.None);
        }
        catch (RegraNegocioException ex)
        {
            Ui.Avisar(FindForm(), ex.Message, MessageBoxIcon.Information);
        }

        await RecarregarAsync();
    }

    private async Task ExcluirAsync()
    {
        if (Selecionada is not { } r || !AcoesReuniao.Livre(r))
        {
            return;
        }

        var resposta = MessageBox.Show(FindForm(),
            $"Apagar a reunião \"{r.Titulo}\" ({r.Cliente}) com áudio e transcrição?\nNão é possível desfazer.",
            "Excluir reunião", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (resposta == DialogResult.Yes)
        {
            await acoes.ExcluirAsync(r, CancellationToken.None);
            await RecarregarAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao {Acao} ({Tipo})")]
    private static partial void LogFalha(ILogger logger, string acao, string tipo);
}
