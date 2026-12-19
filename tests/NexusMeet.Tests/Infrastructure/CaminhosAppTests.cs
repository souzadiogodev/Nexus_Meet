using NexusMeet.Infrastructure.Comum;

namespace NexusMeet.Tests.Infrastructure;

/// <summary>Onde o app acha os modelos: ao lado do executável ou, rodando do código-fonte, no models/ do repositório.</summary>
public sealed class CaminhosAppTests : IDisposable
{
    private readonly string raiz = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexusmeet-caminhos-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(raiz, recursive: true);

    private string Exe() => Directory.CreateDirectory(Path.Combine(raiz, "src", "NexusMeet.App", "bin", "Release", "net10.0-windows10.0.22621.0")).FullName;

    private static string Criar(string pasta, string relativo)
    {
        var caminho = Path.Combine(pasta, relativo);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        File.WriteAllText(caminho, "modelo");
        return Path.GetFullPath(caminho);
    }

    [Fact]
    public void Prefere_o_modelo_ao_lado_do_executavel()
    {
        var exe = Exe();
        var aoLado = Criar(exe, Path.Combine("models", "ggml-medium.bin"));
        Criar(raiz, Path.Combine("models", "ggml-medium.bin"));

        Assert.Equal(aoLado, CaminhosApp.ResolverModelo("models/ggml-medium.bin", exe));
    }

    [Fact]
    public void Acha_o_models_da_raiz_do_repositorio_quando_roda_do_codigo_fonte()
    {
        var exe = Exe();
        var noRepositorio = Criar(raiz, Path.Combine("models", "ggml-medium.bin"));

        Assert.Equal(noRepositorio, CaminhosApp.ResolverModelo("models/ggml-medium.bin", exe));
    }

    [Fact]
    public void Sem_modelo_em_lugar_nenhum_devolve_o_caminho_ao_lado_do_executavel()
    {
        var exe = Exe();

        Assert.Equal(Path.GetFullPath(Path.Combine(exe, "models", "ggml-medium.bin")), CaminhosApp.ResolverModelo("models/ggml-medium.bin", exe));
    }

    [Fact]
    public void Nao_procura_alem_do_limite_de_pastas()
    {
        var fundo = Directory.CreateDirectory(Path.Combine(raiz, "a", "b", "c", "d", "e", "f", "g")).FullName;
        Criar(raiz, Path.Combine("models", "x.bin"));

        Assert.Equal(Path.GetFullPath(Path.Combine(fundo, "models", "x.bin")), CaminhosApp.ResolverModelo("models/x.bin", fundo));
    }

    [Fact]
    public void Caminho_absoluto_volta_igual()
    {
        var absoluto = Path.Combine(raiz, "outro", "modelo.bin");

        Assert.Equal(absoluto, CaminhosApp.ResolverModelo(absoluto, Exe()));
    }
}
