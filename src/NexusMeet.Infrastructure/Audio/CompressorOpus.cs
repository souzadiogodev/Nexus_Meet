using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using NAudio.Wave;
using NexusMeet.Core.Abstractions;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>
/// Compressão opcional do áudio para Opus (Ogg). Voz a 24 kbps em estéreo ≈ 11 MB/h, contra ≈ 230 MB/h do WAV.
/// Converte em fluxo, 1 s por vez: a memória não depende da duração. Implementação em C# puro (Concentus).
/// </summary>
public sealed class CompressorOpus(int kbps = 24) : ICompressorAudio
{
    public const string ExtensaoOpus = ".opus";
    private const int TaxaAmostragem = 16_000;

    /// <summary>Comprime um WAV 16 kHz (mono ou estéreo) para Opus.</summary>
    private readonly int kbps = Math.Clamp(kbps, 16, 64);

    public string Extensao => ExtensaoOpus;

    public async Task ComprimirAsync(string wav, string destino, CancellationToken ct)
    {
        await Task.Run(() => Comprimir(wav, destino, kbps, ct), ct);
    }

    /// <summary>Descomprime um Opus para WAV PCM 16 kHz 16 bits (usado no reprocessamento).</summary>
    public async Task DescomprimirAsync(string origem, string wav, CancellationToken ct)
    {
        await Task.Run(() => Descomprimir(origem, wav, ct), ct);
    }

    private static void Comprimir(string wav, string opus, int kbps, CancellationToken ct)
    {
        using var leitor = new WaveFileReader(wav);
        var canais = leitor.WaveFormat.Channels;
        if (leitor.WaveFormat.SampleRate != TaxaAmostragem || canais is < 1 or > 2)
        {
            throw new InvalidDataException("O áudio precisa estar em 16 kHz, mono ou estéreo.");
        }

        var codificador = OpusCodecFactory.CreateEncoder(TaxaAmostragem, canais, OpusApplication.OPUS_APPLICATION_VOIP);
        codificador.Bitrate = Math.Clamp(kbps, 8, 128) * 1000;

        // Sem isto, em bitrate baixo o Opus junta os canais em mono e perde a separação mic / sistema (RN06)
        codificador.ForceChannels = canais;
        codificador.SignalType = OpusSignal.OPUS_SIGNAL_VOICE;

        using var saida = new FileStream(opus, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        var escritor = new OpusOggWriteStream(codificador, saida, null, TaxaAmostragem, 5, true);
        var amostras = leitor.ToSampleProvider();
        var buffer = new float[TaxaAmostragem * canais];
        int lidas;
        while ((lidas = amostras.Read(buffer.AsSpan())) > 0)
        {
            ct.ThrowIfCancellationRequested();
            escritor.WriteSamples(buffer, 0, lidas);
        }

        escritor.Finish();
    }

    private static void Descomprimir(string opus, string wav, CancellationToken ct)
    {
        using var entrada = new FileStream(opus, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var canais = LerCanais(entrada);
        entrada.Position = 0;

        var decodificador = OpusCodecFactory.CreateDecoder(TaxaAmostragem, canais);
        var leitor = new OpusOggReadStream(decodificador, entrada);
        using var escritor = new WaveFileWriter(wav, new WaveFormat(TaxaAmostragem, 16, canais));
        var bytes = Array.Empty<byte>();
        while (leitor.HasNextPacket)
        {
            ct.ThrowIfCancellationRequested();
            var pacote = leitor.DecodeNextPacket();
            if (pacote is null)
            {
                continue;
            }

            var tamanho = pacote.Length * sizeof(short);
            if (bytes.Length < tamanho)
            {
                bytes = new byte[tamanho];
            }

            Buffer.BlockCopy(pacote, 0, bytes, 0, tamanho);
            escritor.Write(bytes, 0, tamanho);
        }

        if (leitor.LastError is { Length: > 0 })
        {
            throw new InvalidDataException("Arquivo Opus corrompido.");
        }
    }

    /// <summary>Número de canais no cabeçalho "OpusHead" (RFC 7845), na primeira página Ogg.</summary>
    private static int LerCanais(Stream fluxo)
    {
        Span<byte> inicio = stackalloc byte[512];
        var lidos = fluxo.ReadAtLeast(inicio, inicio.Length, throwOnEndOfStream: false);
        var pos = inicio[..lidos].IndexOf("OpusHead"u8);
        if (pos < 0 || pos + 9 >= lidos || inicio[pos + 9] is < 1 or > 2)
        {
            throw new InvalidDataException("Arquivo Opus inválido.");
        }

        return inicio[pos + 9];
    }
}
