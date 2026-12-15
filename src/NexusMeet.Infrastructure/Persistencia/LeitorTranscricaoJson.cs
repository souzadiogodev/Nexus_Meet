using System.Text.Json;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Exportacao;

namespace NexusMeet.Infrastructure.Persistencia;

/// <summary>Lê o transcricao.json de uma reunião, validando tudo (o arquivo vem da pasta sincronizada).</summary>
public sealed class LeitorTranscricaoJson(IRepositorioReunioes repositorio) : ILeitorTranscricao
{
    /// <summary>Limite de leitura do transcricao.json (uma reunião de 8 h fica bem abaixo disso).</summary>
    public const int TamanhoMaximoTranscricao = 50 * 1024 * 1024;

    private const int TamanhoMaximoTexto = 10_000;

    /// <summary>Lê os segmentos do transcricao.json, validando tudo (o arquivo vem da pasta sincronizada).</summary>
    public async Task<IReadOnlyList<Segmento>> LerAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        var caminho = Path.Combine(repositorio.ObterPasta(reuniao), JsonExportador.Arquivo);
        var json = await ArquivosSeguros.LerLimitadoAsync(caminho, TamanhoMaximoTranscricao, ct);
        var doc = JsonSerializer.Deserialize<TranscricaoJson>(json, MetaJson.Opcoes)
            ?? throw new InvalidDataException("transcricao.json vazio.");
        if (doc.Versao != JsonExportador.VersaoAtual || doc.ReuniaoId != reuniao.Id || doc.Segmentos is null)
        {
            throw new InvalidDataException("transcricao.json não corresponde a esta reunião.");
        }

        var segmentos = new List<Segmento>(doc.Segmentos.Count);
        foreach (var s in doc.Segmentos)
        {
            if (!Enum.TryParse<Canal>(s.Canal, ignoreCase: false, out var canal) || !Enum.IsDefined(canal)
                || !double.IsFinite(s.Inicio) || !double.IsFinite(s.Fim) || s.Inicio < 0 || s.Fim < s.Inicio
                || string.IsNullOrWhiteSpace(s.Falante) || s.Falante.Length > 20 || s.Texto is null || s.Texto.Length > TamanhoMaximoTexto)
            {
                throw new InvalidDataException("Segmento inválido no transcricao.json.");
            }

            segmentos.Add(new Segmento(TimeSpan.FromSeconds(s.Inicio), TimeSpan.FromSeconds(s.Fim), canal, s.Texto, s.Falante));
        }

        return segmentos;
    }
}
