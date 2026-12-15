using NexusMeet.Core.Models;

namespace NexusMeet.Core.Abstractions;

/// <summary>Grava microfone (canal 1) e sistema (canal 2) em um WAV 16 kHz estéreo.</summary>
public interface IGravador : IAsyncDisposable
{
    bool Gravando { get; }

    /// <summary>
    /// Microfone da próxima gravação: nome do dispositivo (exato ou parte dele) ou null para o padrão do Windows.
    /// Não afeta uma gravação em andamento.
    /// </summary>
    string? Microfone { get; set; }

    /// <summary>Níveis de pico (0–1) de cada canal, emitidos durante a gravação.</summary>
    event EventHandler<NiveisAudio>? NiveisAlterados;

    /// <summary>
    /// A gravação parou sozinha (tempo máximo, disco quase cheio ou falha do dispositivo).
    /// A tela deve chamar <see cref="PararAsync"/> para finalizar.
    /// </summary>
    event EventHandler<string>? ParadaAutomatica;

    Task IniciarAsync(string caminhoAudio, CancellationToken ct);

    Task<ResultadoGravacao> PararAsync(CancellationToken ct);
}

public sealed record NiveisAudio(float Microfone, float Sistema);

/// <summary>Áudio finalizado (RN07) e se o canal do sistema teve som (define online/presencial).</summary>
public sealed record ResultadoGravacao(InfoAudio Audio, TimeSpan Duracao, bool SistemaTeveSom);

/// <summary>Converte um canal do áudio em segmentos com tempo.</summary>
public interface ITranscritor
{
    /// <summary>Nome do modelo, gravado no meta.json.</summary>
    string Modelo { get; }

    Task<IReadOnlyList<Segmento>> TranscreverAsync(string caminhoAudio, Canal canal, CancellationToken ct);

    /// <summary>Libera memória (ex.: o modelo) quando não há trabalho. Recarrega sob demanda.</summary>
    void LiberarRecursos();
}

/// <summary>Identifica quem falou quando (Fase 2).</summary>
public interface IDiarizador
{
    Task<ResultadoDiarizacao> DiarizarAsync(string caminhoAudio, Canal canal, CancellationToken ct);
}

/// <summary>Trechos de cada falante e, se houver vozes cadastradas, os nomes reconhecidos (id do falante → nome).</summary>
public sealed record ResultadoDiarizacao(IReadOnlyList<TrechoFalante> Trechos, IReadOnlyDictionary<string, string> NomesReconhecidos)
{
    public static ResultadoDiarizacao Vazio { get; } = new([], new Dictionary<string, string>());
}

/// <summary>
/// Fase 3 (opcional): gera a ata da reunião a partir do texto. Implementações podem enviar o texto
/// para fora da máquina; por isso o uso depende de decisão explícita do usuário (RN25).
/// </summary>
public interface IResumidor
{
    /// <summary>Ata em Markdown.</summary>
    Task<string> GerarAtaAsync(Reuniao reuniao, IReadOnlyList<Segmento> segmentos, CancellationToken ct);
}

/// <summary>Atribui falantes aos segmentos e remove ruídos (RN14, RN15).</summary>
public interface IAlinhador
{
    IReadOnlyList<Segmento> Alinhar(IReadOnlyList<Segmento> segmentos, IReadOnlyList<TrechoFalante> trechos);
}

/// <summary>Gera um arquivo de transcrição na pasta da reunião.</summary>
public interface IExportador
{
    string NomeArquivo { get; }

    Task ExportarAsync(Reuniao reuniao, IReadOnlyList<Segmento> segmentos, string pasta, CancellationToken ct);
}

/// <summary>Persistência das reuniões (pastas + meta.json).</summary>
public interface IRepositorioReunioes
{
    /// <summary>UC01: cria a pasta e o meta.json da reunião, em <see cref="StatusReuniao.Gravando"/>.</summary>
    Task<Reuniao> CriarAsync(string cliente, string titulo, bool consentimento, CancellationToken ct);

    Task<Reuniao?> ObterAsync(string cliente, string id, CancellationToken ct);

    /// <summary>Lista as reuniões, da mais recente para a mais antiga. Ignora pastas inválidas.</summary>
    Task<IReadOnlyList<Reuniao>> ListarAsync(string? cliente, CancellationToken ct);

    Task<IReadOnlyList<string>> ListarClientesAsync(CancellationToken ct);

    /// <summary>Grava o meta.json de forma atômica (RNF06).</summary>
    Task SalvarAsync(Reuniao reuniao, CancellationToken ct);

    /// <summary>Caminho absoluto da pasta da reunião, sempre dentro da pasta raiz.</summary>
    string ObterPasta(Reuniao reuniao);

    /// <summary>Apaga a pasta inteira da reunião (RN08: gravação curta; RN22: pedido de exclusão).</summary>
    Task ExcluirAsync(Reuniao reuniao, CancellationToken ct);
}

/// <summary>Lê os segmentos já transcritos de uma reunião pronta.</summary>
public interface ILeitorTranscricao
{
    Task<IReadOnlyList<Segmento>> LerAsync(Reuniao reuniao, CancellationToken ct);
}

/// <summary>Compressão do áudio da reunião (RN23) e o caminho de volta para reprocessar.</summary>
public interface ICompressorAudio
{
    /// <summary>Extensão do arquivo comprimido, com ponto (ex.: ".opus").</summary>
    string Extensao { get; }

    Task ComprimirAsync(string wav, string destino, CancellationToken ct);

    Task DescomprimirAsync(string origem, string wav, CancellationToken ct);
}
