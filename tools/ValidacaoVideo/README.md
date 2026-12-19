# ValidacaoVideo (Fase 4)

Console que grava **o áudio como o app grava** (`GravadorNAudio`: mic no canal 1, sistema no canal 2) e, ao mesmo tempo, **uma janela em vídeo** (a janela da chamada). Serve para medir quanto espaço o vídeo ocupa e se ele atrapalha o áudio, antes de levar o vídeo para o app.

> ⚠ Avise os participantes e peça consentimento antes de gravar (ver [LGPD.md](../../docs/LGPD.md)). Grave em `validacao/` (fora do git) e apague quando terminar: o vídeo tem imagem da reunião, e o áudio tem voz.

## Uso

```
dotnet run --project tools/ValidacaoVideo -c Release -- --listar-janelas
dotnet run --project tools/ValidacaoVideo -c Release -- --janela Teams --saida validacao\video-1 --minutos 10
dotnet run --project tools/ValidacaoVideo -c Release -- --sem-video --saida validacao\so-audio --minutos 10
```

Durante a gravação: **V** liga e desliga o vídeo (cada vez gera um `video-NNN.mp4`) · **Q** encerra.

| Opção | Descrição |
|---|---|
| `--janela` | Parte do título ou do nome do processo da janela (precisa achar exatamente uma) |
| `--sem-video` | Grava só o áudio, para comparar |
| `--saida` | Pasta nova ou vazia; recebe `audio.wav` e `video-001.mp4`, `video-002.mp4`... |
| `--minutos` | Duração máxima, 1–240 (padrão 10) |
| `--fps` | Quadros por segundo, 1–30 (padrão 5) |
| `--altura` | Altura máxima, 240–1080 (padrão 720); mantém a proporção da janela |
| `--kbps` | Taxa do encoder, 100–8000 (padrão 500) |
| `--codec` | `h264` (padrão) ou `hevc` |
| `--alternar` | Liga e desliga o vídeo sozinho a cada N segundos (testa iniciar/parar sem teclado) |
| `--mic` | Parte do nome do microfone (padrão: o de comunicação do Windows) |
| `--sem-sistema` | Não grava o áudio do sistema |

## O que é medido

| Métrica | Pergunta |
|---|---|
| Tamanho de cada trecho e **projeção por hora** | Cabe no disco? (meta: 100–300 MB/h) |
| Quadros gravados / recebidos | O limite de fps está funcionando? |
| **CPU do processo** com e sem vídeo | Sobra CPU para o Whisper? (o encoder roda na GPU; veja "Video Encode" no Gerenciador de Tarefas) |
| **Buracos no microfone**, com e sem vídeo | O vídeo atrapalha o áudio? (esperado: 0) |

O buraco é procurado no `audio.wav`: o gravador preenche com zeros o que o dispositivo não entregou, e um microfone de verdade nunca fica 20 ms seguidos em zero digital. Os zeros do comecinho (o microfone ligando) aparecem à parte e não contam.

## Como funciona

A captura é a mesma do app: o código fica em `src/NexusMeet.Video` (`CapturaTrecho`, `Janelas`, `Captura`). Esta ferramenta só adiciona as medições.

1. A janela é capturada com **Windows.Graphics.Capture** (só a janela, não a tela; aparece uma borda amarela enquanto grava).
2. O Windows só entrega quadro quando a janela muda. Quadros mais próximos que `1/fps` são descartados ali mesmo, e só o mais novo fica esperando o encoder.
3. O **MediaTranscoder** (Media Foundation) reduz para a altura máxima e codifica em H.264 pela GPU, direto da textura capturada, sem copiar para a memória.
4. No fim de cada trecho, o último quadro é repetido no instante da parada, para o vídeo durar o mesmo que o trecho de áudio, mesmo com a tela parada.
5. Se a janela mudar de tamanho, o trecho é fechado e outro é aberto no tamanho novo. Se a janela fechar ou o encoder falhar, o vídeo para, avisa, e **o áudio continua**.
