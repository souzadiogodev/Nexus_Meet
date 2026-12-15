using System.Buffers.Binary;
using System.Security.Cryptography;
using NexusMeet.Core.Models;

namespace NexusMeet.Infrastructure.Audio;

/// <summary>Utilidades de WAV: integridade (RN07) e reparo do cabeçalho após falha (RN17).</summary>
public static class ArquivoWav
{
    private const int TamanhoCabecalhoPadrao = 44;

    /// <summary>Tamanho e SHA-256 do arquivo, para registrar no meta.json.</summary>
    public static async Task<InfoAudio> CalcularInfoAsync(string caminho, CancellationToken ct)
    {
        await using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(fluxo, ct);
        return new InfoAudio(Path.GetFileName(caminho), fluxo.Length, Convert.ToHexStringLower(hash));
    }

    /// <summary>
    /// Corrige os tamanhos RIFF e "data" de um WAV PCM cuja gravação foi interrompida
    /// (o cabeçalho só é atualizado ao fechar o arquivo). Retorna a duração recuperada.
    /// </summary>
    /// <exception cref="InvalidDataException">O arquivo não é um WAV PCM reconhecível.</exception>
    public static TimeSpan RepararCabecalho(string caminho)
    {
        using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (fluxo.Length < TamanhoCabecalhoPadrao)
        {
            throw new InvalidDataException("Arquivo menor que um cabeçalho WAV.");
        }

        Span<byte> cabecalho = stackalloc byte[TamanhoCabecalhoPadrao];
        fluxo.ReadExactly(cabecalho);

        if (!cabecalho[..4].SequenceEqual("RIFF"u8) || !cabecalho[8..12].SequenceEqual("WAVE"u8)
            || !cabecalho[12..16].SequenceEqual("fmt "u8) || !cabecalho[36..40].SequenceEqual("data"u8))
        {
            throw new InvalidDataException("Cabeçalho WAV em formato não suportado.");
        }

        var bytesPorSegundo = BinaryPrimitives.ReadInt32LittleEndian(cabecalho[28..32]);
        var alinhamento = BinaryPrimitives.ReadInt16LittleEndian(cabecalho[32..34]);
        if (bytesPorSegundo <= 0 || alinhamento <= 0)
        {
            throw new InvalidDataException("Formato WAV inválido.");
        }

        var dados = fluxo.Length - TamanhoCabecalhoPadrao;
        dados -= dados % alinhamento;
        if (dados > uint.MaxValue - 36)
        {
            throw new InvalidDataException("WAV maior que 4 GB.");
        }

        Span<byte> numero = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(numero, (uint)(dados + 36));
        fluxo.Position = 4;
        fluxo.Write(numero);
        BinaryPrimitives.WriteUInt32LittleEndian(numero, (uint)dados);
        fluxo.Position = 40;
        fluxo.Write(numero);
        fluxo.SetLength(TamanhoCabecalhoPadrao + dados);
        fluxo.Flush(flushToDisk: true);

        return TimeSpan.FromSeconds((double)dados / bytesPorSegundo);
    }
}
