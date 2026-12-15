using NexusMeet.Core.Abstractions;
using System.Globalization;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Diarizacao;
using NexusMeet.Infrastructure.Processamento;

namespace NexusMeet.App;

/// <summary>
/// Fase 2 / RN19: dá nome aos falantes de uma reunião pronta. Mostra uma fala de exemplo de cada um
/// para ajudar a reconhecer quem é. Ao salvar, o .md e o .json são regerados.
/// </summary>
internal sealed class FrmFalantes : Form
{
    private const int TamanhoExemplo = 120;

    private readonly EditorFalantes editor;
    private readonly ILeitorTranscricao leitor;
    private readonly CadastroVozes? cadastro;
    private readonly Reuniao reuniao;
    private readonly DataGridView grade = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        BackgroundColor = SystemColors.Window,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
    };

    private readonly Button btnSalvar = new() { Text = "Salvar", Width = 110, Height = 32 };

    public FrmFalantes(EditorFalantes editor, ILeitorTranscricao leitor, Reuniao reuniao, CadastroVozes? cadastro)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        this.editor = editor;
        this.leitor = leitor;
        this.cadastro = cadastro;
        this.reuniao = reuniao;

        Text = $"Falantes: {reuniao.Titulo}";
        Font = new Font("Segoe UI", 10f);
        Size = new Size(820, 460);
        MinimumSize = new Size(600, 320);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        grade.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", Visible = false });
        grade.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rotulo", HeaderText = "Falante", ReadOnly = true, Width = 110 });
        grade.Columns.Add(new DataGridViewTextBoxColumn { Name = "Nome", HeaderText = "Nome", Width = 180, MaxInputLength = 60 });
        grade.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Lembrar",
            HeaderText = "Lembrar voz",
            Width = 100,
            ToolTipText = "Reconhecer esta pessoa automaticamente nas próximas reuniões (exige o consentimento dela)",
            Visible = cadastro is not null && reuniao.Estado.Audio?.Arquivo is not null,
        });
        grade.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Exemplo",
            HeaderText = "Exemplo de fala",
            ReadOnly = true,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = { WrapMode = DataGridViewTriState.True, ForeColor = SystemColors.GrayText },
        });

        var dica = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(8, 8, 8, 0),
            Text = "Dê nome a cada falante. Deixe em branco para manter o rótulo padrão.",
        };
        var cancelar = new Button { Text = "Cancelar", Width = 110, Height = 32, DialogResult = DialogResult.Cancel };
        var rodape = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        rodape.Controls.AddRange([cancelar, btnSalvar]);

        Controls.Add(grade);
        Controls.Add(dica);
        Controls.Add(rodape);
        AcceptButton = btnSalvar;
        CancelButton = cancelar;
        btnSalvar.Click += async (_, _) => await SalvarAsync();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            var segmentos = await leitor.LerAsync(reuniao, CancellationToken.None);
            foreach (var (id, nome) in reuniao.Estado.Falantes.OrderBy(f => Ordem(f.Key)))
            {
                var exemplo = segmentos.Where(s => s.FalanteId == id).MaxBy(s => s.Texto.Length)?.Texto ?? "";
                if (exemplo.Length > TamanhoExemplo)
                {
                    exemplo = string.Concat(exemplo.AsSpan(0, TamanhoExemplo), "...");
                }

                var linha = grade.Rows[grade.Rows.Add(id, Falantes.RotuloPadrao(id), nome ?? "", false, exemplo)];

                // Só falantes separados pela diarização (canal do sistema) podem ter a voz cadastrada
                linha.Cells["Lembrar"].ReadOnly = !(id.Length > 1 && id[0] == 'F');
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, "Não foi possível ler a transcrição desta reunião.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }
    }

    /// <summary>Você, Falante 1, 2... e Outros por último.</summary>
    private static string Ordem(string id) => id switch
    {
        Falantes.Microfone => "0",
        Falantes.Outros => "9",
        _ when id.Length > 1 && int.TryParse(id.AsSpan(1), out var n) => "1" + n.ToString("D4", CultureInfo.InvariantCulture),
        _ => "8" + id,
    };

    /// <summary>Cadastra as vozes marcadas, depois de confirmar o consentimento (RN24).</summary>
    private async Task LembrarVozesAsync()
    {
        if (cadastro is null)
        {
            return;
        }

        var marcadas = grade.Rows.Cast<DataGridViewRow>()
            .Where(r => r.Cells["Lembrar"].Value is true && !string.IsNullOrWhiteSpace(r.Cells["Nome"].Value as string))
            .Select(r => (Id: (string)r.Cells["Id"].Value!, Nome: ((string)r.Cells["Nome"].Value!).Trim()))
            .ToList();
        if (marcadas.Count == 0)
        {
            return;
        }

        var confirmacao = MessageBox.Show(this,
            $"Guardar a impressão de voz de: {string.Join(", ", marcadas.Select(m => m.Nome))}?\n\n" +
            "Impressão de voz é dado biométrico (LGPD, art. 11). Confirme que cada pessoa autorizou.\n" +
            "Fica só neste computador, criptografada, e pode ser apagada em \"Vozes cadastradas\".",
            "Consentimento", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (confirmacao != DialogResult.Yes)
        {
            return;
        }

        UseWaitCursor = true;
        var falhas = new List<string>();
        foreach (var (id, nome) in marcadas)
        {
            try
            {
                await cadastro.CadastrarAsync(reuniao, id, nome, consentimento: true, CancellationToken.None);
            }
            catch (Exception ex) when (ex is RegraNegocioException or InvalidDataException or IOException or FileNotFoundException)
            {
                falhas.Add($"{nome}: {ex.Message}");
            }
        }

        UseWaitCursor = false;
        if (falhas.Count > 0)
        {
            MessageBox.Show(this, "Algumas vozes não foram cadastradas:\n" + string.Join("\n", falhas), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private async Task SalvarAsync()
    {
        grade.EndEdit();
        var nomes = grade.Rows.Cast<DataGridViewRow>().ToDictionary(
            r => (string)r.Cells["Id"].Value!,
            r => r.Cells["Nome"].Value as string);

        btnSalvar.Enabled = false;
        try
        {
            await editor.RenomearAsync(reuniao.Cliente, reuniao.Id, nomes, CancellationToken.None);
            await LembrarVozesAsync();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (RegraNegocioException ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Não foi possível salvar (o arquivo pode estar sincronizando). Tente de novo.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            btnSalvar.Enabled = true;
        }
    }
}
