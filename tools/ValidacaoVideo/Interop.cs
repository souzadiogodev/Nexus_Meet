using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace NexusMeet.Tools.ValidacaoVideo;

/// <summary>Uma janela que pode ser gravada.</summary>
internal sealed record Janela(nint Hwnd, string Titulo, string Processo, bool Minimizada);

/// <summary>Lista as janelas visíveis do Windows (as mesmas que aparecem na barra de tarefas).</summary>
internal static partial class Janelas
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const int DwmwaCloaked = 14;

    public static IReadOnlyList<Janela> Listar()
    {
        var hwnds = new List<nint>();
        var alca = GCHandle.Alloc(hwnds);
        try
        {
            unsafe
            {
                EnumWindows(&Coletar, GCHandle.ToIntPtr(alca));
            }
        }
        finally
        {
            alca.Free();
        }

        var meuProcesso = Environment.ProcessId;
        var lista = new List<Janela>();
        foreach (var hwnd in hwnds)
        {
            if (!IsWindowVisible(hwnd)
                || (GetWindowLongPtrW(hwnd, GwlExStyle) & WsExToolWindow) != 0
                || EstaOculta(hwnd))
            {
                continue;
            }

            var titulo = Titulo(hwnd);
            if (titulo.Length == 0)
            {
                continue;
            }

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == meuProcesso)
            {
                continue;
            }

            lista.Add(new Janela(hwnd, titulo, NomeProcesso(pid), IsIconic(hwnd)));
        }

        return lista;
    }

    private static string Titulo(nint hwnd)
    {
        var tamanho = GetWindowTextLengthW(hwnd);
        if (tamanho <= 0)
        {
            return string.Empty;
        }

        var buffer = new char[Math.Min(tamanho, 512) + 1];
        unsafe
        {
            fixed (char* p = buffer)
            {
                var lidos = GetWindowTextW(hwnd, p, buffer.Length);
                return new string(buffer, 0, Math.Max(0, lidos)).Trim();
            }
        }
    }

    private static bool EstaOculta(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var oculta, sizeof(int)) == 0 && oculta != 0;

    private static string NomeProcesso(int pid)
    {
        try
        {
            using var processo = Process.GetProcessById(pid);
            return processo.ProcessName;
        }
        catch (ArgumentException)
        {
            return "?";
        }
        catch (InvalidOperationException)
        {
            return "?";
        }
    }

    [UnmanagedCallersOnly]
    private static int Coletar(nint hwnd, nint estado)
    {
        ((List<nint>)GCHandle.FromIntPtr(estado).Target!).Add(hwnd);
        return 1;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint estado);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint hwnd, int indice);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint hwnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint hwnd, char* texto, int maximo);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowThreadProcessId(nint hwnd, out int pid);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int atributo, out int valor, int tamanho);
}

/// <summary>Ponte entre Win32/D3D11 e as APIs WinRT de captura.</summary>
internal static partial class Captura
{
    private static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IidMultithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");
    private static readonly Guid IidCaptureItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    private static readonly Guid IidCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    private const int DriverHardware = 1;
    private const uint SuporteBgra = 0x20;
    private const uint VersaoSdk = 7;

    /// <summary>Cria o dispositivo D3D11 (GPU) usado pela captura e pelo encoder de hardware.</summary>
    public static IDirect3DDevice CriarDispositivo()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, DriverHardware, 0, SuporteBgra, 0, 0, VersaoSdk, out var dispositivo, out _, out var contexto));
        try
        {
            // O Media Foundation usa o dispositivo em outras threads
            AtivarMultithread(dispositivo);
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dispositivo, in IidDxgiDevice, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try
                {
                    return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                }
                finally
                {
                    Marshal.Release(inspectable);
                }
            }
            finally
            {
                Marshal.Release(dxgi);
            }
        }
        finally
        {
            Marshal.Release(contexto);
            Marshal.Release(dispositivo);
        }
    }

    /// <summary>Cria o item de captura de uma janela (IGraphicsCaptureItemInterop::CreateForWindow).</summary>
    public static unsafe GraphicsCaptureItem ItemDaJanela(nint hwnd)
    {
        using var fabrica = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(fabrica.ThisPtr, in IidCaptureItemInterop, out var interop));
        try
        {
            var vtabela = *(nint**)interop;
            var criarParaJanela = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)vtabela[3];
            var iid = IidCaptureItem;
            nint item;
            Marshal.ThrowExceptionForHR(criarParaJanela(interop, hwnd, &iid, &item));
            try
            {
                return GraphicsCaptureItem.FromAbi(item);
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    private static unsafe void AtivarMultithread(nint dispositivo)
    {
        if (Marshal.QueryInterface(dispositivo, in IidMultithread, out var multithread) != 0)
        {
            return;
        }

        try
        {
            // ID3D10Multithread: 0-2 IUnknown, 3 Enter, 4 Leave, 5 SetMultithreadProtected
            var vtabela = *(nint**)multithread;
            var definir = (delegate* unmanaged[Stdcall]<nint, int, int>)vtabela[5];
            _ = definir(multithread, 1);
        }
        finally
        {
            Marshal.Release(multithread);
        }
    }

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint adaptador, int tipoDriver, nint software, uint flags, nint niveis, uint quantidadeNiveis,
        uint versaoSdk, out nint dispositivo, out int nivel, out nint contexto);

    [LibraryImport("d3d11.dll")]
    private static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint dispositivo);
}
