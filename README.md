# Nexus Meet

![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Windows x64](https://img.shields.io/badge/Windows-10%2F11%20x64-0078D4)
![Licença MIT](https://img.shields.io/badge/licen%C3%A7a-MIT-green)

Aplicativo Windows que grava reuniões, transcreve em português com IA **rodando na própria máquina** e identifica quem está falando. O áudio nunca sai do computador.

> **In English:** Windows desktop app (C#/.NET 10) that records meetings, transcribes them locally with Whisper and separates speakers. Audio never leaves the machine. Includes a read-only MCP server so Claude can search past meetings.

![Tela principal do Nexus Meet, com o formulário de gravação e a lista de reuniões](docs/img/tela-principal.png)

*Tela principal com dados fictícios.*

## O problema

Serviços de transcrição costumam limitar minutos ou cobrar por usuário, e exigem enviar a conversa para a nuvem. Para quem atende clientes, isso é um problema de custo e de LGPD. O Nexus Meet faz gravação e transcrição localmente e guarda tudo em pastas simples, organizadas por cliente.

## O que ele faz

- **Grava microfone e áudio do sistema** em canais separados e sincronizados, em reuniões online ou presenciais.
- **Transcreve localmente** com Whisper, em uma fila em segundo plano que se recupera de falhas.
- **Separa os falantes** com sherpa-onnx, permite nomeá-los e reconhece vozes cadastradas com consentimento.
- **Protege contra gravação esquecida**: avisa sobre silêncio prolongado, para sozinho e pergunta antes de fechar.
- **Grava a janela da chamada em vídeo** (opcional), em H.264 pela GPU, sem interferir no áudio.
- **Conversa com o Claude** por um servidor MCP somente leitura: "o que foi combinado sobre o controle de ponto?".
- **Gera a ata pela API do Claude** (opcional, desligada por padrão). Só o texto é enviado, nunca o áudio.

## Como funciona

```mermaid
flowchart LR
    A[Microfone] --> C[Gravação<br/>2 canais, 16 kHz]
    B[Áudio do sistema] --> C
    C --> D[Fila em<br/>segundo plano]
    D --> E[Transcrição<br/>Whisper]
    E --> F[Diarização<br/>sherpa-onnx]
    F --> G[Alinhamento<br/>texto + falante]
    G --> H[(Pasta do cliente<br/>.md e .json)]
    H -.->|só texto, opcional| I[Claude<br/>MCP ou ata]
```

Exemplo do resultado, com nomes fictícios:

```markdown
[00:01:12] **Ana:** Bom, a ideia hoje é fechar o módulo de RH...
[00:01:30] **Bruno:** Antes disso, preciso que o ponto...
```

## Desafios técnicos

**Sincronizar dois dispositivos de áudio.** O Windows não entrega dados do áudio do sistema quando há silêncio, e cada dispositivo tem o próprio relógio. O gravador preenche os buracos e realinha os canais. Em um teste de 5 minutos no notebook, nenhuma amostra foi descartada e o maior desvio foi de 19 ms.

**Whisper preso em repetição.** Em um dos testes, o modelo repetiu a mesma frase até o fim do áudio. Isolei a causa na decodificação *greedy*, troquei por *beam search* sem aumento no tempo de processamento e criei um teste de regressão.

**Reuniões longas sem estourar a memória.** O áudio é transcrito em blocos de 10 minutos, com corte no silêncio, e o modelo é liberado quando a fila esvazia. O consumo de memória não cresce com a duração da reunião.

**Não perder dados.** A escrita dos arquivos é atômica, o áudio é conferido por SHA-256 e gravações interrompidas por queda de energia são reparadas ao reabrir o app. Uma falha no vídeo nunca interrompe o áudio.

### Desempenho medido

Notebook com Ryzen 7 5825U e 16 GB de RAM, sem GPU dedicada:

| Medida | Resultado |
|---|---|
| Transcrição (Whisper `medium`) | 0,44x a 0,46x do tempo real por canal: 10 min de áudio em cerca de 4 min 30 s |
| Vídeo da janela (720p, 5 fps) | 165 a 213 MB por hora (projeção de um teste de 1 min), com menos de 1% de CPU |

Método e números completos em [Resultados da validação](docs/RESULTADOS-NOTEBOOK.md).

## Arquitetura

O domínio não depende de nenhum pacote externo, e a tela não contém regra de negócio. Áudio, Whisper, diarização e ata ficam atrás de interfaces, então podem ser trocados sem mexer no resto.

| Projeto | Responsabilidade |
|---|---|
| `NexusMeet.Core` | Modelos, regras de negócio e interfaces |
| `NexusMeet.Infrastructure` | Áudio, transcrição, diarização, fila, persistência e ata |
| `NexusMeet.Video` | Captura da janela com Windows.Graphics.Capture |
| `NexusMeet.App` | Interface WinForms e injeção de dependência |
| `NexusMeet.Mcp` | Servidor MCP somente leitura |
| `NexusMeet.Tests` | Testes automatizados |

**Tecnologias:** C#, .NET 10, WinForms, NAudio (WASAPI), Whisper.net, sherpa-onnx, Media Foundation, Model Context Protocol, SDK da Anthropic, Serilog e xUnit v3.

**Qualidade:** 155 testes automatizados, 4 deles de integração, que só rodam com modelos e áudios reais. Avisos do compilador são tratados como erro, e as [regras de negócio](docs/REGRAS-DE-NEGOCIO.md) são numeradas e citadas no código.

## Privacidade

- A gravação só começa com o consentimento confirmado, e ele fica registrado.
- Áudio e vídeo nunca são enviados pelo app. O texto só sai se o usuário ligar a ata ou conectar o Claude.
- Vozes cadastradas ficam criptografadas na máquina (DPAPI).
- Áudios e vídeos antigos são apagados automaticamente, em prazo configurável.

Mais em [LGPD](docs/LGPD.md) e [Segurança](SECURITY.md).

## Como rodar

Requisitos: Windows 10/11 x64 e [SDK do .NET 10](https://dotnet.microsoft.com/download).

1. Clone o repositório:

   ```powershell
   git clone https://github.com/souzadiogodev/Nexus_Meet.git
   cd Nexus_Meet
   ```

2. Baixe o [`ggml-medium.bin`](https://huggingface.co/ggerganov/whisper.cpp) (cerca de 1,5 GB) para a pasta `models/`. Os modelos de diarização são opcionais: sem eles, os outros participantes aparecem como "Outros". Links em [Stack](docs/STACK.md#onde-baixar).

3. Abra o app:

   ```powershell
   dotnet run --project src/NexusMeet.App -c Release
   ```

Para rodar os testes, use `dotnet test`. Para conectar o Claude, veja o [servidor MCP](src/NexusMeet.Mcp/README.md).

## Status

O projeto está em desenvolvimento ativo e já é usado em gravações reais.

| Etapa | Implementação | Falta validar |
|---|---|---|
| Gravação e transcrição | Pronta | Uso contínuo em reuniões reais |
| Identificação de falantes | Pronta | Fluxo entre duas máquinas com pasta sincronizada |
| MCP, vozes cadastradas e ata | Pronta | Ata contra a API real |
| Vídeo da janela | Pronta | Chamada real longa |

Próximos passos: retomar uma transcrição interrompida de onde parou, investigar falas descartadas pelos filtros da transcrição final e mostrar o progresso na tela. Detalhes em [Melhorias pendentes](docs/MELHORIAS-PENDENTES.md) e no [Roadmap](docs/ROADMAP.md).

## Documentação

- [Arquitetura](docs/ARQUITETURA.md): componentes, fluxo e decisões técnicas
- [Requisitos](docs/REQUISITOS.md) e [casos de uso](docs/CASOS-DE-USO.md)
- [Índice completo](docs/README.md)

## Autoria e licença

Desenvolvido por [souzadiogodev](https://github.com/souzadiogodev) para a NSI (Nexus Software Intelligence). Licença [MIT](LICENSE).
