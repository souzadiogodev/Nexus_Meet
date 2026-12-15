using System.Text.Json;

namespace NexusMeet.Infrastructure.Configuracao;

/// <summary>
/// Escolhas feitas na tela que valem só para esta máquina, como o microfone (o notebook e o PC têm
/// dispositivos diferentes). Ficam em %LOCALAPPDATA%\NexusMeet\preferencias.json, fora da pasta
/// sincronizada e do git. Um arquivo ausente ou corrompido vale como "sem preferência".
/// </summary>
public sealed class PreferenciasLocais
{
    public const int TamanhoMaximoNome = 200;
    private const int TamanhoMaximoArquivo = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string caminho;
    private readonly Lock trava = new();

    public PreferenciasLocais(string? caminho = null)
    {
        this.caminho = caminho ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusMeet", "preferencias.json");
    }

    /// <summary>
    /// Microfone escolhido na tela: null = nenhuma escolha salva (vale o appsettings.json);
    /// vazio = "Padrão do Windows"; senão, o nome do dispositivo.
    /// </summary>
    public string? Microfone
    {
        get
        {
            lock (trava)
            {
                return Ler().Microfone;
            }
        }
    }

    public void SalvarMicrofone(string? nome)
    {
        var valor = nome?.Trim() ?? string.Empty;
        if (valor.Length > TamanhoMaximoNome)
        {
            throw new ArgumentException("Nome do microfone muito longo.", nameof(nome));
        }

        lock (trava)
        {
            Gravar(Ler() with { Microfone = valor });
        }
    }

    private Dados Ler()
    {
        try
        {
            var info = new FileInfo(caminho);
            if (!info.Exists || info.Length > TamanhoMaximoArquivo)
            {
                return new Dados(null);
            }

            var dados = JsonSerializer.Deserialize<Dados>(File.ReadAllText(caminho), Json) ?? new Dados(null);
            return dados.Microfone is { Length: > TamanhoMaximoNome } ? dados with { Microfone = null } : dados;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new Dados(null);
        }
    }

    private void Gravar(Dados dados)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var temporario = caminho + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(dados, Json));
        File.Move(temporario, caminho, overwrite: true);
    }

    private sealed record Dados(string? Microfone);
}
