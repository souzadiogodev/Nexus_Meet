namespace NexusMeet.Infrastructure.Configuracao;

/// <summary>Seção "NexusMeet" do appsettings.json (ver docs/ARQUITETURA.md).</summary>
public sealed class OpcoesNexusMeet
{
    public const string Secao = "NexusMeet";

    /// <summary>Pasta onde fica "Reunioes/". Obrigatória.</summary>
    public string PastaRaiz { get; set; } = string.Empty;

    /// <summary>Identificação desta máquina no meta.json; vazio usa o nome do computador.</summary>
    public string? NomeMaquina { get; set; }

    /// <summary>Nome efetivo da máquina (minúsculas).</summary>
    public string MaquinaEfetiva => (string.IsNullOrWhiteSpace(NomeMaquina) ? Environment.MachineName : NomeMaquina.Trim()).ToLowerInvariant();

    /// <summary>Nome do usuário desta máquina (canal 1).</summary>
    public string? NomeUsuario { get; set; }

    public string PastaModelos { get; set; } = "models";

    public List<string> Clientes { get; set; } = [];

    public OpcoesAudio Audio { get; set; } = new();

    public OpcoesWhisper Whisper { get; set; } = new();

    public OpcoesDiarizacao Diarizacao { get; set; } = new();

    public OpcoesProcessamento Processamento { get; set; } = new();

    public OpcoesAta Ata { get; set; } = new();

    public OpcoesRetencao Retencao { get; set; } = new();

    public OpcoesVideo Video { get; set; } = new();
}

public sealed class OpcoesAudio
{
    /// <summary>Parte do nome do microfone; vazio usa o microfone de comunicação padrão do Windows.</summary>
    public string? DispositivoMicrofone { get; set; }

    /// <summary>Grava o áudio do sistema no canal 2 (desligue para reunião só presencial).</summary>
    public bool GravarSistema { get; set; } = true;

    /// <summary>Encerra sozinho depois disso (gravação esquecida). WAV tem limite de 4 GB ≈ 17 h.</summary>
    public int MaxHorasGravacao { get; set; } = 8;

    /// <summary>RN27: avisa quando os dois canais ficam em silêncio por esse tempo (0 desliga).</summary>
    public int MinutosSilencioAviso { get; set; } = 10;

    /// <summary>RN27: para e salva a gravação depois desse tempo de silêncio (0 desliga). O áudio fica salvo.</summary>
    public int MinutosSilencioParar { get; set; } = 30;

    /// <summary>RN27: lembra que está gravando a partir dessa duração e depois a cada hora (0 desliga).</summary>
    public int HorasLembreteGravacao { get; set; } = 2;

    /// <summary>Encerra sozinho se o disco ficar com menos que isso livre.</summary>
    public int MinimoEspacoLivreMb { get; set; } = 500;

    /// <summary>Depois de transcrever, troca o WAV (~230 MB/h) por Opus (~15 MB/h). Opcional (RN23).</summary>
    public bool ComprimirAposTranscrever { get; set; }

    /// <summary>Qualidade do Opus em estéreo (16–64 kbps).</summary>
    public int KbpsOpus { get; set; } = 32;
}

public sealed class OpcoesWhisper
{
    public string Modelo { get; set; } = "models/ggml-medium.bin";

    public string Idioma { get; set; } = "pt";

    public bool UsarGpu { get; set; }

    /// <summary>SHA-256 esperado do modelo; se informado, o modelo é conferido ao carregar.</summary>
    public string? Sha256 { get; set; }

    /// <summary>Threads da CPU; 0 usa todos os núcleos lógicos.</summary>
    public int Threads { get; set; }

    /// <summary>Segmentos com probabilidade de "sem fala" acima disso são descartados.</summary>
    public float LimiteSemFala { get; set; } = 0.6f;

    /// <summary>Tamanho dos blocos enviados ao Whisper (1–30 min). Limita a memória usada.</summary>
    public int MinutosPorBloco { get; set; } = 10;

    /// <summary>Hipóteses do beam search (1–8). 1 = greedy, que pode entrar em loop de repetição (Fase 0).</summary>
    public int TamanhoFeixe { get; set; } = Transcricao.DecodificacaoWhisper.FeixePadrao;
}

/// <summary>Fase 2: quem está falando no canal do sistema (sherpa-onnx).</summary>
public sealed class OpcoesDiarizacao
{
    /// <summary>Liga a diarização (só tem efeito se os modelos existirem).</summary>
    public bool Ativa { get; set; } = true;

