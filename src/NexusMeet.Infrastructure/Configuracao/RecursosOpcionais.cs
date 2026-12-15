using Microsoft.Extensions.Options;
using NexusMeet.Infrastructure.Diarizacao;

namespace NexusMeet.Infrastructure.Configuracao;

/// <summary>Quais recursos opcionais estão disponíveis nesta máquina (decidido uma vez, na composição).</summary>
public sealed class RecursosOpcionais(IOptions<OpcoesNexusMeet> opcoes)
{
    /// <summary>Fase 2/3: diarização e vozes só com a opção ligada e os modelos baixados.</summary>
    public bool Diarizacao { get; } =
        opcoes.Value.Diarizacao.Ativa && SherpaDiarizador.ModelosDisponiveis(opcoes.Value.Diarizacao);
}
