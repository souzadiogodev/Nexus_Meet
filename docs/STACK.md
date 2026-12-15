# Stack

## Base
| Item | Escolha | Observação |
|---|---|---|
| Runtime | .NET 10 (C#) | LTS, suporte até nov/2028 (o .NET 8 saiu de suporte em nov/2026) |
| UI | WinForms | Mais rápido de fazer; WPF é a alternativa se quiser visual melhor |
| Plataforma | Windows x64 | WASAPI loopback é exclusivo do Windows |
| Publicação | `dotnet publish -c Release -r win-x64 --self-contained` | Roda sem instalar o .NET |

## Pacotes NuGet
| Pacote | Uso | Fase |
|---|---|---|
| `NAudio` | Gravação: `WasapiCapture` (mic) + `WasapiLoopbackCapture` (sistema) | 1 |
| `Whisper.net` + `Whisper.net.Runtime` | Transcrição local (whisper.cpp) | 1 |
| `Whisper.net.Runtime.Cuda` | Opcional: GPU NVIDIA no PC | 1+ |
| `Microsoft.Extensions.Hosting` / `Logging` / `Options` (10.0.x) | DI, config, log, `BackgroundService` da fila | 1 |
| `System.Text.Json` | meta.json / transcricao.json | 1 |
| `Serilog.Extensions.Hosting` + `Serilog.Sinks.File` | Log em arquivo | 1 |
| `org.k2fsa.sherpa.onnx` | Diarização (quem está falando) | 2 |
| `ModelContextProtocol` | Servidor MCP próprio | 3 |
| `xunit.v3` (com `Assert`) | Testes, no Microsoft.Testing.Platform (`global.json`) | 1 |

> **FluentAssertions não é usado:** a versão 8 passou a ter licença comercial (Xceed), um risco se o Nexus Meet virar produto.

> Confira as versões atuais no NuGet antes de instalar. Os nomes dos pacotes do sherpa-onnx e do MCP podem mudar.

## Modelos (pasta `models/`, fora do git e da sincronização)
| Modelo | Tamanho aprox. | Uso |
|---|---|---|
| `ggml-small.bin` | ~470 MB | Padrão no notebook |
| `ggml-medium.bin` | ~1,5 GB | PC / quando precisar de mais precisão |
| `ggml-large-v3-turbo.bin` | ~1,6 GB | PC com GPU |
| sherpa-onnx: segmentação (pyannote) | dezenas de MB | Diarização |
| sherpa-onnx: embedding de voz | dezenas de MB | Diarização / reconhecer voz cadastrada |

### Onde baixar
- Whisper (ggml): https://huggingface.co/ggerganov/whisper.cpp (arquivos `ggml-*.bin`).
- sherpa-onnx (diarização): página "Speaker diarization" da documentação do sherpa-onnx (k2-fsa), seção de modelos pré-treinados.
- Registrar o SHA-256 de cada modelo baixado em `models/MODELOS.md` (local), para conferir se a cópia nas duas máquinas está íntegra.
- `models/` fica na pasta do executável (ver `PastaModelos` na config).

### VAD (detecção de voz)
- Whisper.net/whisper.cpp tem suporte a VAD (Silero); validar na Fase 0. Alternativa: o VAD do sherpa-onnx.

## Licenças (conferir antes de virar produto)
| Componente | Licença |
|---|---|
| NAudio | MIT |
| whisper.cpp / Whisper.net / modelos Whisper | MIT |
| sherpa-onnx | Apache-2.0 |
| Modelo de segmentação pyannote | **verificar** (o modelo original exige aceitar termos no Hugging Face) |
| Modelos de embedding de voz | **verificar** um por um |

## Opcionais
- **FFmpeg**: converter `.wav` → `.opus` (1h: ~230 MB → ~30 MB).
- **Microfone USB de mesa**: reuniões presenciais. Faz mais diferença que qualquer ajuste de modelo.

## Fora de escopo (por enquanto)
- Python, banco de dados, servidor, nuvem, app mobile, Mac/Linux.
