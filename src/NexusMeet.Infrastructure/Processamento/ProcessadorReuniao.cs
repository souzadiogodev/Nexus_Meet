using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Core.Models;
using NexusMeet.Core.Regras;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;

namespace NexusMeet.Infrastructure.Processamento;

/// <summary>Resultado de uma tentativa de processar uma reunião.</summary>
public enum ResultadoProcessamento
{
    Pronto,
    FalhaComNovaTentativa,
    Erro,
    IgnoradaAudioIncompleto,
    IgnoradaReservadaPorOutraMaquina,
    Interrompida,
}

/// <summary>
/// UC03 (processar reunião) e UC06 (recuperar após falha).
/// Logs registram só ids e contagens, nunca texto transcrito (regras de segurança).
/// </summary>
public sealed partial class ProcessadorReuniao(
    IRepositorioReunioes repositorio,
    ITranscritor transcritor,
    IAlinhador alinhador,
    IEnumerable<IExportador> exportadores,
    ICompressorAudio compressor,
    IOptions<OpcoesNexusMeet> opcoes,
    TimeProvider relogio,
    ILogger<ProcessadorReuniao> log,
    IDiarizador? diarizador = null)
{
    private const string NomeAudio = "audio.wav";
    private readonly OpcoesNexusMeet config = opcoes.Value;
    private readonly IReadOnlyList<IExportador> exportadoresLista = [.. exportadores];

    private string Maquina => config.MaquinaEfetiva;

    private TimeSpan Expiracao => TimeSpan.FromHours(config.Processamento.RetomarProcessandoAposHoras);

    /// <summary>Reuniões que esta máquina pode processar agora, da mais antiga para a mais nova.</summary>
    public async Task<IReadOnlyList<Reuniao>> ListarPendentesAsync(CancellationToken ct)
    {
        var agora = relogio.GetLocalNow();
        var todas = await repositorio.ListarAsync(null, ct);
        return [.. todas.Where(r => r.PodeSerReservada(agora, Expiracao)).OrderBy(r => r.Estado.Inicio)];
    }

    /// <summary>Processa uma reunião do começo ao fim (RN09–RN16).</summary>
    public async Task<ResultadoProcessamento> ProcessarAsync(Reuniao reuniao, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reuniao);
        var pasta = repositorio.ObterPasta(reuniao);
        var audio = Path.Combine(pasta, reuniao.Estado.Audio?.Arquivo ?? NomeAudio);

        // RN09: só processa se o áudio local confere com o meta.json (sync completo)
        if (!await AudioIntegroAsync(reuniao, audio, ct))
        {
            LogAudioIncompleto(log, reuniao.Id);
            return ResultadoProcessamento.IgnoradaAudioIncompleto;
        }

        var reservada = await ReservarAsync(reuniao, ct);
        if (reservada is null)
        {
            LogReservadaPorOutra(log, reuniao.Id);
            return ResultadoProcessamento.IgnoradaReservadaPorOutraMaquina;
        }

        try
        {
            // Áudio já comprimido (reprocessamento): lê de uma cópia WAV temporária
            using var leitura = await AudioParaLeitura.AbrirAsync(audio, compressor, ct);
            var (segmentos, falantes) = await TranscreverAsync(reservada, leitura.Caminho, ct);
            await ConcluirAsync(reservada, segmentos, falantes, pasta, ct);

            if (config.Audio.ComprimirAposTranscrever && leitura.Original)
            {
                await ComprimirAsync(reservada, audio, ct);
            }

            return ResultadoProcessamento.Pronto;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await DevolverParaFilaAsync(reservada);
            return ResultadoProcessamento.Interrompida;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Fronteira do processamento: qualquer falha de uma reunião (inclusive do whisper.cpp)
            // vira tentativa registrada (RN13) e nunca derruba a fila nem as outras reuniões.
            return await RegistrarFalhaAsync(reservada, ex);
        }
    }

    /// <summary>RN10: reserva e confirma depois de uma espera, para notar outra máquina via sync. Nulo = outra máquina ficou com ela.</summary>
    private async Task<Reuniao?> ReservarAsync(Reuniao reuniao, CancellationToken ct)
    {
        reuniao.Reservar(Maquina, relogio.GetLocalNow(), Expiracao);
        await repositorio.SalvarAsync(reuniao, ct);
        if (config.Processamento.SegundosConfirmacaoReserva > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(config.Processamento.SegundosConfirmacaoReserva), relogio, ct);
        }

        var relida = await repositorio.ObterAsync(reuniao.Cliente, reuniao.Id, ct);
        return relida is { Status: StatusReuniao.Processando } && relida.Estado.Maquina == Maquina ? relida : null;
    }

    /// <summary>Transcreve os dois canais, separa os falantes e alinha (RN11–RN15).</summary>
    private async Task<(IReadOnlyList<Segmento> Segmentos, Dictionary<string, string?> Falantes)> TranscreverAsync(
        Reuniao reuniao, string audio, CancellationToken ct)
    {
        var segmentos = new List<Segmento>();
        foreach (var canal in new[] { Canal.Microfone, Canal.Sistema })
        {
            segmentos.AddRange(await transcritor.TranscreverAsync(audio, canal, ct));
        }

        var diarizacao = await DiarizarAsync(reuniao, audio, ct);
        var alinhados = alinhador.Alinhar(segmentos, diarizacao.Trechos);
        var falantes = MontarFalantes(reuniao, alinhados);

        // Vozes cadastradas: preenche só quem ainda não tem nome (não sobrescreve o que o usuário definiu)
        foreach (var (id, nome) in diarizacao.NomesReconhecidos)
        {
            if (falantes.TryGetValue(id, out var atual) && atual is null)
            {
                falantes[id] = nome;
            }
        }

        return (alinhados, falantes);
    }

    /// <summary>RN16: marca Pronto antes de exportar, para o modelo e os falantes saírem nos arquivos.</summary>
    private async Task ConcluirAsync(
        Reuniao reuniao, IReadOnlyList<Segmento> segmentos, Dictionary<string, string?> falantes, string pasta, CancellationToken ct)
    {
        reuniao.MarcarPronto(transcritor.Modelo, falantes);
        foreach (var exportador in exportadoresLista)
        {
            await exportador.ExportarAsync(reuniao, segmentos, pasta, ct);
        }

        await repositorio.SalvarAsync(reuniao, ct);
        LogPronto(log, reuniao.Id, segmentos.Count);
    }

    /// <summary>App fechando: devolve para a fila (RN18) sem contar como falha.</summary>
    private async Task DevolverParaFilaAsync(Reuniao reuniao)
    {
        var atual = await repositorio.ObterAsync(reuniao.Cliente, reuniao.Id, CancellationToken.None) ?? reuniao;
        if (atual.Status == StatusReuniao.Processando)
        {
            atual.RecuperarProcessamento();
            await repositorio.SalvarAsync(atual, CancellationToken.None);
        }
    }

    /// <summary>RN13: registra a tentativa. A mensagem vai para o meta.json sem caminhos pessoais; o log só leva o tipo.</summary>
    private async Task<ResultadoProcessamento> RegistrarFalhaAsync(Reuniao reuniao, Exception ex)
    {
        var atual = await repositorio.ObterAsync(reuniao.Cliente, reuniao.Id, CancellationToken.None) ?? reuniao;
        if (atual.Status != StatusReuniao.Processando)
        {
            atual = reuniao;
        }

        atual.RegistrarFalha(MensagemSegura(ex), config.Processamento.MaxTentativas);
        await repositorio.SalvarAsync(atual, CancellationToken.None);
        LogFalha(log, reuniao.Id, ex.GetType().Name, atual.Estado.Tentativas);
        return atual.Status == StatusReuniao.Erro ? ResultadoProcessamento.Erro : ResultadoProcessamento.FalhaComNovaTentativa;
    }

    /// <summary>UC06: ao abrir o app, recupera reuniões desta máquina presas em Gravando ou Processando (RN17, RN18).</summary>
    public async Task<int> RecuperarAsync(CancellationToken ct)
    {
        var recuperadas = 0;
        foreach (var reuniao in await repositorio.ListarAsync(null, ct))
        {
            if (reuniao.Status == StatusReuniao.Gravando && reuniao.Estado.MaquinaGravacao == Maquina)
            {
                await RecuperarGravacaoAsync(reuniao, ct);
                recuperadas++;
            }
            else if (reuniao.Status == StatusReuniao.Processando && reuniao.Estado.Maquina == Maquina)
            {
                reuniao.RecuperarProcessamento();
                await repositorio.SalvarAsync(reuniao, ct);
                recuperadas++;
            }
        }

        if (recuperadas > 0)
        {
            LogRecuperadas(log, recuperadas);
        }

        return recuperadas;
    }

    private async Task RecuperarGravacaoAsync(Reuniao reuniao, CancellationToken ct)
    {
        var audio = Path.Combine(repositorio.ObterPasta(reuniao), NomeAudio);
        try
        {
            if (!File.Exists(audio))
            {
                throw new InvalidDataException("arquivo de áudio não encontrado");
            }

            var duracao = ArquivoWav.RepararCabecalho(audio);
            if (duracao <= TimeSpan.Zero)
            {
                throw new InvalidDataException("áudio vazio");
            }

            var info = await ArquivoWav.CalcularInfoAsync(audio, ct);
            reuniao.MarcarGravado(info, duracao, TipoReuniao.Online);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            reuniao.MarcarAudioCorrompido(ex.Message);
        }

        await repositorio.SalvarAsync(reuniao, ct);
    }

    /// <summary>
    /// RN23: troca o WAV pelo Opus. Ordem segura: grava o .opus, registra no meta e só então apaga o WAV.
    /// É um extra: se falhar, a reunião continua pronta com o WAV.
    /// </summary>
    private async Task ComprimirAsync(Reuniao reuniao, string wav, CancellationToken ct)
    {
        var opus = Path.ChangeExtension(wav, compressor.Extensao);
        var parcial = opus + ".tmp";
        try
        {
            await compressor.ComprimirAsync(wav, parcial, ct);
            File.Move(parcial, opus, overwrite: true);
            var info = await ArquivoWav.CalcularInfoAsync(opus, ct);
            reuniao.SubstituirAudio(info);
            await repositorio.SalvarAsync(reuniao, ct);
            File.Delete(wav);
            LogComprimido(log, reuniao.Id);
        }
        catch (OperationCanceledException)
        {
            File.Delete(parcial); // ao fechar o app: o WAV continua valendo
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            File.Delete(parcial);
            LogCompressaoFalhou(log, reuniao.Id, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Fase 2: separa os falantes do canal 2 em reuniões online. É um extra: se falhar,
    /// a transcrição segue com "Outros" em vez de perder a reunião.
    /// </summary>
    private async Task<ResultadoDiarizacao> DiarizarAsync(Reuniao reuniao, string audio, CancellationToken ct)
    {
        if (diarizador is null || reuniao.Estado.Tipo != TipoReuniao.Online)
        {
            return ResultadoDiarizacao.Vazio;
        }

        try
        {
            return await diarizador.DiarizarAsync(audio, Canal.Sistema, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            LogDiarizacaoFalhou(log, reuniao.Id, ex.GetType().Name);
            return ResultadoDiarizacao.Vazio;
        }
    }

    /// <summary>Remove caminhos com nome de usuário da mensagem (o meta.json vai para a nuvem do sync).</summary>
    internal string MensagemSegura(Exception ex)
    {
        var texto = ex.Message;
        foreach (var (caminho, rotulo) in new[]
        {
            (config.PastaRaiz, "<PastaRaiz>"),
            (Path.GetTempPath(), "%TEMP%"),
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"),
        })
        {
            if (!string.IsNullOrWhiteSpace(caminho))
            {
                texto = texto.Replace(Path.TrimEndingDirectorySeparator(caminho), rotulo, StringComparison.OrdinalIgnoreCase);
            }
        }

        return texto;
    }

    /// <summary>Libera memória pesada (modelo) quando a fila fica ociosa.</summary>
    public void LiberarRecursos() => transcritor.LiberarRecursos();

    private static async Task<bool> AudioIntegroAsync(Reuniao reuniao, string caminho, CancellationToken ct)
    {
        var esperado = reuniao.Estado.Audio;
        if (esperado?.Arquivo is null || !File.Exists(caminho) || new FileInfo(caminho).Length != esperado.Bytes)
        {
            return false;
        }

        var atual = await ArquivoWav.CalcularInfoAsync(caminho, ct);
        return string.Equals(atual.Sha256, esperado.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Mantém nomes já definidos (ex.: renomeados na Fase 2) e acrescenta os falantes novos.</summary>
    private Dictionary<string, string?> MontarFalantes(Reuniao reuniao, IReadOnlyList<Segmento> segmentos)
    {
        var falantes = new Dictionary<string, string?>(reuniao.Estado.Falantes);
        foreach (var id in segmentos.Select(s => s.FalanteId ?? Falantes.Outros).Distinct())
        {
            if (!falantes.ContainsKey(id))
            {
                falantes[id] = id == Falantes.Microfone && !string.IsNullOrWhiteSpace(config.NomeUsuario) ? config.NomeUsuario.Trim() : null;
            }
        }

        return falantes;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reunião {Id}: áudio incompleto ou divergente, aguardando sync")]
    private static partial void LogAudioIncompleto(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reunião {Id}: reservada por outra máquina, ignorada")]
    private static partial void LogReservadaPorOutra(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reunião {Id}: pronta ({Segmentos} segmentos)")]
    private static partial void LogPronto(ILogger logger, string id, int segmentos);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reunião {Id}: falha {Tipo} (tentativa {Tentativa})")]
    private static partial void LogFalha(ILogger logger, string id, string tipo, int tentativa);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Quantidade} reunião(ões) recuperada(s) após falha")]
    private static partial void LogRecuperadas(ILogger logger, int quantidade);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Diarização da reunião {Id} falhou ({Tipo}); segue sem separar falantes")]
    private static partial void LogDiarizacaoFalhou(ILogger logger, string id, string tipo);

    [LoggerMessage(Level = LogLevel.Information, Message = "Áudio da reunião {Id} comprimido para Opus")]
    private static partial void LogComprimido(ILogger logger, string id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Compressão da reunião {Id} falhou ({Tipo}); mantido o WAV")]
    private static partial void LogCompressaoFalhou(ILogger logger, string id, string tipo);
}
