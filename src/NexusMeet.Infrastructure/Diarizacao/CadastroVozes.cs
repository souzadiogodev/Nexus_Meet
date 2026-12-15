using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Infrastructure.Transcricao;

namespace NexusMeet.Infrastructure.Diarizacao;

/// <summary>
/// Cadastra a voz de um falante a partir de uma reunião pronta (Fase 3). Exige consentimento (RN24).
/// Nas próximas reuniões, quem tiver voz parecida recebe o nome automaticamente.
/// </summary>
public sealed partial class CadastroVozes(
    IRepositorioReunioes repositorio,
    EditorFalantes leitor,
    SherpaDiarizador diarizador,
    RepositorioVozes vozes,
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

        var trechos = (await leitor.LerSegmentosAsync(reuniao, ct))
            .Where(s => s.FalanteId == falanteId && s.Canal == Canal.Sistema)
            .Select(s => (s.Inicio, s.Fim))
            .ToList();

        var audio = Path.Combine(repositorio.ObterPasta(reuniao), arquivo);
        string? temporario = null;
        try
        {
            if (Path.GetExtension(audio).Equals(CompressorOpus.Extensao, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(WhisperTranscritor.PastaTemporariaRaiz);
                temporario = Path.Combine(WhisperTranscritor.PastaTemporariaRaiz, Guid.NewGuid().ToString("N") + ".wav");
                await CompressorOpus.DescomprimirAsync(audio, temporario, ct);
                audio = temporario;
            }

            var impressao = await diarizador.CalcularImpressaoAsync(audio, Canal.Sistema, trechos, ct);
            vozes.Salvar(new VozCadastrada(nomeValido, impressao, diarizador.ModeloImpressao, DateTimeOffset.Now), consentimento);
            LogCadastrada(log, reuniao.Id); // sem o nome da pessoa no log
        }
        finally
        {
            if (temporario is not null)
            {
                File.Delete(temporario);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Voz cadastrada a partir da reunião {Id}")]
    private static partial void LogCadastrada(ILogger logger, string id);
}
