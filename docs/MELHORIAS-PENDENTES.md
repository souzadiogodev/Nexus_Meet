# Melhorias pendentes

Pontos levantados em 19/12/2026, depois da aula de 18/12 que ficou gravando 8 h e só foi transcrita no dia seguinte. O que já foi resolvido está no fim, para registro. Cada item novo vai primeiro para a branch `dev` e só depois para a `main`.

## Prioridade alta

### 1. Retomar a transcrição de onde parou
**Problema:** se o app fecha no meio, a reunião volta para a fila (RN18) e **recomeça do zero**. Na aula de 8 h, isso quase jogou fora 3h20 de processamento.

**Proposta:**
- Salvar os segmentos de cada canal ao terminar (ex.: `transcricao-canal1.parcial.json` na pasta da reunião) e, ao retomar, pular o canal pronto.
- Melhor ainda: salvar a cada bloco de 10 min (o `WhisperTranscritor` já divide em blocos) e retomar a partir do último bloco salvo.
- Apagar os parciais quando a reunião ficar `Pronto`; conferir o hash do áudio para não reaproveitar parcial de um áudio diferente.
- O texto parcial é dado de reunião: mesmo cuidado de LGPD da transcrição final.

### 2. Investigar trechos que somem da transcrição final
**Problema:** os canais encontram segmentos, mas a transcrição final sai com bem menos:

| Reunião | Canal 1 (mic) | Canal 2 (sistema) | Final |
|---|---|---|---|
| Aula de 8 h (18/12) | 4.858 | 1.785 | 3.843 |
| Teste de 2 min (19/12) | 10 | 5 | 0 |
| Teste de 25 s (19/12) | 1 | 0 | 0 |

**O que verificar:**
- Filtro de alucinação (`[Música]`, "Legendas pela comunidade Amara.org" etc.) e filtro de eco (RN15) no `AlinhadorPorTempo`: quantos segmentos cada um remove.
- Registrar no log quantos segmentos cada filtro descartou (sem o texto, que não vai para o log).
- Criar um teste com segmentos reais (anonimizados) para garantir que fala de verdade não é descartada.

### 3. Mostrar o progresso da transcrição na tela
**Problema:** a tela mostra só "Transcrevendo", sem progresso. Numa reunião longa parece travado.

**Proposta:**
- `IProgress` do `WhisperTranscritor` até a tela: "Transcrevendo: canal 2, bloco 12 de 48 (~1h10 restante)".
- Estimativa pelo tempo médio dos blocos já feitos.
- Limpar o `erro` antigo do `meta.json` quando o processamento recomeça (hoje fica a mensagem da tentativa anterior e parece que ainda está falhando), ou mostrar "tentativa 3" em vez do erro.

## Prioridade média

### 4. Notebook em suspensão durante a gravação
**Problema:** o app impede a suspensão automática por inatividade, mas **fechar a tampa** suspende do mesmo jeito. Não está claro o que acontece com o WASAPI e com a sincronia dos canais na volta.

**Proposta:** ouvir `SystemEvents.PowerModeChanged`; ao suspender, parar e salvar a gravação; ao voltar, avisar ("A gravação foi parada porque o computador entrou em suspensão"). Testar no notebook.

### 5. Iniciar com o Windows (opcional)
**Problema:** a transcrição só roda com o app aberto. Se o computador reinicia, a fila fica parada até alguém abrir o app.

**Proposta:** opção na tela para iniciar junto com o Windows, minimizado na bandeja (atalho em `shell:startup` ou chave `Run` do usuário). Desligada por padrão.

### 6. Calibrar o limite de silêncio (RN27)
**Situação:** o aviso de silêncio usa pico do microfone abaixo de 0,03 (~-30 dBFS) e do sistema abaixo de 0,01. No teste de 19/12, com conversa e TV no mesmo cômodo, o aviso apareceu (o som estava abaixo do limite).

**O que fazer:** acompanhar em reuniões reais. Se avisar à toa em reunião presencial com gente longe do notebook, baixar o limite do microfone ou torná-lo configurável. Se a parada automática de 30 min cortar reuniões com pausa longa, deixar só o aviso (`MinutosSilencioParar: 0`).

## Vídeo (Fase 4)

### 7. Teste numa chamada real longa
- Gravar uma chamada real (Teams/Meet) de 30 min ou mais com o vídeo ligado e desligado algumas vezes.
- Conferir: tamanho por hora, CPU/GPU, buracos no áudio, se a transcrição sai normal.
- Já testado: troca de tamanho da janela (cada mudança abre um trecho novo, sem perder imagem) e o teste curto no app (21 s, 1354x720, 5 fps).

### 8. Escolher codec e fps padrão
Pelos números da chamada real. Hoje: H.264, 5 fps, 720p, 500 kbps (~165–223 MB/h). O HEVC do notebook ignorou a taxa e gerou ~3x mais.

## Já resolvido (19/12/2026)

- **Modelo não encontrado** depois da mudança de TFM: o app procura o `models/` da raiz do repositório (commit `a8cd3b0`).
- **X só escondia o app e a gravação seguia** (causa da aula de 8 h): o X pergunta e para e salva a gravação; ícone vermelho e tempo no título; aviso com 10 min de silêncio, parada com 30 min, lembrete a partir de 2 h (RN27, commit `b8c2b5c`).
- **Fechar com transcrição na fila:** oferece continuar em segundo plano.
- **Lista de reuniões com status atrasado** quando dois recarregamentos chegavam juntos.
