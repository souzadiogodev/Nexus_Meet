using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Transcricao;


namespace NexusMeet.Tests.Infrastructure;

public sealed class AudioTests : IDisposable
{
    private readonly string pasta = Directory.CreateTempSubdirectory("nexusmeet-audio-").FullName;
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(pasta, recursive: true);

    /// <summary>Fonte falsa: entrega um valor fixo até um limite, depois "some" (como o loopback no silêncio).</summary>
    private sealed class FonteFalsa(float valor, long limite) : IFonteAmostras
    {
        private long entregues;

        public int Ler(Span<float> destino)
        {
            var n = (int)Math.Min(destino.Length, limite - entregues);
            destino[..n].Fill(valor);
            entregues += n;
            return n;
        }
    }

    [Fact]
    public void Escritor_preenche_com_silencio_o_que_a_fonte_nao_entregou()
    {
        using var destino = new MemoryStream();
        var escritor = new EscritorSincronizado(new FonteFalsa(0.5f, long.MaxValue), new FonteFalsa(0.5f, 8_000), destino);

        escritor.AvancarAte(32_000); // 2 s

        Assert.Equal(32_000, escritor.AmostrasEscritas);
        Assert.Equal(32_000 * 4, destino.Length);       // estéreo 16 bits: canais alinhados
        Assert.Equal(0, escritor.PreenchidoMicrofone);
        Assert.Equal(24_000, escritor.PreenchidoSistema); // 1,5 s sem dados do loopback
        Assert.Equal(5, escritor.JanelasSistemaComSom);   // 0,5 s com som = 5 janelas de 100 ms
    }

    [Fact]
    public void Escritor_sem_canal_do_sistema_grava_silencio_no_canal_2()
    {
        using var destino = new MemoryStream();
        var escritor = new EscritorSincronizado(new FonteFalsa(0.25f, long.MaxValue), null, destino);

        escritor.AvancarAte(1_600);

        var bytes = destino.ToArray();
        Assert.NotEqual(0, BitConverter.ToInt16(bytes, 0)); // canal 1
        Assert.Equal(0, BitConverter.ToInt16(bytes, 2));    // canal 2
        Assert.Equal(0, escritor.JanelasSistemaComSom);
    }

    [Fact]
    public async Task Repara_wav_interrompido_RN17()
    {
        var caminho = Path.Combine(pasta, "audio.wav");
        CriarWav(caminho, segundos: 3, tomCanal1: true, tomCanal2: false);

        // Simula queda de energia: o cabeçalho ficou com os tamanhos zerados
        await using (var f = new FileStream(caminho, FileMode.Open, FileAccess.Write))
        {
            f.Position = 4;
            f.Write(new byte[4]);
            f.Position = 40;
            f.Write(new byte[4]);
        }

        var duracao = ArquivoWav.RepararCabecalho(caminho);

        Assert.Equal(3, duracao.TotalSeconds, precision: 2);
        using var leitor = new WaveFileReader(caminho);
        Assert.Equal(3, leitor.TotalTime.TotalSeconds, precision: 2);
    }

    [Fact]
    public async Task Reparo_recusa_arquivo_que_nao_e_wav()
    {
        var caminho = Path.Combine(pasta, "falso.wav");
        await File.WriteAllBytesAsync(caminho, new byte[100], ct);
        Assert.Throws<InvalidDataException>(() => ArquivoWav.RepararCabecalho(caminho));
    }

    [Fact]
    public async Task InfoAudio_tem_tamanho_e_sha256()
    {
        var caminho = Path.Combine(pasta, "audio.wav");
        CriarWav(caminho, 1, true, false);

        var info = await ArquivoWav.CalcularInfoAsync(caminho, ct);

        Assert.Equal("audio.wav", info.Arquivo);
        Assert.Equal(new FileInfo(caminho).Length, info.Bytes);
        Assert.Equal(64, info.Sha256.Length);
    }

    [Fact]
    public void Blocos_cobrem_todo_o_audio_e_marcam_canal_em_silencio()
    {
        var caminho = Path.Combine(pasta, "audio.wav");
        CriarWav(caminho, 5, tomCanal1: true, tomCanal2: false);
        var temp = Directory.CreateDirectory(Path.Combine(pasta, "tmp")).FullName;

        var canal1 = ConversorAudio.DividirEmBlocos(caminho, 1, temp, TimeSpan.FromSeconds(2)).ToList();
        var canal2 = ConversorAudio.DividirEmBlocos(caminho, 2, temp, TimeSpan.FromSeconds(2)).ToList();

        Assert.Equal(3, canal1.Count);                       // 2 s + 2 s + 1 s
        Assert.Equal(TimeSpan.Zero, canal1[0].Inicio);
        Assert.Equal(4, canal1[2].Inicio.TotalSeconds, precision: 2);
        Assert.Equal(5, canal1.Sum(b => b.Duracao.TotalSeconds), precision: 2);
        Assert.All(canal1, b => Assert.True(b.TemSom));
        Assert.All(canal2, b => Assert.False(b.TemSom));
        Assert.All(canal1, b => Assert.True(File.Exists(b.Arquivo)));
    }

