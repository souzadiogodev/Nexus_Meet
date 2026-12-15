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

    public OpcoesAudio Audio { get; set; } = new();

    public OpcoesWhisper Whisper { get; set; } = new();

    public OpcoesProcessamento Processamento { get; set; } = new();

    public OpcoesRetencao Retencao { get; set; } = new();
}

public sealed class OpcoesAudio
{
    /// <summary>Parte do nome do microfone; vazio usa o microfone de comunicação padrão do Windows.</summary>
    public string? DispositivoMicrofone { get; set; }

    /// <summary>Grava o áudio do sistema no canal 2 (desligue para reunião só presencial).</summary>
    public bool GravarSistema { get; set; } = true;
}

public sealed class OpcoesWhisper
{
    public string Modelo { get; set; } = "models/ggml-small.bin";

    public string Idioma { get; set; } = "pt";

    public bool UsarGpu { get; set; }

    /// <summary>SHA-256 esperado do modelo; se informado, o modelo é conferido ao carregar.</summary>
    public string? Sha256 { get; set; }

    /// <summary>Threads da CPU; 0 usa todos os núcleos lógicos.</summary>
    public int Threads { get; set; }

    /// <summary>Segmentos com probabilidade de "sem fala" acima disso são descartados.</summary>
    public float LimiteSemFala { get; set; } = 0.6f;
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
