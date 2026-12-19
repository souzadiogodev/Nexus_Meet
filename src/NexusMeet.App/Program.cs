using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NexusMeet.Core.Abstractions;
using NexusMeet.Infrastructure.Alinhamento;
using NexusMeet.Infrastructure.Ata;
using NexusMeet.Infrastructure.Audio;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Diarizacao;
using NexusMeet.Infrastructure.Gravacao;
using NexusMeet.Infrastructure.Exportacao;
using NexusMeet.Infrastructure.Persistencia;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Infrastructure.Transcricao;
using NexusMeet.Infrastructure.Video;
using NexusMeet.Video;
using Serilog;
using Serilog.Events;

namespace NexusMeet.App;

internal static class Program
{
    /// <summary>Logs ficam só nesta máquina (fora da pasta sincronizada) e nunca levam texto transcrito.</summary>
    private static readonly string PastaLogs = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusMeet", "logs");

    [STAThread]
    private static int Main(string[] args)
    {
        // RN04: uma instância por usuário/máquina, logo uma gravação ativa por vez
        using var instancia = new Mutex(true, @"Local\NexusMeet.Instancia", out var primeira);
        if (!primeira)
        {
            MessageBox.Show("O Nexus Meet já está aberto (veja o ícone perto do relógio).", "Nexus Meet",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .WriteTo.File(Path.Combine(PastaLogs, "nexusmeet-.log"), formatProvider: CultureInfo.InvariantCulture, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
            .CreateLogger();

        try
        {
            ApplicationConfiguration.Initialize();
            using var host = CriarHost(args);
            var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("NexusMeet.App");

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) =>
            {
                Log.Error("Erro não tratado na interface ({Tipo})", e.Exception.GetType().Name);
                MessageBox.Show("Ocorreu um erro inesperado. A gravação e a fila continuam; detalhes no log.", "Nexus Meet",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Log.Fatal("Erro fatal ({Tipo})", e.ExceptionObject.GetType().Name);

            host.Start();
            Application.Run(host.Services.GetRequiredService<FrmPrincipal>());

            // Cancela a fila: reunião em processamento volta para a fila (RN18)
            host.StopAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Fatal("Falha ao iniciar ({Tipo})", ex.GetType().Name);
            MessageBox.Show($"Não foi possível iniciar o Nexus Meet: {ex.Message}", "Nexus Meet",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static IHost CriarHost(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Services.AddSerilog();
        builder.Services.AddOptions<OpcoesNexusMeet>()
            .Bind(builder.Configuration.GetSection(OpcoesNexusMeet.Secao))
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(o.PastaRaiz))
                {
                    o.PastaRaiz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexusMeet");
                }
            });

        var s = builder.Services;
        s.AddSingleton(TimeProvider.System);
        s.AddSingleton<IRepositorioReunioes, RepositorioEmPastas>();
        s.AddSingleton<IGravador, GravadorNAudio>();
        s.AddSingleton<ITranscritor, WhisperTranscritor>();
        s.AddSingleton<IAlinhador, AlinhadorPorTempo>();
        s.AddSingleton<IExportador, JsonExportador>();
        s.AddSingleton<IExportador, MarkdownExportador>();
        s.AddSingleton(_ => new RepositorioVozes());
        s.AddSingleton(_ => new PreferenciasLocais());
        s.AddSingleton<ILeitorTranscricao, LeitorTranscricaoJson>();
        s.AddSingleton<ICompressorAudio>(sp => new CompressorOpus(sp.GetRequiredService<IOptions<OpcoesNexusMeet>>().Value.Audio.KbpsOpus));
        s.AddSingleton<SherpaDiarizador>();
        s.AddSingleton<CadastroVozes>();
        s.AddSingleton<RecursosOpcionais>();
        s.AddSingleton<ProcessadorReuniao>(sp =>
        {
            // Fase 2: diarização só entra se estiver ativa e com os modelos baixados
            IDiarizador? diarizador = sp.GetRequiredService<RecursosOpcionais>().Diarizacao ? sp.GetRequiredService<SherpaDiarizador>() : null;
            return new ProcessadorReuniao(
                sp.GetRequiredService<IRepositorioReunioes>(), sp.GetRequiredService<ITranscritor>(), sp.GetRequiredService<IAlinhador>(),
                sp.GetServices<IExportador>(), sp.GetRequiredService<ICompressorAudio>(), sp.GetRequiredService<IOptions<OpcoesNexusMeet>>(),
                sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<ProcessadorReuniao>>(), diarizador);
        });
        s.AddSingleton(sp => new CadastroVozesOpcional(
            sp.GetRequiredService<RecursosOpcionais>().Diarizacao ? sp.GetRequiredService<CadastroVozes>() : null));
        // Fase 4: vídeo da janela, local e opcional (RN26)
        s.AddSingleton<ArquivosVideo>();
        s.AddSingleton<IGravadorVideo, GravadorVideoWindows>();
        s.AddSingleton<ServicoGravacao>();
        s.AddSingleton<AcoesReuniao>();
        s.AddSingleton<PainelReunioes>();
        s.AddSingleton<EditorFalantes>();
        s.AddSingleton<ServicoRetencao>();
        s.AddSingleton<IResumidor, ResumidorClaude>();
        s.AddSingleton<ServicoAta>();
        s.AddSingleton<FilaProcessamento>();
        s.AddHostedService(sp => sp.GetRequiredService<FilaProcessamento>());
        s.AddSingleton<FrmPrincipal>();
        return builder.Build();
    }
}
