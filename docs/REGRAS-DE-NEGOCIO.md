# Regras de Negócio

Regras que o sistema deve respeitar independentemente da tecnologia usada. Cada regra tem um identificador único (`RNxx`), citado nos [Casos de Uso](CASOS-DE-USO.md) e no código.

## Gravação

| ID | Regra |
|---|---|
| **RN01** | Toda reunião pertence a exatamente **um cliente**. |
| **RN02** | Não é permitido iniciar uma gravação sem **consentimento** confirmado; o valor fica registrado em `meta.json` (`consentimento = true`). |
| **RN03** | O título é obrigatório, com 3 a 100 caracteres. |
| **RN04** | Cada máquina pode ter **uma única gravação ativa** por vez. |
| **RN05** | O identificador da reunião segue o formato `AAAA-MM-DD_HHmm_<slug>`. O slug é o título em minúsculas, sem acentos, com espaços e caracteres inválidos trocados por `-`, até 50 caracteres. Em caso de colisão, acrescenta-se `-2`, `-3`... |
| **RN06** | O canal 1 é sempre o **microfone** e o canal 2 é sempre o **áudio do sistema**. Em reunião presencial, o canal 2 é ignorado se estiver em silêncio. |
| **RN07** | O status só muda para `Gravado` **depois** que o arquivo de áudio está fechado e com o tamanho e o hash registrados no `meta.json`. |
| **RN08** | Gravações com menos de **10 segundos** de áudio útil são descartadas, com aviso ao usuário. |

## Processamento

| ID | Regra |
|---|---|
| **RN09** | Só entram na fila reuniões com status `Gravado` cujo áudio local confere com o tamanho e o hash do `meta.json` (sincronização completa). |
| **RN10** | Ao iniciar o processamento, a máquina grava `Processando`, seu nome em `maquina` e a hora em `processandoDesde`. |
| **RN11** | Uma reunião em `Processando` há mais de `RetomarProcessandoAposHoras` (padrão 6 h) pode ser retomada por outra máquina. |
| **RN12** | Trechos sem voz (VAD) não são enviados ao transcritor. |
| **RN13** | Uma reunião é processada no máximo `MaxTentativas` vezes (padrão 3) de forma automática; depois fica em `Erro` até o usuário pedir reprocessamento, que zera o contador. |
| **RN14** | Segmentos do canal 1 recebem o falante `NomeUsuario` da configuração ("Você" se vazio). Na Fase 1, segmentos do canal 2 recebem "Outros". Na Fase 2, recebem o falante diarizado com **maior sobreposição de tempo**. |
| **RN15** | Se dois segmentos de canais diferentes tiverem texto com similaridade ≥ 80% e começarem com menos de 2 s de diferença, mantém-se apenas o do canal 2 (eco). |
| **RN16** | Uma reunião só fica `Pronto` quando `transcricao.md` **e** `transcricao.json` foram gravados com sucesso. |

## Recuperação e multi-máquina

| ID | Regra |
|---|---|
| **RN17** | Ao abrir o app, reuniões em `Gravando` **desta máquina** têm o cabeçalho do WAV reparado e passam para `Gravado`. |
| **RN18** | Ao abrir o app, reuniões em `Processando` **desta máquina** voltam para `Gravado`. |
| **RN19** | Renomear um falante altera apenas o mapa `falantes` do `meta.json` e regera o `.md`/`.json`; o áudio e os tempos não mudam. |

## Retenção e privacidade

| ID | Regra |
|---|---|
| **RN20** | Áudios com mais de `ApagarAudioAposDias` (padrão 90) são apagados; a transcrição e o `meta.json` são mantidos, com `audio.arquivo = null`. |
| **RN21** | Nenhum áudio sai da máquina por ação do app. Apenas o texto pode ser lido por ferramentas externas (Claude/MCP), por decisão do usuário. |
| **RN22** | Um pedido de exclusão de participante é atendido apagando a pasta inteira da reunião. |
| **RN23** | A compressão para `.opus` (opcional) só ocorre com a reunião `Pronto`. O WAV só é apagado depois que o `.opus` está gravado e registrado no `meta.json` com tamanho e hash; os dois canais são mantidos separados. |
| **RN24** | A impressão de voz de uma pessoa só é guardada com o consentimento dela, confirmado na tela. Fica só na máquina local, criptografada, e pode ser apagada a qualquer momento. Um nome reconhecido pela voz nunca substitui um nome definido pelo usuário. |
| **RN25** | A ata automática via API é desligada por padrão. Só com ela ligada o texto da reunião (nunca o áudio) sai da máquina. Reuniões maiores que o limite configurado não são cortadas: a ata não é gerada. |
| **RN26** | O vídeo da janela da chamada é opcional: cada reunião começa sem vídeo, e ele só liga e desliga **durante** uma gravação de áudio, quantas vezes o usuário quiser (cada vez gera um trecho `.mp4`). Nenhuma falha do vídeo (janela fechada, erro do encoder, pouco espaço em disco) interrompe o áudio. O vídeo fica **só na máquina que gravou**, fora da `PastaRaiz` (que pode ser sincronizada), nunca sai dela e não aparece no `meta.json`. Tem retenção própria (`Video:ApagarAposDias` e `Video:LimiteGb`) e é apagado junto com a reunião (RN08, RN22). |
| **RN27** | Uma gravação nunca fica ativa sem o usuário perceber. Enquanto grava, o ícone da bandeja fica vermelho e o título da janela mostra o tempo e a reunião. Fechar a janela (X) ou sair pela bandeja **pergunta antes** e, se confirmado, **para e salva** a gravação; desligar o Windows também para e salva. Minimizar continua gravando, com aviso. Com os dois canais em silêncio por `Audio:MinutosSilencioAviso` (padrão 10 min), o app avisa; por `Audio:MinutosSilencioParar` (padrão 30 min), para e salva sozinho. A partir de `Audio:HorasLembreteGravacao` (padrão 2 h), lembra a cada hora que ainda está gravando. Ao fechar com transcrição na fila, oferece continuar em segundo plano, porque a transcrição só roda com o app aberto. Zero desliga cada aviso. |
