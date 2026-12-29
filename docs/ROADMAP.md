# Roadmap

Regra: cada fase precisa ser **usável sozinha** antes de ir para a próxima.

> Melhorias levantadas no uso real (retomar transcrição, progresso, trechos sumindo, suspensão...): [MELHORIAS-PENDENTES.md](MELHORIAS-PENDENTES.md).

## Fase 0: Validação (notebook medido em 15/12/2026; falta o PC)

Números em [RESULTADOS-NOTEBOOK.md](RESULTADOS-NOTEBOOK.md).

- [x] Console app: transcrever um `.wav` de teste em PT-BR com Whisper.net (`tools/ValidacaoWhisper`)
- [x] Medir no notebook com `medium`: 0,44x–0,46x do tempo real (10 min de áudio em ~4 min 30 s)
- [ ] Medir no PC
- [x] Decidir o modelo padrão: `medium`
- [x] Corrigir o loop de repetição do Whisper (beam search, com teste de regressão)
- [ ] Testar alucinação em trechos de silêncio, com e sem VAD
- [x] Gravar 5 min com NAudio (mic + loopback): sem buracos no microfone e desvio de até 19 ms sem fone; atividade simultânea (eco) de 18,1% sem fone
- [x] Comparar com fone: a melhor configuração é fone para ouvir + mic do notebook; mic de fone Bluetooth não serve
- [ ] Rodar os testes de integração com os modelos de diarização no notebook (passo 4.2)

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
- [x] Escolha do microfone na tela, salva por máquina
- [x] Avisos de gravação ativa, silêncio e fechamento seguro (RN27)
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

## Fase 4: Vídeo da janela da chamada (na `main` desde 19/12/2026; falta teste numa chamada real)

Gravar em vídeo só a janela da chamada (Teams, Meet, Zoom...), para uso próprio.

Regras:
- **Opcional** e desligado por padrão. Gravar o áudio nunca depende do vídeo.
- **Liga e desliga a qualquer momento** durante a reunião, quantas vezes quiser, para gravar só o trecho necessário. Cada trecho vira um arquivo (`video-001.mp4`, `video-002.mp4`...) com o instante de início em relação ao áudio, para achar o trecho na transcrição depois.
- **Não pode atrapalhar o áudio.** A captura de vídeo roda separada da gravação de áudio (thread e pipeline próprios). Se o vídeo falhar, travar ou ficar sem espaço, ele para sozinho, avisa na tela e o áudio continua.
- **Fica só na máquina.** Nunca vai para a nuvem nem para a Anthropic, e fica fora da `PastaRaiz` (que pode ser sincronizada), por exemplo em `%LOCALAPPDATA%\NexusMeet\videos\<pasta-da-reuniao>\`.
- O vídeo não leva áudio. O som continua no `.wav`/`.opus` da reunião.

Para ocupar pouco espaço:
- Capturar **só a janela** escolhida (Windows.Graphics.Capture), não a tela inteira.
- **Poucos quadros por segundo** (padrão 5 fps; reunião é quase tudo slide e rosto parado). Configurável.
- **Resolução máxima de 720p**, reduzindo se a janela for maior.
- Codificar em **H.264 ou HEVC pelo hardware** (Media Foundation, usando o encoder da GPU), por qualidade constante: quando a tela não muda, quase não gasta bytes. Isso também deixa a CPU livre para o Whisper.
- **Retenção própria**: apagar vídeos após X dias (`Video:ApagarAposDias`) e **limite total em GB** (`Video:LimiteGb`); ao passar do limite, apaga os mais antigos de reuniões prontas e avisa.
- Mostrar na tela o tamanho do trecho que está sendo gravado.
- Meta: 100–300 MB por hora a 720p/5 fps. Primeiro teste no notebook (1 min): **165–213 MB/h com H.264** (ver RESULTADOS-NOTEBOOK.md, seção 9).

Tarefas:
- [x] Protótipo em `tools/ValidacaoVideo`: captura da janela, liga/desliga em trechos, mede tamanho, CPU e buracos no microfone
- [x] Testar a janela mudando de tamanho (cada mudança abre um trecho novo)
- [ ] Escolher codec e fps padrão pelos números medidos (primeiro teste: H.264; o HEVC do notebook ignorou a taxa e gerou ~3x mais)
- [x] Projeto `NexusMeet.Video` (`GravadorVideoWindows`) e regras no Infrastructure (`ArquivosVideo`, `RegrasVideo`)
- [x] Escolha da janela e botão "Gravar vídeo" na tela principal, habilitado só durante a gravação; tamanho do trecho na tela
- [x] Trechos num `trechos.json` ao lado dos vídeos, **fora** do `meta.json` (o meta é sincronizado e o vídeo não)
- [x] Retenção por dias e por limite em GB; exclusão e descarte (RN08, RN22) apagam os vídeos
- [x] Testes: falha no vídeo não interrompe o áudio; vídeo só liga durante a gravação (RN26)
- [x] Teste curto no app (21 s)
- [ ] Teste no app numa chamada real de 30 min ou mais (Teams/Meet)

## Riscos conhecidos
| Risco | Mitigação |
|---|---|
| Notebook lento para transcrever | Modelo `small`; processar no PC |
| Áudio presencial ruim | Microfone USB de mesa |
| Diarização erra com fala sobreposta | Aceitar e corrigir via renomear; o Claude deduz pelo contexto |
| Loopback mudo / drift entre canais | Preencher silêncio; testar reunião de 1h+ |
| Eco sem fone de ouvido | Usar fone; deduplicação no alinhador |
| Whisper inventa texto no silêncio | Filtro de segmentos sem fala; VAD ainda a decidir |
| Duas máquinas processam a mesma reunião | Auto-processar só no PC; reler o meta antes de começar |
| App fecha no meio da gravação | Recuperação do `.wav` ao abrir |
| Vídeo atrapalha o áudio (CPU, disco) | Encoder de hardware, poucos fps, captura em pipeline separado; o vídeo para sozinho se der erro |
| Vídeos enchem o disco | 720p/5 fps, qualidade constante, retenção por dias e limite em GB |
| Over-engineering | Não começar a fase seguinte antes de usar a anterior de verdade |
