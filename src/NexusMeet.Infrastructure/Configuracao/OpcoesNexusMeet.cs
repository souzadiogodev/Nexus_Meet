namespace NexusMeet.Infrastructure.Configuracao;

/// <summary>Seção "NexusMeet" do appsettings.json (ver docs/ARQUITETURA.md).</summary>
public sealed class OpcoesNexusMeet
{
    public const string Secao = "NexusMeet";

    /// <summary>Pasta onde fica "Reunioes/". Obrigatória.</summary>
    public string PastaRaiz { get; set; } = string.Empty;

    /// <summary>Nome do usuário desta máquina (canal 1).</summary>
    public string? NomeUsuario { get; set; }

    public string PastaModelos { get; set; } = "models";

    public List<string> Clientes { get; set; } = [];

    public OpcoesWhisper Whisper { get; set; } = new();

    public OpcoesProcessamento Processamento { get; set; } = new();

    public OpcoesRetencao Retencao { get; set; } = new();
}

public sealed class OpcoesWhisper
{
    public string Modelo { get; set; } = "models/ggml-small.bin";

    public string Idioma { get; set; } = "pt";

    public bool UsarGpu { get; set; }

    /// <summary>SHA-256 esperado do modelo; se informado, o modelo é conferido ao carregar.</summary>
    public string? Sha256 { get; set; }
}

public sealed class OpcoesProcessamento
{
    public bool AutoProcessar { get; set; } = true;

    public int MaxTentativas { get; set; } = 3;

    public int RetomarProcessandoAposHoras { get; set; } = 6;
}

public sealed class OpcoesRetencao
{
    public int ApagarAudioAposDias { get; set; } = 90;
}
