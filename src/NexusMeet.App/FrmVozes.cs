using System.Globalization;
using NexusMeet.Infrastructure.Diarizacao;

namespace NexusMeet.App;

/// <summary>Vozes cadastradas (dado biométrico): ver e apagar a qualquer momento (LGPD, direito de eliminação).</summary>
internal sealed class FrmVozes : Form
{
    private readonly RepositorioVozes vozes;
    private readonly ListView lista = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };

    public FrmVozes(RepositorioVozes vozes)
    {
        this.vozes = vozes;
        Text = "Vozes cadastradas";
        Font = new Font("Segoe UI", 10f);
        Size = new Size(560, 380);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        lista.Columns.Add("Nome", 280);
        lista.Columns.Add("Cadastrada em", 180);
        var dica = new Label
        {
            Dock = DockStyle.Top,
            Height = 56,
            Padding = new Padding(8),
            Text = "Impressões de voz ficam só neste computador, criptografadas. Apague a de quem pedir ou não participar mais das reuniões.",
        };
        var esquecer = new Button { Text = "Apagar voz", Width = 120, Height = 32 };
        var fechar = new Button { Text = "Fechar", Width = 110, Height = 32, DialogResult = DialogResult.Cancel };
        var rodape = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        rodape.Controls.AddRange([fechar, esquecer]);
        Controls.Add(lista);
        Controls.Add(dica);
        Controls.Add(rodape);
        CancelButton = fechar;
        esquecer.Click += (_, _) => Apagar();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Carregar();
    }

    private void Carregar()
    {
        lista.Items.Clear();
        try
        {
            foreach (var v in vozes.Listar().OrderBy(v => v.Nome, StringComparer.CurrentCultureIgnoreCase))
            {
                lista.Items.Add(new ListViewItem([v.Nome, v.CadastradaEm.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)]) { Tag = v.Nome });
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Apagar()
    {
        if (lista.SelectedItems.Count != 1 || lista.SelectedItems[0].Tag is not string nome)
        {
            return;
        }

        if (MessageBox.Show(this, $"Apagar a impressão de voz de \"{nome}\"?\nAs transcrições já feitas não mudam.", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
        {
            vozes.Remover(nome);
            Carregar();
        }
    }
}
