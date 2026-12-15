using System.Globalization;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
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

    public FrmFalantes(EditorFalantes editor, Reuniao reuniao)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        this.editor = editor;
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
            var segmentos = await editor.LerSegmentosAsync(reuniao, CancellationToken.None);
            foreach (var (id, nome) in reuniao.Estado.Falantes.OrderBy(f => Ordem(f.Key)))
            {
                var exemplo = segmentos.Where(s => s.FalanteId == id).MaxBy(s => s.Texto.Length)?.Texto ?? "";
                if (exemplo.Length > TamanhoExemplo)
                {
                    exemplo = string.Concat(exemplo.AsSpan(0, TamanhoExemplo), "...");
                }

                grade.Rows.Add(id, Falantes.RotuloPadrao(id), nome ?? "", exemplo);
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
