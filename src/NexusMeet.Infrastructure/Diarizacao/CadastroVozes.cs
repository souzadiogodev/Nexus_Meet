using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Audio;

namespace NexusMeet.Infrastructure.Diarizacao;

/// <summary>
/// Cadastra a voz de um falante a partir de uma reunião pronta (Fase 3). Exige consentimento (RN24).
/// Nas próximas reuniões, quem tiver voz parecida recebe o nome automaticamente.
/// </summary>
public sealed partial class CadastroVozes(
    IRepositorioReunioes repositorio,
    ILeitorTranscricao leitor,
    SherpaDiarizador diarizador,
    RepositorioVozes vozes,
    ICompressorAudio compressor,
    ILogger<CadastroVozes> log)
{
    public async Task CadastrarAsync(Reuniao reuniao, string falanteId, string nome, bool consentimento, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        var nomeValido = RepositorioVozes.ValidarNome(nome);
        if (!consentimento)
        {
            throw new RegraNegocioException("RN24", "É preciso o consentimento da pessoa para guardar a impressão de voz.");
        }

        if (reuniao.Estado.Audio?.Arquivo is not { } arquivo)
        {
            throw new RegraNegocioException("RN20", "O áudio desta reunião já foi apagado pela retenção.");
        }

        var trechos = (await leitor.LerAsync(reuniao, ct))
            .Where(s => s.FalanteId == falanteId && s.Canal == Canal.Sistema)
            .Select(s => (s.Inicio, s.Fim))
            .ToList();

        using var audio = await AudioParaLeitura.AbrirAsync(Path.Combine(repositorio.ObterPasta(reuniao), arquivo), compressor, ct);
        var impressao = await diarizador.CalcularImpressaoAsync(audio.Caminho, Canal.Sistema, trechos, ct);
        vozes.Salvar(new VozCadastrada(nomeValido, impressao, diarizador.ModeloImpressao, DateTimeOffset.Now), consentimento);
        LogCadastrada(log, reuniao.Id); // sem o nome da pessoa no log
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Voz cadastrada a partir da reunião {Id}")]
    private static partial void LogCadastrada(ILogger logger, string id);
}
