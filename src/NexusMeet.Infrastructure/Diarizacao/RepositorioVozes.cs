using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NexusMeet.Core.Regras;

namespace NexusMeet.Infrastructure.Diarizacao;

/// <summary>Impressão de voz de um participante frequente, cadastrada com o consentimento dele.</summary>
public sealed record VozCadastrada(string Nome, float[] Impressao, string Modelo, DateTimeOffset CadastradaEm);

/// <summary>
/// Vozes cadastradas (Fase 3). Impressão de voz é <b>dado biométrico</b> (LGPD art. 11), por isso:
/// fica só nesta máquina (%LOCALAPPDATA%, fora da pasta sincronizada e do git), criptografada com DPAPI
/// (só este usuário do Windows lê) e pode ser apagada a qualquer momento.
/// </summary>
public sealed class RepositorioVozes
{
    public const int TamanhoMaximoNome = 60;
    private const int TamanhoMaximoArquivo = 5 * 1024 * 1024;
    private static readonly byte[] Entropia = "NexusMeet.Vozes.v1"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string caminho;
    private readonly Lock trava = new();

    public RepositorioVozes(string? caminho = null)
    {
        this.caminho = caminho ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusMeet", "vozes.dat");
    }

    public IReadOnlyList<VozCadastrada> Listar()
    {
        lock (trava)
        {
            return Ler();
        }
    }

    /// <summary>Cadastra ou substitui a voz com o mesmo nome. Exige o consentimento da pessoa.</summary>
    public void Salvar(VozCadastrada voz, bool consentimento)
    {
        ArgumentNullException.ThrowIfNull(voz);
        if (!consentimento)
        {
            throw new RegraNegocioException("RN24", "É preciso o consentimento da pessoa para guardar a impressão de voz.");
        }

        var nome = ValidarNome(voz.Nome);
        if (voz.Impressao.Length is < 64 or > 2048 || voz.Impressao.Any(v => !float.IsFinite(v)) || string.IsNullOrWhiteSpace(voz.Modelo))
        {
            throw new ArgumentException("Impressão de voz inválida.", nameof(voz));
        }

        lock (trava)
        {
            var vozes = Ler().Where(v => !string.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase)).ToList();
            vozes.Add(voz with { Nome = nome });
            Gravar(vozes);
        }
    }

    public bool Remover(string nome)
    {
        lock (trava)
        {
            var vozes = Ler().ToList();
            var removidas = vozes.RemoveAll(v => string.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase));
            if (removidas > 0)
            {
                Gravar(vozes);
            }

            return removidas > 0;
        }
    }

    public static string ValidarNome(string? nome)
    {
        var limpo = (nome ?? "").Trim();
        if (limpo.Length is 0 or > TamanhoMaximoNome || limpo.Any(char.IsControl))
        {
            throw new RegraNegocioException("RN24", $"Nome inválido (1 a {TamanhoMaximoNome} caracteres).");
        }

        return limpo;
    }

    private List<VozCadastrada> Ler()
    {
        if (!File.Exists(caminho))
        {
            return [];
        }

        var info = new FileInfo(caminho);
        if (info.Length > TamanhoMaximoArquivo)
        {
            throw new InvalidDataException("Arquivo de vozes grande demais.");
        }

        try
        {
            var aberto = ProtectedData.Unprotect(File.ReadAllBytes(caminho), Entropia, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<List<VozCadastrada>>(aberto, Json) ?? [];
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            // Copiado de outro usuário/máquina ou corrompido: não dá para ler (por desenho)
            throw new InvalidDataException("Não foi possível ler as vozes cadastradas (arquivo de outro usuário ou corrompido).", ex);
        }
    }

    private void Gravar(List<VozCadastrada> vozes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var protegido = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(vozes, Json), Entropia, DataProtectionScope.CurrentUser);
        var temporario = caminho + ".tmp";
        File.WriteAllBytes(temporario, protegido);
        File.Move(temporario, caminho, overwrite: true);
    }
}
