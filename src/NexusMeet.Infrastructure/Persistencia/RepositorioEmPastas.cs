using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Comum;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Persistencia;

/// <summary>
/// Reuniões em <c>&lt;PastaRaiz&gt;/Reunioes/&lt;Cliente&gt;/&lt;Id&gt;/meta.json</c>.
/// Logs registram só identificadores, nunca títulos ou conteúdo (regras de segurança).
/// </summary>
public sealed partial class RepositorioEmPastas : IRepositorioReunioes
{
    public const string NomePastaReunioes = "Reunioes";
    public const string NomeMeta = "meta.json";
    private const long TamanhoMaximoMeta = 1024 * 1024;

    private readonly string raizReunioes;
    private readonly string maquina;
    private readonly TimeProvider relogio;
    private readonly ILogger<RepositorioEmPastas> log;

    public RepositorioEmPastas(IOptions<OpcoesNexusMeet> opcoes, TimeProvider relogio, ILogger<RepositorioEmPastas> log)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        var pastaRaiz = opcoes.Value.PastaRaiz;
        if (string.IsNullOrWhiteSpace(pastaRaiz) || !Path.IsPathFullyQualified(pastaRaiz))
        {
            throw new InvalidOperationException("Configure NexusMeet:PastaRaiz com um caminho absoluto.");
        }

        raizReunioes = Path.Combine(Path.GetFullPath(pastaRaiz), NomePastaReunioes);
        maquina = opcoes.Value.MaquinaEfetiva;
        this.relogio = relogio;
        this.log = log;
    }

    public async Task<Reuniao> CriarAsync(string cliente, string titulo, bool consentimento, CancellationToken ct)
    {
        var nomeCliente = NomesSeguros.NomeCliente(cliente);
        var tituloValido = Reuniao.ValidarTitulo(titulo);
        var pastaCliente = ArquivosSeguros.CombinarDentroDe(raizReunioes, nomeCliente);
        Directory.CreateDirectory(pastaCliente);

        var inicio = relogio.GetLocalNow();
        var id = NomesSeguros.IdReuniao(inicio, tituloValido, candidato => Directory.Exists(Path.Combine(pastaCliente, candidato)));
        var reuniao = Reuniao.Nova(id, nomeCliente, tituloValido, consentimento, maquina, inicio);

        Directory.CreateDirectory(ObterPasta(reuniao));
        await SalvarAsync(reuniao, ct);
        LogCriada(log, reuniao.Id);
        return reuniao;
    }

    public async Task<Reuniao?> ObterAsync(string cliente, string id, CancellationToken ct)
    {
        if (!NomesSeguros.IdValido(id))
        {
            return null;
        }

        var pasta = ArquivosSeguros.CombinarDentroDe(raizReunioes, NomesSeguros.NomeCliente(cliente), id);
        return await LerAsync(pasta, ct);
    }

    public async Task<IReadOnlyList<Reuniao>> ListarAsync(string? cliente, CancellationToken ct)
    {
        if (!Directory.Exists(raizReunioes))
        {
            return [];
        }

        var pastasCliente = cliente is null
            ? Directory.EnumerateDirectories(raizReunioes)
            : [ArquivosSeguros.CombinarDentroDe(raizReunioes, NomesSeguros.NomeCliente(cliente))];

        var reunioes = new List<Reuniao>();
        foreach (var pastaCliente in pastasCliente.Where(Directory.Exists))
        {
            foreach (var pasta in Directory.EnumerateDirectories(pastaCliente))
            {
                ct.ThrowIfCancellationRequested();
                if (await LerAsync(pasta, ct) is { } reuniao)
                {
                    reunioes.Add(reuniao);
                }
            }
        }

        return [.. reunioes.OrderByDescending(r => r.Estado.Inicio)];
    }

    public Task<IReadOnlyList<string>> ListarClientesAsync(CancellationToken ct)
    {
        if (!Directory.Exists(raizReunioes))
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var clientes = new List<string>();
        foreach (var pasta in Directory.EnumerateDirectories(raizReunioes))
        {
            var nome = Path.GetFileName(pasta);
            try
            {
                clientes.Add(NomesSeguros.NomeCliente(nome));
            }
            catch (RegraNegocioException)
            {
                LogPastaIgnorada(log, "cliente com nome inválido");
            }
        }

        return Task.FromResult<IReadOnlyList<string>>([.. clientes.Order(StringComparer.CurrentCultureIgnoreCase)]);
    }

    public async Task SalvarAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        var pasta = ObterPasta(reuniao);
        Directory.CreateDirectory(pasta);
        var json = JsonSerializer.Serialize(MetaJson.De(reuniao.Estado), MetaJson.Opcoes);
        await ArquivosSeguros.GravarAtomicoAsync(Path.Combine(pasta, NomeMeta), json, ct);
    }

    public string ObterPasta(Reuniao reuniao)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        return ArquivosSeguros.CombinarDentroDe(raizReunioes, reuniao.Cliente, reuniao.Id);
    }

    public Task ExcluirAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        ct.ThrowIfCancellationRequested();
        var pasta = ObterPasta(reuniao); // validada: sempre dentro da raiz
        if (Directory.Exists(pasta))
        {
            Directory.Delete(pasta, recursive: true);
        }

        return Task.CompletedTask;
    }

    private async Task<Reuniao?> LerAsync(string pasta, CancellationToken ct)
    {
        var caminhoMeta = Path.Combine(pasta, NomeMeta);
        if (!File.Exists(caminhoMeta))
        {
            return null;
        }

        try
        {
            var json = await ArquivosSeguros.LerLimitadoAsync(caminhoMeta, TamanhoMaximoMeta, ct);
            var meta = JsonSerializer.Deserialize<MetaJson>(json, MetaJson.Opcoes)
                ?? throw new InvalidDataException("meta.json vazio.");
            var reuniao = Reuniao.Restaurar(meta.ParaEstado());

            // A pasta precisa bater com o conteúdo: impede que um meta.json copiado aponte para outro lugar.
            var pastaEsperada = ObterPasta(reuniao);
            if (!string.Equals(Path.GetFullPath(pasta), pastaEsperada, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("meta.json não corresponde à pasta onde está.");
            }

            return reuniao;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or RegraNegocioException or IOException or UnauthorizedAccessException)
        {
            LogPastaIgnorada(log, ex.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reunião criada: {Id}")]
    private static partial void LogCriada(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pasta de reunião ignorada ({Motivo})")]
    private static partial void LogPastaIgnorada(ILogger logger, string motivo);
}