    public string ModeloSegmentacao { get; set; } = "models/pyannote-segmentation-3-0.onnx";

    public string ModeloEmbedding { get; set; } = "models/3dspeaker-eres2net-base.onnx";

    public string? Sha256Segmentacao { get; set; }

    public string? Sha256Embedding { get; set; }

    /// <summary>0 = descobrir sozinho; informe se souber quantas pessoas falam do outro lado.</summary>
    public int NumeroFalantes { get; set; }

    /// <summary>Agrupamento dentro do bloco (menor = mais falantes).</summary>
    public float LimiarAgrupamento { get; set; } = 0.5f;

    /// <summary>Similaridade de voz (0–1) para considerar o mesmo falante em blocos diferentes.</summary>
    public float LimiarMesmoFalante { get; set; } = 0.55f;

    /// <summary>Similaridade mínima (0–1) para dar o nome de uma voz cadastrada a um falante.</summary>
    public float LimiarReconhecimento { get; set; } = 0.6f;

    /// <summary>Tamanho dos blocos (1–30 min). Limita a memória (20 min ≈ 77 MB).</summary>
    public int MinutosPorBloco { get; set; } = 20;

    public int Threads { get; set; }
}

/// <summary>
/// Fase 3: ata automática via API do Claude. <b>Desligada por padrão</b>: ligar envia o texto
/// (nunca o áudio) das reuniões para a Anthropic (RN25). A credencial não fica aqui: vem do
/// <c>ant auth login</c> ou da variável de ambiente ANTHROPIC_API_KEY.
/// </summary>
public sealed class OpcoesAta
{
    public bool Ativa { get; set; }

    /// <summary>Gerar sozinha ao terminar a transcrição (senão, só pelo menu da reunião).</summary>
    public bool GerarAoTranscrever { get; set; } = true;

    public string Modelo { get; set; } = "claude-opus-5-5";

    /// <summary>Reuniões maiores que isso não são enviadas (nada é cortado em silêncio).</summary>
    public int MaxCaracteres { get; set; } = 600_000;
}

public sealed class OpcoesProcessamento
{
    public bool AutoProcessar { get; set; } = true;

    public int MaxTentativas { get; set; } = 3;

    public int RetomarProcessandoAposHoras { get; set; } = 6;

    /// <summary>Espera após reservar e antes de começar, para detectar outra máquina pelo sync (docs/MULTI-MAQUINA.md).</summary>
    public int SegundosConfirmacaoReserva { get; set; } = 60;

    /// <summary>Intervalo entre verificações da fila quando nada a acorda.</summary>
    public int SegundosEntreVerificacoes { get; set; } = 30;
}

public sealed class OpcoesRetencao
{
    public int ApagarAudioAposDias { get; set; } = 90;
}

/// <summary>
/// Fase 4: vídeo da janela da chamada. Cada reunião começa <b>sem</b> vídeo; o usuário liga e desliga na tela.
/// O vídeo fica só nesta máquina, fora da PastaRaiz (que pode ser sincronizada), e nunca sai dela (RN26).
/// Padrões medidos no notebook: H.264 720p 5 fps ≈ 165–213 MB/h.
/// </summary>
public sealed class OpcoesVideo
{
    /// <summary>Mostra os controles de vídeo na tela. Desligar esconde o recurso.</summary>
    public bool Ativo { get; set; } = true;

    /// <summary>Pasta dos vídeos; vazio usa %LOCALAPPDATA%\NexusMeet\videos. Nunca dentro da PastaRaiz.</summary>
    public string? Pasta { get; set; }

    /// <summary>Quadros por segundo (1–30). Reunião é quase tudo slide e rosto parado.</summary>
    public int Fps { get; set; } = 5;

    /// <summary>Altura máxima (240–1080); a proporção da janela é mantida.</summary>
    public int AlturaMaxima { get; set; } = 720;

    /// <summary>Taxa do encoder H.264 (100–8000 kbps).</summary>
    public int Kbps { get; set; } = 500;

    /// <summary>Apaga os vídeos de reuniões com mais de tantos dias. 0 desliga.</summary>
    public int ApagarAposDias { get; set; } = 30;

    /// <summary>Espaço máximo de todos os vídeos juntos; acima disso os mais antigos são apagados. 0 desliga.</summary>
    public int LimiteGb { get; set; } = 20;

    /// <summary>O vídeo para sozinho (o áudio continua) se o disco ficar com menos que isso livre.</summary>
    public int MinimoEspacoLivreMb { get; set; } = 2000;
}
