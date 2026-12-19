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
| `org.k2fsa.sherpa.onnx` (2.0.x) | Diarização (quem está falando) | 2 |
| `Concentus` + `Concentus.OggFile` | Compressão Opus em C# puro (sem FFmpeg) | 2 |
| `ModelContextProtocol` (2.4) | Servidor MCP próprio (`NexusMeet.Mcp`) | 3 |
| `Anthropic` (SDK oficial C#) | Ata automática via API do Claude (opcional) | 3 |
| `System.Security.Cryptography.ProtectedData` | Criptografia DPAPI das vozes cadastradas | 3 |
| `xunit.v3` (com `Assert`) | Testes, no Microsoft.Testing.Platform (`global.json`) | 1 |

> **FluentAssertions não é usado:** a versão 8 passou a ter licença comercial (Xceed), um risco se o Nexus Meet virar produto.

> Confira as versões atuais no NuGet antes de instalar. Os nomes dos pacotes do sherpa-onnx e do MCP podem mudar.

## Modelos (pasta `models/`, fora do git e da sincronização)
| Modelo | Tamanho aprox. | Uso |
|---|---|---|
| `ggml-small.bin` | ~470 MB | Alternativa mais leve (máquinas mais fracas) |
| `ggml-medium.bin` | ~1,5 GB | Padrão (notebook e PC) |
| `ggml-large-v3-turbo.bin` | ~1,6 GB | PC com GPU |
| `pyannote-segmentation-3-0.onnx` | ~6 MB | Diarização: onde cada pessoa fala |
| `3dspeaker-eres2net-base.onnx` | ~40 MB | Diarização: impressão de voz |

### Onde baixar
- Whisper (ggml): https://huggingface.co/ggerganov/whisper.cpp (arquivos `ggml-*.bin`).
- sherpa-onnx (diarização), nas releases oficiais do repositório k2-fsa/sherpa-onnx no GitHub:
  - segmentação: `speaker-segmentation-models/sherpa-onnx-pyannote-segmentation-3-0.tar.bz2` (usar o `model.onnx`, renomeado para `pyannote-segmentation-3-0.onnx`)
  - embedding: `speaker-recongition-models/3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx` (renomeado para `3dspeaker-eres2net-base.onnx`)
- Sem os modelos de diarização, o app funciona normalmente e o canal 2 fica como "Outros".
- Registrar o SHA-256 de cada modelo baixado em `models/MODELOS.md` (local), para conferir se a cópia nas duas máquinas está íntegra.
- `models/` fica na pasta do executável (ver `PastaModelos` na config). Rodando do código-fonte, basta deixar os modelos no `models/` da raiz do repositório: o app procura nas pastas acima do executável.

### VAD (detecção de voz)
- Whisper.net/whisper.cpp tem suporte a VAD (Silero); validar na Fase 0. Alternativa: o VAD do sherpa-onnx.

## Licenças (conferir antes de virar produto)
| Componente | Licença |
|---|---|
| NAudio | MIT |
| whisper.cpp / Whisper.net / modelos Whisper | MIT |
| sherpa-onnx | Apache-2.0 |
| Modelo de segmentação pyannote 3.0 (versão do sherpa-onnx) | MIT (CNRS) |
| Modelo de embedding 3D-Speaker ERes2Net | Apache-2.0 |
| Concentus | BSD (Opus) / Concentus.OggFile: MS-PL |

## Opcionais
- **Microfone USB de mesa**: reuniões presenciais. Faz mais diferença que qualquer ajuste de modelo.

## Fora de escopo (por enquanto)
- Python, banco de dados, servidor, nuvem, app mobile, Mac/Linux.
