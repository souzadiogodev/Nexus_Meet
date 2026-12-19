using NAudio.Wave;

namespace NexusMeet.Tools.ValidacaoVideo;

/// <summary>Intervalo de tempo dentro do áudio.</summary>
internal readonly record struct Intervalo(TimeSpan Inicio, TimeSpan Fim)
{
    public bool Contem(TimeSpan t) => t >= Inicio && t < Fim;
}

/// <summary>Buracos encontrados no canal do microfone.</summary>
internal sealed record ResultadoBuracos(TimeSpan DuracaoAudio, int Quantidade, TimeSpan Total, int ComVideo, int SemVideo, TimeSpan Aquecimento);

/// <summary>
/// Procura buracos no microfone (canal 1) do WAV gravado. O gravador preenche com zeros exatos o que o
/// dispositivo não entregou; um microfone de verdade nunca fica em zero digital por 20 ms seguidos.
/// </summary>
internal static class AnaliseAudio
{
    private static readonly TimeSpan BuracoMinimo = TimeSpan.FromMilliseconds(20);

    public static ResultadoBuracos ProcurarBuracos(string caminhoWav, IReadOnlyList<Intervalo> comVideo)
    {
        using var leitor = new WaveFileReader(caminhoWav);
        var formato = leitor.WaveFormat;
        if (formato.BitsPerSample != 16)
        {
            throw new InvalidDataException("Esperado WAV de 16 bits.");
        }

        var taxa = formato.SampleRate;
        var canais = formato.Channels;
        var minimo = (long)(BuracoMinimo.TotalSeconds * taxa);
        var buffer = new byte[taxa * canais * 2];
        long frame = 0;
        long zerosSeguidos = 0;
        var quantidade = 0;
        long amostrasBuraco = 0;
        var noVideo = 0;
        long aquecimento = 0;

        void Fechar()
        {
            if (zerosSeguidos == frame)
            {
                // Zeros desde o começo: o microfone ainda estava ligando, não é buraco
                aquecimento = zerosSeguidos;
            }
            else if (zerosSeguidos >= minimo)
            {
                quantidade++;
                amostrasBuraco += zerosSeguidos;
                var inicio = TimeSpan.FromSeconds((double)(frame - zerosSeguidos) / taxa);
                if (comVideo.Any(i => i.Contem(inicio)))
                {
                    noVideo++;
                }
            }

            zerosSeguidos = 0;
        }

        int lidos;
        while ((lidos = leitor.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i + (canais * 2) <= lidos; i += canais * 2, frame++)
            {
                var mic = BitConverter.ToInt16(buffer, i);
                if (mic == 0)
                {
                    zerosSeguidos++;
                }
                else
                {
                    Fechar();
                }
            }
        }

        Fechar();
        return new ResultadoBuracos(
            TimeSpan.FromSeconds((double)frame / taxa),
            quantidade,
            TimeSpan.FromSeconds((double)amostrasBuraco / taxa),
            noVideo,
            quantidade - noVideo,
            TimeSpan.FromSeconds((double)aquecimento / taxa));
    }
}
