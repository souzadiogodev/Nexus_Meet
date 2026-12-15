using Whisper.net;

namespace NexusMeet.Infrastructure.Transcricao;

/// <summary>
/// Estratégia de decodificação do Whisper, compartilhada pelo app e pelo ValidacaoWhisper.
/// <para>Beam search por padrão: na Fase 0 a decodificação greedy entrou em loop, repetindo a mesma frase
/// até o fim do áudio depois de um silêncio inicial seguido de fala cortada no meio. Beam search
/// destravou sem custo de tempo perceptível (docs/RESULTADOS-NOTEBOOK.md, seção 5c).</para>
/// </summary>
public static class DecodificacaoWhisper
{
    public const int FeixePadrao = 5;

    public const int FeixeMaximo = 8;

    /// <summary>1 = greedy (sem beam search); acima disso, o número de hipóteses do beam search.</summary>
    public static int NormalizarFeixe(int tamanho) => Math.Clamp(tamanho, 1, FeixeMaximo);

    public static WhisperProcessorBuilder ComFeixe(this WhisperProcessorBuilder construtor, int tamanho)
    {
        ArgumentNullException.ThrowIfNull(construtor);
        var feixe = NormalizarFeixe(tamanho);
        if (feixe > 1)
        {
            construtor.WithBeamSearchSamplingStrategy(estrategia => estrategia.WithBeamSize(feixe));
        }

        return construtor;
    }
}
