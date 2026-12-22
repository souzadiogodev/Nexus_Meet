namespace NexusMeet.App;

/// <summary>Ajudantes de tela compartilhados.</summary>
internal static class Ui
{
    public const string Titulo = "Nexus Meet";

    /// <summary>Logo do app (nexusmeet.ico embutido); o mesmo arquivo é o ícone do executável.</summary>
    public static Icon CriarIcone()
    {
        using var recurso = typeof(Ui).Assembly.GetManifestResourceStream("NexusMeet.App.nexusmeet.ico");
        return recurso is null ? (Icon)SystemIcons.Application.Clone() : new Icon(recurso);
    }

    public static void Avisar(IWin32Window? dono, string texto, MessageBoxIcon icone) =>
        MessageBox.Show(dono, texto, Titulo, MessageBoxButtons.OK, icone);

    /// <summary>Abre arquivo ou pasta com o programa padrão do Windows.</summary>
    public static void Abrir(string caminho) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(caminho) { UseShellExecute = true })?.Dispose();

    /// <summary>Repassa para a thread de UI; ignora se o controle já foi fechado.</summary>
    public static void NaUi(Control controle, Action acao)
    {
        if (controle.IsDisposed || !controle.IsHandleCreated)
        {
            return;
        }

        try
        {
            controle.BeginInvoke(acao);
        }
        catch (InvalidOperationException)
        {
            // janela fechando
        }
    }
}

/// <summary>Cadastro de vozes, ou nulo quando a diarização não está disponível (decidido no Program).</summary>
internal sealed record CadastroVozesOpcional(Infrastructure.Diarizacao.CadastroVozes? Valor);
