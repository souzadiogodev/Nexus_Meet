using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NexusMeet.Core.Models;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Diarizacao;

namespace NexusMeet.Tests.Infrastructure;

public sealed class DiarizacaoTests : IDisposable
{
    private readonly string pasta = Directory.CreateTempSubdirectory("nexusmeet-diar-").FullName;
    private readonly CancellationToken ct = TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(pasta, recursive: true);

    [Fact]
    public void Similaridade_de_vozes_normalizadas()
    {
        var a = SherpaDiarizador.Normalizar([3f, 4f]);
        var b = SherpaDiarizador.Normalizar([6f, 8f]);
        var c = SherpaDiarizador.Normalizar([-4f, 3f]);

        Assert.Equal(1f, SherpaDiarizador.Cosseno(a, b), precision: 4);
        Assert.Equal(0f, SherpaDiarizador.Cosseno(a, c), precision: 4);
    }

    /// <summary>
    /// Integração com os modelos reais (pasta models/) e um diálogo de duas vozes:
    /// NEXUSMEET_DIALOGO aponta para uma pasta com fala0.wav..fala5.wav alternando as vozes A e B.
    /// O diálogo é repetido 3 vezes em blocos de 1 min, para testar a ligação dos falantes entre blocos.
    /// </summary>
    [Fact]
    public async Task Integracao_separa_duas_vozes_entre_blocos()
    {
        var modelos = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "models"));
        var opcoes = new OpcoesDiarizacao
        {
            ModeloSegmentacao = Path.Combine(modelos, "pyannote-segmentation-3-0.onnx"),
            ModeloEmbedding = Path.Combine(modelos, "3dspeaker-eres2net-base.onnx"),
            MinutosPorBloco = 1,
        };
        var dialogo = Environment.GetEnvironmentVariable("NEXUSMEET_DIALOGO");
        Assert.SkipUnless(SherpaDiarizador.ModelosDisponiveis(opcoes) && Directory.Exists(dialogo), "Modelos ou NEXUSMEET_DIALOGO ausentes.");

        var (audio, turnos) = MontarDialogo(dialogo!, repeticoes: 3);
        var diarizador = new SherpaDiarizador(Options.Create(new OpcoesNexusMeet { Diarizacao = opcoes }), NullLogger<SherpaDiarizador>.Instance);

        var trechos = await diarizador.DiarizarAsync(audio, Canal.Sistema, ct);

        // Cada turno recebe o falante com maior sobreposição
        var atribuidos = turnos.Select(t => (t.Voz, Id: trechos
            .Select(x => (x.FalanteId, Tempo: Sobreposicao(t.Inicio, t.Fim, x.Inicio, x.Fim)))
            .OrderByDescending(x => x.Tempo).FirstOrDefault().FalanteId)).ToList();

        var idsA = atribuidos.Where(x => x.Voz == 0).Select(x => x.Id).Distinct().ToList();
        var idsB = atribuidos.Where(x => x.Voz == 1).Select(x => x.Id).Distinct().ToList();
        Assert.Single(idsA);
        Assert.Single(idsB);
        Assert.NotEqual(idsA[0], idsB[0]);
    }

    private static TimeSpan Sobreposicao(TimeSpan a0, TimeSpan a1, TimeSpan b0, TimeSpan b1)
    {
        var s = (a1 < b1 ? a1 : b1) - (a0 > b0 ? a0 : b0);
        return s > TimeSpan.Zero ? s : TimeSpan.Zero;
    }

    /// <summary>Estéreo 16 kHz: canal 1 em silêncio, canal 2 com o diálogo e pausas de 0,8 s.</summary>
    private (string Caminho, List<(int Voz, TimeSpan Inicio, TimeSpan Fim)> Turnos) MontarDialogo(string pastaFalas, int repeticoes)
    {
        var caminho = Path.Combine(pasta, "dialogo.wav");
        var turnos = new List<(int, TimeSpan, TimeSpan)>();
        using var escritor = new WaveFileWriter(caminho, new WaveFormat(16_000, 16, 2));
        long amostras = 0;
        var pausa = new float[16_000 * 8 / 10];
        void Escrever(float[] mono, int n)
        {
            for (var i = 0; i < n; i++)
            {
                escritor.WriteSample(0f);
                escritor.WriteSample(mono[i]);
            }

            amostras += n;
        }

        for (var r = 0; r < repeticoes; r++)
        {
            for (var i = 0; i < 6; i++)
            {
                using var leitor = new AudioFileReader(Path.Combine(pastaFalas, $"fala{i}.wav"));
                ISampleProvider fonte = leitor.WaveFormat.Channels == 1 ? leitor : new StereoToMonoSampleProvider(leitor);
                var mono = new WdlResamplingSampleProvider(fonte, 16_000);
                var inicio = TimeSpan.FromSeconds(amostras / 16_000.0);
                var buffer = new float[16_000];
                int n;
                while ((n = mono.Read(buffer.AsSpan())) > 0)
                {
                    Escrever(buffer, n);
                }

                turnos.Add((i % 2, inicio, TimeSpan.FromSeconds(amostras / 16_000.0)));
                Escrever(pausa, pausa.Length);
            }
        }

        return (caminho, turnos);
    }
}
