using NexusMeet.Core.Abstractions;
using NexusMeet.Infrastructure.Comum;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>
/// Entrega um WAV legível do áudio da reunião: o próprio arquivo, ou uma cópia descomprimida em %TEMP%
/// quando ele já foi comprimido. A cópia é apagada no Dispose (áudio do cliente não fica no %TEMP%).
/// </summary>
public sealed class AudioParaLeitura : IDisposable
{
    private readonly string? temporario;

    private AudioParaLeitura(string caminho, string? temporario)
    {
        Caminho = caminho;
        this.temporario = temporario;
    }

    public string Caminho { get; }

    /// <summary>Verdadeiro quando <see cref="Caminho"/> é o arquivo original (não uma cópia).</summary>
    public bool Original => temporario is null;

    public static async Task<AudioParaLeitura> AbrirAsync(string audio, ICompressorAudio compressor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(compressor);
        if (!Path.GetExtension(audio).Equals(compressor.Extensao, StringComparison.OrdinalIgnoreCase))
        {
            return new(audio, null);
        }

        var wav = CaminhosApp.NovoArquivoTemporario(".wav");
        try
        {
            await compressor.DescomprimirAsync(audio, wav, ct);
            return new(wav, wav);
        }
        catch
        {
            File.Delete(wav);
            throw;
        }
    }

    public void Dispose()
    {
        if (temporario is not null)
        {
            File.Delete(temporario);
        }
    }
}
