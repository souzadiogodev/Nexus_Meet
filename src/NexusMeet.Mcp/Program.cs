using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusMeet.Core.Abstractions;
using NexusMeet.Infrastructure.Configuracao;
using NexusMeet.Infrastructure.Consulta;
using NexusMeet.Infrastructure.Persistencia;
using NexusMeet.Infrastructure.Processamento;
using NexusMeet.Mcp;

// Servidor MCP (stdio) somente leitura sobre a pasta de reuniões (Fase 3, RF19).
// stdout é do protocolo: todo log vai para stderr.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddOptions<OpcoesNexusMeet>()
    .Bind(builder.Configuration.GetSection(OpcoesNexusMeet.Secao))
    .PostConfigure(o =>
    {
        if (string.IsNullOrWhiteSpace(o.PastaRaiz))
        {
            o.PastaRaiz = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NexusMeet");
        }
    });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IRepositorioReunioes, RepositorioEmPastas>();
builder.Services.AddSingleton<ILeitorTranscricao, LeitorTranscricaoJson>();
builder.Services.AddSingleton<ConsultaReunioes>();

builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<FerramentasReunioes>();

await builder.Build().RunAsync();
