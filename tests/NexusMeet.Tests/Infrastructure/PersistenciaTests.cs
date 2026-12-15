using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Exportacao;
using NexusMeet.Infrastructure.Persistencia;

namespace NexusMeet.Tests.Infrastructure;

public sealed class PersistenciaTests : IDisposable
{
    private readonly string raiz = Path.Combine(Path.GetTempPath(), "nexusmeet-testes-" + Guid.NewGuid().ToString("N"));
    private readonly RepositorioEmPastas repo;
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    public PersistenciaTests()
    {
        Directory.CreateDirectory(raiz);
        repo = new RepositorioEmPastas(
            Options.Create(new OpcoesNexusMeet { PastaRaiz = raiz }),
            TimeProvider.System,
            NullLogger<RepositorioEmPastas>.Instance);
    }

    public void Dispose() => Directory.Delete(raiz, recursive: true);

    [Fact]
    public async Task Cria_lista_e_le_de_volta()
    {
        var criada = await repo.CriarAsync("Construtora Alfa", "Alinhamento RH", true, ct);

        var lida = await repo.ObterAsync("Construtora Alfa", criada.Id, ct);
        var lista = await repo.ListarAsync(null, ct);

        Assert.NotNull(lida);
        Assert.Equal(criada.Estado.Titulo, lida.Estado.Titulo);
        Assert.Equal(StatusReuniao.Gravando, lida.Status);
        Assert.Single(lista);
        Assert.Equal(["Construtora Alfa"], await repo.ListarClientesAsync(ct));
        Assert.True(File.Exists(Path.Combine(repo.ObterPasta(criada), "meta.json")));
        Assert.Empty(Directory.GetFiles(raiz, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Excluir_apaga_a_pasta_da_reuniao()
    {
        var r = await repo.CriarAsync("Construtora Alfa", "Reunião curta", true, ct);
        await File.WriteAllTextAsync(Path.Combine(repo.ObterPasta(r), "audio.wav"), "x", ct);

        await repo.ExcluirAsync(r, ct);

        Assert.False(Directory.Exists(repo.ObterPasta(r)));
        Assert.Empty(await repo.ListarAsync(null, ct));
    }

    [Fact]
    public async Task Mesmo_titulo_no_mesmo_minuto_gera_ids_diferentes()
    {
        var a = await repo.CriarAsync("NSI", "Daily", true, ct);
        var b = await repo.CriarAsync("NSI", "Daily", true, ct);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("..\\..\\Windows")]
    [InlineData("C:\\Temp")]
    public async Task Rejeita_cliente_com_path_traversal(string cliente) =>
        await Assert.ThrowsAsync<RegraNegocioException>(() => repo.CriarAsync(cliente, "Teste", true, ct));

    [Fact]
    public async Task Obter_com_id_malicioso_retorna_nulo() =>
        Assert.Null(await repo.ObterAsync("NSI", "..\\..\\segredo", ct));

    [Fact]
    public async Task Ignora_meta_corrompido_grande_ou_fora_do_lugar()
    {
        var valida = await repo.CriarAsync("NSI", "Valida", true, ct);
        var pastaCliente = Path.GetDirectoryName(repo.ObterPasta(valida))!;

        var corrompida = Directory.CreateDirectory(Path.Combine(pastaCliente, "2026-01-01_0000_corrompida"));
        await File.WriteAllTextAsync(Path.Combine(corrompida.FullName, "meta.json"), "{ isso não é json", ct);

        var grande = Directory.CreateDirectory(Path.Combine(pastaCliente, "2026-01-01_0000_grande"));
        await File.WriteAllTextAsync(Path.Combine(grande.FullName, "meta.json"), new string(' ', 2 * 1024 * 1024), ct);

        // meta.json copiado para outra pasta: o id interno não bate com o nome da pasta
        var copia = Directory.CreateDirectory(Path.Combine(pastaCliente, "2026-01-01_0000_copia"));
        File.Copy(Path.Combine(repo.ObterPasta(valida), "meta.json"), Path.Combine(copia.FullName, "meta.json"));

        var lista = await repo.ListarAsync("NSI", ct);

        Assert.Single(lista);
        Assert.Equal(valida.Id, lista[0].Id);
    }

    [Fact]
    public async Task Salva_meta_no_formato_documentado()
    {
        var r = await repo.CriarAsync("NSI", "Formato", true, ct);
        r.MarcarGravado(new InfoAudio("audio.wav", 64_000, new string('b', 64)), TimeSpan.FromSeconds(125), TipoReuniao.Presencial);
        await repo.SalvarAsync(r, ct);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(repo.ObterPasta(r), "meta.json"), ct));
        var raizJson = json.RootElement;

        Assert.Equal(1, raizJson.GetProperty("versao").GetInt32());
        Assert.Equal("Gravado", raizJson.GetProperty("status").GetString());
        Assert.Equal("presencial", raizJson.GetProperty("tipo").GetString());
        Assert.Equal(125, raizJson.GetProperty("duracaoSegundos").GetInt64());
        Assert.True(raizJson.GetProperty("consentimento").GetBoolean());
        Assert.Equal("audio.wav", raizJson.GetProperty("audio").GetProperty("arquivo").GetString());
    }

    [Fact]
    public async Task Exportadores_geram_md_e_json()
    {
        var r = await repo.CriarAsync("Construtora Alfa", "Alinhamento RH", true, ct);
        r.MarcarGravado(new InfoAudio("audio.wav", 1, new string('c', 64)), TimeSpan.FromMinutes(52), TipoReuniao.Online);
        r.Reservar("pc", DateTimeOffset.Now, TimeSpan.FromHours(6));
        r.MarcarPronto("ggml-small", new Dictionary<string, string?> { ["MIC"] = "Ana", ["OUT"] = null });
        var segmentos = new[]
        {
            new Segmento(TimeSpan.FromSeconds(72), TimeSpan.FromSeconds(78), Canal.Microfone, "Bom, a ideia hoje é *fechar* o módulo.", "MIC"),
            new Segmento(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(95), Canal.Sistema, "Antes disso <script>", "OUT"),
        };
        var pasta = repo.ObterPasta(r);

        await new MarkdownExportador().ExportarAsync(r, segmentos, pasta, ct);
        await new JsonExportador(TimeProvider.System).ExportarAsync(r, segmentos, pasta, ct);

        var md = await File.ReadAllTextAsync(Path.Combine(pasta, "transcricao.md"), ct);
        Assert.Contains("# Alinhamento RH", md, StringComparison.Ordinal);
        Assert.Contains("**Participantes:** Ana, Outros", md, StringComparison.Ordinal);
        Assert.Contains("[00:01:12] **Ana:** Bom, a ideia hoje é \\*fechar\\* o módulo.", md, StringComparison.Ordinal);
        Assert.Contains("\\<script\\>", md, StringComparison.Ordinal);
        Assert.Contains("**Duração:** 52 min", md, StringComparison.Ordinal);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(pasta, "transcricao.json"), ct));
        var segs = json.RootElement.GetProperty("segmentos");
        Assert.Equal(2, segs.GetArrayLength());
        Assert.Equal(72, segs[0].GetProperty("inicio").GetDouble());
        Assert.Equal("Microfone", segs[0].GetProperty("canal").GetString());
    }
}