    [Fact]
    public void Divisao_em_blocos_usa_memoria_limitada()
    {
        // 30 min estéreo (≈ 115 MB em disco). Converter tudo para memória alocaria > 100 MB;
        // em blocos, a alocação total precisa ficar pequena e não crescer com a duração.
        var caminho = Path.Combine(pasta, "longo.wav");
        using (var escritor = new WaveFileWriter(caminho, new WaveFormat(16_000, 16, 2)))
        {
            var bloco = new byte[16_000 * 4];
            for (var i = 0; i < bloco.Length; i += 2)
            {
                bloco[i] = (byte)(i % 251);
            }

            for (var s = 0; s < 30 * 60; s++)
            {
                escritor.Write(bloco, 0, bloco.Length);
            }
        }

        var temp = Directory.CreateDirectory(Path.Combine(pasta, "tmp3")).FullName;
        var antes = GC.GetAllocatedBytesForCurrentThread();
        var total = TimeSpan.Zero;
        foreach (var b in ConversorAudio.DividirEmBlocos(caminho, 1, temp, TimeSpan.FromMinutes(10)))
        {
            total += b.Duracao;
            File.Delete(b.Arquivo);
        }

        var alocado = GC.GetAllocatedBytesForCurrentThread() - antes;
        Assert.Equal(30, total.TotalMinutes, precision: 1);
        Assert.True(alocado < 20 * 1024 * 1024, $"Alocou {alocado / 1024 / 1024} MB");
        Assert.Empty(Directory.GetFiles(temp));
    }

    [Fact]
    public async Task Opus_ida_e_volta_preserva_duracao_e_canais()
    {
        var wav = Path.Combine(pasta, "original.wav");
        CriarWav(wav, 10, tomCanal1: true, tomCanal2: false);
        var opus = Path.Combine(pasta, "audio.opus");
        var volta = Path.Combine(pasta, "volta.wav");

        await new CompressorOpus(24).ComprimirAsync(wav, opus, ct);
        await new CompressorOpus().DescomprimirAsync(opus, volta, ct);

        Assert.True(new FileInfo(opus).Length < new FileInfo(wav).Length / 8, "Opus deveria ser bem menor que o WAV");
        using var leitor = new WaveFileReader(volta);
        Assert.Equal(16_000, leitor.WaveFormat.SampleRate);
        Assert.Equal(2, leitor.WaveFormat.Channels);
        Assert.Equal(10, leitor.TotalTime.TotalSeconds, precision: 0);

        // O som continua só no canal 1 (a separação dos canais é a base de tudo: RN06)
        var amostras = leitor.ToSampleProvider();
        var buffer = new float[32_000];
        double e1 = 0, e2 = 0;
        int n;
        while ((n = amostras.Read(buffer.AsSpan())) > 0)
        {
            for (var i = 0; i + 1 < n; i += 2)
            {
                e1 += buffer[i] * buffer[i];
                e2 += buffer[i + 1] * buffer[i + 1];
            }
        }

        Assert.True(e1 > 100 * (e2 + 1e-9), $"canal1={e1} canal2={e2}");
    }

    [Fact]
    public async Task Opus_corrompido_da_erro_claro()
    {
        var opus = Path.Combine(pasta, "ruim.opus");
        await File.WriteAllBytesAsync(opus, new byte[1000], ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => new CompressorOpus().DescomprimirAsync(opus, Path.Combine(pasta, "x.wav"), ct));
    }

    [Fact]
    public void Bloco_corta_no_silencio_para_nao_partir_palavras()
    {
        // 3 s de som, 1 s de silêncio, 3 s de som; blocos de até 4 s
        var caminho = Path.Combine(pasta, "fala.wav");
        using (var escritor = new WaveFileWriter(caminho, new WaveFormat(16_000, 16, 1)))
        {
            for (var i = 0; i < 16_000 * 7; i++)
            {
                var silencio = i is >= 48_000 and < 64_000;
                escritor.WriteSample(silencio ? 0 : (float)Math.Sin(2 * Math.PI * 440 * i / 16_000) * 0.25f);
            }
        }

        var temp = Directory.CreateDirectory(Path.Combine(pasta, "tmp2")).FullName;
        var blocos = ConversorAudio.DividirEmBlocos(caminho, null, temp, TimeSpan.FromSeconds(4)).ToList();

        // O primeiro corte cai dentro do silêncio (entre 3 s e 4 s), não no meio da fala
        Assert.InRange(blocos[0].Duracao.TotalSeconds, 3.0, 4.0);
        Assert.Equal(7, blocos.Sum(b => b.Duracao.TotalSeconds), precision: 2);
    }

