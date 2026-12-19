using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace NexusMeet.App;

/// <summary>Chama a atenção do usuário sem roubar o foco (RN27): ícone de gravação e barra de tarefas piscando.</summary>
internal static partial class Atencao
{
    private const uint FlashwTray = 0x2;
    private const uint FlashwTimerNoFg = 0xC;

    /// <summary>Ícone vermelho de gravação, desenhado na hora (o app não tem arquivos de ícone).</summary>
    public static Icon CriarIconeGravando()
    {
        using var imagem = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(imagem))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            g.FillEllipse(Brushes.White, 1, 1, 30, 30);
            g.FillEllipse(Brushes.Red, 4, 4, 24, 24);
        }

        var handle = imagem.GetHicon();
        try
        {
            using var temporario = Icon.FromHandle(handle);
            return (Icon)temporario.Clone(); // a cópia tem handle próprio
        }
        finally
        {
            _ = DestroyIcon(handle);
        }
    }

    /// <summary>Pisca o botão na barra de tarefas até a janela receber o foco.</summary>
    public static void Piscar(Form janela)
    {
        if (!janela.IsHandleCreated)
        {
            return;
        }

        var info = new FlashInfo
        {
            Tamanho = (uint)Marshal.SizeOf<FlashInfo>(),
            Janela = janela.Handle,
            Flags = FlashwTray | FlashwTimerNoFg,
        };
        _ = FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Tamanho;
        public nint Janela;
        public uint Flags;
        public uint Vezes;
        public uint Intervalo;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icone);
}
