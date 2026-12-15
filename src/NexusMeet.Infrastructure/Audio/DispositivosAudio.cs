using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>O microfone escolhido não está conectado. A mensagem é feita para o usuário.</summary>
public sealed class MicrofoneNaoEncontradoException(string nome)
    : InvalidOperationException($"O microfone \"{nome}\" não está conectado. Conecte-o ou escolha outro na tela.")
{
    public string Nome { get; } = nome;
}

/// <summary>Microfones disponíveis nesta máquina, para a escolha na tela.</summary>
public static class DispositivosAudio
{
    /// <summary>Nomes dos microfones ativos. Vazio se o Windows não responder.</summary>
    public static IReadOnlyList<string> ListarMicrofones()
    {
        try
        {
            using var enumerador = new MMDeviceEnumerator();
            return enumerador.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                .Select(d => d.FriendlyName)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (COMException)
        {
            return [];
        }
    }

    /// <summary>
    /// Microfone padrão de comunicações do Windows, o mesmo que a gravação usa sem escolha.
    /// Atenção: ao conectar um fone Bluetooth, ele costuma virar o padrão.
    /// </summary>
    public static string? NomeMicrofonePadrao()
    {
        try
        {
            using var enumerador = new MMDeviceEnumerator();
            return enumerador.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications).FriendlyName;
        }
        catch (COMException)
        {
            return null; // nenhum microfone
        }
    }

    /// <summary>
    /// Escolhe o dispositivo pelo nome: primeiro o nome exato (escolha feita na tela), depois o
    /// primeiro que contém o texto (filtro do appsettings.json, ex.: "Realtek"). Null se nenhum servir.
    /// </summary>
    public static string? Escolher(IEnumerable<string> nomes, string filtro)
    {
        ArgumentNullException.ThrowIfNull(nomes);
        ArgumentException.ThrowIfNullOrWhiteSpace(filtro);
        var lista = nomes as IReadOnlyCollection<string> ?? nomes.ToArray();
        return lista.FirstOrDefault(n => string.Equals(n, filtro, StringComparison.OrdinalIgnoreCase))
            ?? lista.FirstOrDefault(n => n.Contains(filtro, StringComparison.OrdinalIgnoreCase));
    }
}
