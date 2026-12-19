# Nexus Meet

Gravador e transcritor de reuniões **100% local** para Windows, da NSI (Nexus Software Intelligence).

Grava reuniões online e presenciais pelo notebook ou PC, transcreve com Whisper, identifica quem está falando e salva tudo em pastas por cliente. Os resumos, atas e perguntas sobre o histórico ficam com o Claude, que lê essas pastas.

## Por que

- As ferramentas prontas limitam minutos (Otter: 300 min/mês no grátis) ou cobram por usuário.
- O áudio dos clientes fica na máquina (LGPD).
- Pode virar um produto da NSI ou um módulo de outros sistemas.

## Como funciona

```
Mic + Áudio do sistema ─► Gravação (2 canais) ─► Fila de processamento
                                                   1. Transcrição (Whisper.net)
                                                   2. Diarização  (sherpa-onnx)
                                                   3. Alinhamento texto + falante
                                                   4. Exportação  (.md / .json)
                                                          │
                                                          ▼
                                    Reunioes/<Cliente>/<AAAA-MM-DD_HHmm_titulo>/
                                                          │
                                                          ▼
                                    Claude (pasta conectada ou MCP próprio)
```

## Documentação

📄 **[Documentação completa em PDF](docs/pdf/Nexus-Meet-Documentacao.pdf)** · 📚 [Índice da documentação](docs/README.md)

| Análise | Projeto técnico | Operação |
|---|---|---|
| [Requisitos](docs/REQUISITOS.md) | [Arquitetura](docs/ARQUITETURA.md) | [Multi-máquina](docs/MULTI-MAQUINA.md) |
| [Casos de uso](docs/CASOS-DE-USO.md) | [Diagrama de classes](docs/DIAGRAMA-DE-CLASSES.md) | [LGPD](docs/LGPD.md) |
| [Regras de negócio](docs/REGRAS-DE-NEGOCIO.md) | [Modelo de dados](docs/MODELO-DE-DADOS.md) | [Roadmap](docs/ROADMAP.md) |
| [Fluxogramas](docs/FLUXOGRAMAS.md) | [Stack](docs/STACK.md) | [Organogramas](docs/ORGANOGRAMAS.md) |
| [Glossário](docs/GLOSSARIO.md) | | |

## Estrutura

```
docs/                        Documentação (.md + pdf/)
src/
  NexusMeet.Core/            Modelos e interfaces (sem pacotes externos)
  NexusMeet.Infrastructure/  Áudio, Whisper, diarização, exportação, persistência, fila
  NexusMeet.Video/           Vídeo da janela da chamada (Fase 4, WinRT, opcional)
  NexusMeet.App/             Interface WinForms
tests/
  NexusMeet.Tests/           Testes automatizados
  fixtures/                  Áudios curtos de teste
tools/
  ValidacaoWhisper/          Console da Fase 0 (medir tempo de transcrição)
  ValidacaoGravacao/         Console da Fase 0 (gravar mic + sistema e medir)
  ValidacaoVideo/            Console da Fase 4 (gravar a janela em vídeo e medir)
  docs-pdf/                  Gera o PDF da documentação
models/                      Modelos Whisper/sherpa (local, fora do git)
```

## Comandos

```
dotnet build              # compila (warnings são tratados como erro)
dotnet test               # roda os testes
```

## Requisitos

- Windows 10/11 x64
- .NET 10 SDK ou superior (para desenvolver; o app publicado é self-contained)
- Modelos baixados em `models/` (ver [docs/STACK.md](docs/STACK.md))

## Status

🚧 **Fase 0** (validação): consoles prontos; faltam as medições com áudio real.  
🚧 **Fase 1** (MVP): código pronto e testado (gravador, transcritor, fila e tela); falta o uso real e a conexão com o Claude.

🚧 **Fase 2** (quem está falando): diarização, nomear falantes, retenção e compressão Opus prontos e testados; falta testar o fluxo notebook → PC com a pasta sincronizada. Ver [docs/ROADMAP.md](docs/ROADMAP.md).

🚧 **Fase 3** (extras): servidor MCP, vozes cadastradas e ata automática prontos e testados; a ata ainda não foi testada contra a API real.

### Últimas atualizações
- Fase 4 (em teste, branch `dev`): vídeo opcional da janela da chamada. Liga e desliga durante a gravação, H.264 pela GPU (~165–213 MB/h no notebook), fica só na máquina, com retenção por dias e por GB. Falha no vídeo nunca para o áudio. 140 testes.
- Revisão de Clean Code e SOLID: regras de gravação fora da tela (`ServicoGravacao`, `AcoesReuniao`), lista em `PainelReunioes`, processamento em etapas nomeadas, leitor de transcrição, compressor e erros da ata atrás de interfaces do Core. 104 testes.
- Roteiro de validação no notebook (`docs/VALIDACAO-NOTEBOOK.md`): testes, medições da Fase 0 e tabelas para preencher.
- Fase 3: servidor MCP somente leitura para o Claude consultar as reuniões, reconhecimento de vozes cadastradas (com consentimento, local e criptografado) e ata automática opcional via API do Claude.
- Fase 2: diarização local (quem está falando) com sherpa-onnx, tela para nomear falantes, retenção de áudios antigos e compressão opcional para Opus.
- Fase 1: tela WinForms (nova reunião com consentimento, Gravar/Parar com níveis, lista com status, reprocessar, excluir, bandeja), configuração em `appsettings.json` e log em arquivo.
- Fase 1: fila de processamento em segundo plano com recuperação após falha; revisão de memória (transcrição em blocos, limites de gravação, liberação do modelo).
- Fase 1: `GravadorNAudio` (mic + sistema sincronizados, sem suspensão do Windows) e `WhisperTranscritor` (ignora silêncio e alucinações); fluxo gravar → transcrever → exportar validado de ponta a ponta.
- Fase 1: domínio com regras de negócio, `RepositorioEmPastas` (escrita atômica, proteção contra path traversal), exportadores Markdown/JSON, alinhador com filtro de eco e de `[MÚSICA]`; 54 testes automatizados.
- Fase 0: console `ValidacaoGravacao` grava mic + áudio do sistema e mede buracos do loopback, drift e eco.
- Fase 0: console `ValidacaoWhisper` transcreve áudio em PT-BR e mede o tempo (Whisper.net 1.9, .NET 10).
- Política de segurança (`SECURITY.md`) e `.gitignore` reforçado contra vazamento de segredos e dados.
- Exemplos da documentação usam nomes fictícios.
- Documentação completa do projeto (requisitos, casos de uso, regras de negócio, fluxogramas, diagramas, modelo de dados) e PDF consolidado.
- Estrutura de pastas da solução criada (`src/`, `tests/`, `tools/`), ainda sem código.
- Gerador do PDF da documentação em `tools/docs-pdf`.

## Segurança

Ver [SECURITY.md](SECURITY.md) para reportar vulnerabilidades.

## Licença

[MIT](LICENSE).