    [Fact]
    public async Task Transcritor_sem_modelo_da_mensagem_clara()
    {
        var caminho = Path.Combine(pasta, "audio.wav");
        CriarWav(caminho, 1, true, false);
        using var transcritor = new WhisperTranscritor(
            Options.Create(new OpcoesNexusMeet { Whisper = { Modelo = Path.Combine(pasta, "nao-existe.bin") } }),
            NullLogger<WhisperTranscritor>.Instance);

        var ex = await Assert.ThrowsAsync<FileNotFoundException>(() => transcritor.TranscreverAsync(caminho, Canal.Microfone, ct));
        Assert.DoesNotContain(pasta, ex.Message, StringComparison.OrdinalIgnoreCase); // não expõe caminho
    }

    /// <summary>
    /// Integração com o modelo real. Roda só se existirem models/ggml-tiny.bin e a variável
    /// NEXUSMEET_AUDIO_TESTE apontando para um WAV com fala em português.
    /// </summary>
    [Fact]
    public async Task Integracao_transcreve_audio_real()
    {
        var modelo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "models", "ggml-tiny.bin"));
        var audio = Environment.GetEnvironmentVariable("NEXUSMEET_AUDIO_TESTE");
        Assert.SkipUnless(File.Exists(modelo) && File.Exists(audio), "Modelo tiny ou NEXUSMEET_AUDIO_TESTE ausente.");

        using var transcritor = new WhisperTranscritor(
            Options.Create(new OpcoesNexusMeet { Whisper = { Modelo = modelo, Sha256 = "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21" } }),
            NullLogger<WhisperTranscritor>.Instance);

        var segmentos = await transcritor.TranscreverAsync(audio!, Canal.Microfone, ct);

        Assert.NotEmpty(segmentos);
        Assert.All(segmentos, s => Assert.Equal(Canal.Microfone, s.Canal));
        Assert.Contains(segmentos, s => s.Texto.Contains("reunião", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Regressão do loop de repetição do Whisper (Fase 0, docs/RESULTADOS-NOTEBOOK.md seção 5c): em decodificação
    /// greedy, um áudio com silêncio inicial seguido de fala cortada no meio fez o Whisper repetir a mesma frase até o fim.
    /// Roda só se existirem models/ggml-medium.bin e NEXUSMEET_AUDIO_LOOP (WAV estéreo com o caso no canal 2).
    /// </summary>
    [Fact]
    public async Task Integracao_nao_entra_em_loop_de_repeticao()
    {
        var modelo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "models", "ggml-medium.bin"));
        var audio = Environment.GetEnvironmentVariable("NEXUSMEET_AUDIO_LOOP");
        Assert.SkipUnless(File.Exists(modelo) && File.Exists(audio), "Modelo medium ou NEXUSMEET_AUDIO_LOOP ausente.");

        using var transcritor = new WhisperTranscritor(
            Options.Create(new OpcoesNexusMeet { Whisper = { Modelo = modelo } }),
            NullLogger<WhisperTranscritor>.Instance);

        var segmentos = await transcritor.TranscreverAsync(audio!, Canal.Sistema, ct);

        Assert.NotEmpty(segmentos);
        Assert.True(MaiorSequenciaRepetida(segmentos) <= 2,
            $"Texto repetido em sequência {MaiorSequenciaRepetida(segmentos)} vezes:\n" + string.Join("\n", segmentos.Select(s => s.Texto)));
    }

    private static int MaiorSequenciaRepetida(IReadOnlyList<Segmento> segmentos)
    {
        int maior = segmentos.Count > 0 ? 1 : 0, atual = 1;
        for (var i = 1; i < segmentos.Count; i++)
        {
            atual = string.Equals(segmentos[i].Texto, segmentos[i - 1].Texto, StringComparison.OrdinalIgnoreCase) ? atual + 1 : 1;
            maior = Math.Max(maior, atual);
        }

        return maior;
    }

    private static void CriarWav(string caminho, int segundos, bool tomCanal1, bool tomCanal2)
    {
        using var escritor = new WaveFileWriter(caminho, new WaveFormat(16_000, 16, 2));
        for (var i = 0; i < 16_000 * segundos; i++)
        {
            var tom = (short)(Math.Sin(2 * Math.PI * 440 * i / 16_000) * 8000);
            escritor.WriteSample(tomCanal1 ? tom / 32768f : 0);
            escritor.WriteSample(tomCanal2 ? tom / 32768f : 0);
        }
    }
}
