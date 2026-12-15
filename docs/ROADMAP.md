# Roadmap

Regra: cada fase precisa ser **usável sozinha** antes de ir para a próxima.

## Fase 0: Validação (1 noite)
- [x] Console app: transcrever um `.wav` de teste em PT-BR com Whisper.net (`tools/ValidacaoWhisper`)
- [ ] Medir no notebook e no PC: tempo para 10 min de áudio com `small` e `medium`
- [ ] Decidir o modelo padrão de cada máquina
- [ ] Testar alucinação em trechos de silêncio, com e sem VAD
- [ ] Gravar 5 min com NAudio (console `tools/ValidacaoGravacao` pronto; teste de 1 min ok) (mic + loopback) e verificar: buracos do loopback no silêncio, eco sem fone e sincronia entre os canais

## Fase 1: MVP (gravar + transcrever)
- [x] Criar a solução e os projetos (Core, Infrastructure, App, Tests) + `Directory.Build.props` (nullable, warnings como erro)
- [x] Models e interfaces no Core (regras de negócio na entidade `Reuniao`)
- [x] `GravadorNAudio`: mic + loopback em 2 canais, resample 48k→16 kHz, preencher silêncio do loopback
- [x] Impedir suspensão durante a gravação e emitir níveis de áudio (ícone na bandeja fica com a tela)
- [x] `WhisperTranscritor`: transcrever por canal com timestamps; ignora canal em silêncio e segmentos "sem fala"
- [ ] VAD Silero (Whisper.net já suporta; exige baixar o modelo de VAD) — decidir após o teste de alucinação da Fase 0
- [x] `AlinhadorPorTempo` simples: canal 1 = `NomeUsuario`, canal 2 = "Outros", deduplicar eco, filtrar `[MÚSICA]`
- [x] `MarkdownExportador` + `JsonExportador`
- [x] `RepositorioEmPastas` + `meta.json` (versão, status, consentimento, hash do áudio), escrita atômica, slug da pasta, proteção contra path traversal
- [x] Recuperação ao abrir (reuniões presas em `Gravando`/`Processando`) e limpeza de temporários
- [x] `FilaProcessamento` (BackgroundService), com até 3 tentativas, reserva entre máquinas e liberação do modelo quando ociosa
- [x] Revisão de memória e robustez (ver ARQUITETURA.md, "Memória e robustez")
- [x] Tela: Cliente (com cliente novo), Título, checkbox de consentimento, Gravar/Parar, níveis, lista com status, reprocessar, excluir e bandeja
- [x] Log em arquivo (Serilog, em `%LOCALAPPDATA%\NexusMeet\logs`, 14 dias, sem texto transcrito)
- [ ] Áudio curto de teste em `tests/fixtures/`
- [ ] Conectar a pasta `Reunioes` ao Claude e testar resumos
- [ ] Usar em reuniões reais por 1–2 semanas

## Fase 2: Quem está falando
- [x] `SherpaDiarizador` (em blocos de 20 min, falantes ligados entre blocos pela voz; só em reuniões online)
- [x] Alinhamento por sobreposição de tempo (Falante 1, 2...)
- [x] Tela de nomear falantes (atualiza `meta.json` e regera o `.md` e o `.json`)
- [ ] Fluxo notebook grava → PC processa, testado com pasta sincronizada de verdade (lógica pronta e coberta por testes; falta o teste com as duas máquinas)
- [x] Compressão opcional para `.opus` (Concentus, estéreo real, RN23)
- [x] Retenção: apagar áudios após `ApagarAudioAposDias` (só de reuniões prontas)

## Fase 3: Extras
- [x] `NexusMeet.Mcp`: listar_clientes, listar_reunioes, buscar, obter_reuniao (só leitura, só texto)
- [x] Reconhecimento de voz cadastrada (com consentimento, local e criptografado)
- [x] `IResumidor` opcional via API do Claude (ata automática ao terminar; desligado por padrão)
- [ ] Avaliar como produto NSI ou módulo de outros sistemas (conferir licenças dos modelos, ver STACK.md)

## Riscos conhecidos
| Risco | Mitigação |
|---|---|
| Notebook lento para transcrever | Modelo `small`; processar no PC |
| Áudio presencial ruim | Microfone USB de mesa |
| Diarização erra com fala sobreposta | Aceitar e corrigir via renomear; o Claude deduz pelo contexto |
| Loopback mudo / drift entre canais | Preencher silêncio; testar reunião de 1h+ |
| Eco sem fone de ouvido | Usar fone; deduplicação no alinhador |
| Whisper inventa texto no silêncio | VAD antes da transcrição |
| Duas máquinas processam a mesma reunião | Auto-processar só no PC; reler o meta antes de começar |
| App fecha no meio da gravação | Recuperação do `.wav` ao abrir |
| Over-engineering | Não começar a fase seguinte antes de usar a anterior de verdade |
