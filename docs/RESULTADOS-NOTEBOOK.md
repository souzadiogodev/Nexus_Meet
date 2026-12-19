# Resultados da validação no notebook (Fase 0)

Execução do roteiro [VALIDACAO-NOTEBOOK.md](VALIDACAO-NOTEBOOK.md) em **15/12/2026**. Números copiados da saída dos programas, sem arredondar.

> Os áudios e transcrições de teste ficam em `validacao/` (fora do git) e contêm voz: apague quando terminar.

## Resumo

| Item | Resultado |
|---|---|
| Build | ✅ 0 avisos, 0 erros |
| Testes automáticos | ✅ 104 no total, 101 passaram, **0 falhas**, 3 ignorados (faltam modelos/áudios de integração) |
| Gravação mic + sistema (5 min) | ✅ sem buracos, sem perda de amostras, drift desprezível |
| Transcrição com `medium` | ✅ 0,44x–0,46x do tempo real (10 min de áudio ≈ 4 min 30 s) |
| Qualidade do `medium` em PT-BR | ✅ boa: nomes próprios e números certos, poucos erros |
| Gravação com fone Bluetooth | ✅ eco caiu de 18,1% para 3,9% · ⚠️ o mic do fone Bluetooth não serve (problema do fone, não do sistema; ver 5b) |
| Fone + mic do notebook | ✅ voz limpa, sem eco, drift −7 ms (**configuração recomendada**) |
| Loop de repetição do Whisper | ✅ corrigido com beam search (padrão 5), com teste de regressão (ver 5c) |
| Modelo padrão escolhido | **`ggml-medium.bin`** |

## 1. Máquina

| Item | Notebook |
|---|---|
| CPU | AMD Ryzen 7 5825U with Radeon Graphics |
| Núcleos / threads | 8 / 16 |
| RAM | 15,4 GB |
| Microfone | Grupo de microfones (Realtek(R) Audio) |
| Saída (loopback) | Alto-falantes (Realtek(R) Audio) |
| .NET SDK | 10.0.301 |

## 2. Build e testes (passos 2 e 4.1)

```
dotnet build  → Compilação com êxito. 0 Aviso(s), 0 Erro(s)
dotnet test   → Aprovado! total: 104 · falhou: 0 · concluído com êxito: 101 · ignorados: 3 · duração: ~4–5 s
```

O roteiro esperava 99 testes; hoje são 104 (testes novos dos refactors recentes). Rodado de novo depois de trocar o modelo padrão para `medium`: mesmo resultado.

Ignorados (dependem de arquivos fora do git, passo 4.2):

| Teste | Motivo |
|---|---|
| `AudioTests.Integracao_transcreve_audio_real` | Modelo tiny ou `NEXUSMEET_AUDIO_TESTE` ausente |
| `DiarizacaoTests.Integracao_separa_duas_vozes_entre_blocos` | Modelos ou `NEXUSMEET_DIALOGO` ausentes |
| `DiarizacaoTests.Integracao_reconhece_voz_cadastrada` | Modelos ou `NEXUSMEET_DIALOGO` ausentes |

## 3. Modelos

| Arquivo | Tamanho | SHA-256 | Tempo de download |
|---|---|---|---|
| `ggml-medium.bin` | 1.463 MB | `6C14D5ADEE5F86394037B4E4E8B59F1673B6CEE10E3CF0B11BBDBEE79C156208` | 51 s |

Ainda não baixados: `ggml-tiny.bin`, `ggml-small.bin`, `pyannote-segmentation-3-0.onnx`, `3dspeaker-eres2net-base.onnx`.

## 4. Gravação mic + sistema (passo 6)

Cenário **B (sem fone, som pelos alto-falantes)**: 1 min em silêncio, depois uma palestra TEDx em português no YouTube, com fala por cima em alguns momentos.

```
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao/grav-teste.wav --minutos 5
```

| Métrica | B) Sem fone | Referência | |
|---|---|---|---|
| Duração gravada | 00:04:59 | ~5:00 | ✅ |
| Formato mic / sistema | 48000 Hz 2ch / 48000 Hz 2ch | só registrar | ✅ |
| Buracos: microfone | 0,0 s (0,0%) | perto de 0% | ✅ |
| Buracos: sistema (loopback) | 0,0 s (0,0%) | alto no silêncio é normal | ✅ |
| Drift: microfone | 0 ms | < ±200 ms em 5 min | ✅ |
| Drift: sistema | −19 ms | negativo é normal | ✅ |
| Descartado (mic / sistema) | 0 / 0 | 0 / 0 | ✅ |
| Atividade só microfone | 0,3% | | |
| Atividade só sistema | 48,7% | | |
| Atividade os dois ao mesmo tempo | 18,1% | sem fone fica alto = eco | ⚠️ esperado |

Arquivo gerado: `validacao/grav-teste.wav` (18,3 MB).

**O que está bom:** os dois dispositivos foram detectados sozinhos, a captura não perdeu nenhum trecho, os canais ficaram sincronizados os 5 min inteiros e o silêncio do loopback foi preenchido sem buracos.

## 5. Transcrição com `medium` (passo 7, usando a gravação acima)

```
dotnet run --project tools/ValidacaoWhisper -c Release -- --modelo models\ggml-medium.bin --audio validacao\grav-teste.wav --canal <1|2> --saida validacao\medium-c<1|2>.md
```

| Canal | Conversão | Carga do modelo | Transcrição | Fator tempo real | Estimativa 10 min | Segmentos |
|---|---|---|---|---|---|---|
| 1 (mic) | 0,1 s | 1,4 s | 131,8 s | **0,44x** | 04:24 | 51 |
| 2 (sistema) | 0,2 s | 1,4 s | 137,3 s | **0,46x** | 04:35 | 50 |

Condição: na tomada, threads automáticas, modelo carregado do SSD.

**O que está bom:**
- Mais de 2x mais rápido que o tempo real: uma reunião de 1 h transcreve em ~27 min por canal.
- O modelo carrega em 1,4 s.
- Canal 2 (áudio limpo do sistema): nomes próprios ("Joel Moraes", "Gustavo Borges"), números ("vinte anos", "2011", "dois metros e quatro") e frases longas saíram corretos.
- No minuto de silêncio o canal 2 saiu como `[silêncio]`, sem frase inventada.
- Canal 1: as falas ditas por cima do vídeo (≈ 02:23 a 02:37) foram transcritas certinhas.

**Erros observados (poucos):**

| Canal | Transcrito | Correto | Causa provável |
|---|---|---|---|
| 2 | "auto performance" | alta performance | palavra parecida |
| 2 | "expoência" | provavelmente "expressão" (não conferido no vídeo) | palavra rara |
| 1 | "devém" | devendo | eco pelo alto-falante |
| 1 | "prazo de igualdade" | prazo de validade | eco pelo alto-falante |
| 1 | `[música de fundo]` no minuto de silêncio | (nada) | ruído ambiente do mic |

## 5b. Gravação e transcrição COM fone (cenário A)

Headset Bluetooth **thinkplus GM2 pro**: mic do headset (`--mic Headset`) + loopback dos fones. Mesmo roteiro: 1 min de silêncio, depois a palestra, com frases faladas no mic.

```
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao/grav-fone.wav --minutos 5 --mic Headset
```

| Métrica | A) Com fone (BT) | B) Sem fone | Referência | |
|---|---|---|---|---|
| Duração gravada | 00:04:58 | 00:04:59 | ~5:00 | ✅ |
| Formato mic / sistema | 16000 Hz 1ch / 48000 Hz 2ch | 48000 Hz 2ch / 48000 Hz 2ch | só registrar | |
| Buracos: microfone | 0,3 s (0,1%) | 0,0 s (0,0%) | perto de 0% | ✅ |
| Buracos: sistema (loopback) | 40,5 s (13,6%) | 0,0 s (0,0%) | alto no silêncio é normal | ✅ (é o minuto de silêncio) |
| Drift: microfone | **−580 ms** | 0 ms | < ±200 ms em 5 min | ⚠️ |
| Drift: sistema | −40.770 ms | −19 ms | negativo é normal | ✅ |
| Descartado (mic / sistema) | 0 / 0 | 0 / 0 | 0 / 0 | ✅ |
| Atividade só microfone | 0,6% | 0,3% | | |
| Atividade só sistema | 66,8% | 48,7% | | |
| Atividade os dois ao mesmo tempo | **3,9%** | 18,1% | sem fone fica alto = eco | ✅ eco caiu ~5x |

Transcrição com `medium`:

| Canal | Carga do modelo | Transcrição | Fator tempo real | Estimativa 10 min | Segmentos |
|---|---|---|---|---|---|
| 1 (mic do headset) | 1,5 s | 107,8 s | 0,36x | 03:36 | 24 |
| 2 (sistema) | 1,4 s | 151,1 s | 0,51x | 05:03 | 57 |

**O que está bom:**
- Com fone o eco quase sumiu: atividade simultânea caiu de 18,1% para 3,9%.
- Canal 2 ficou ainda melhor que sem fone: "alta performance" saiu certo (sem fone tinha saído "auto performance"), nomes e números corretos.
- Silêncio do loopback preenchido sem desalinhar os canais (os 40,5 s de "buraco" são o minuto sem som, como esperado).

**⚠️ Problema:** o canal 1 (mic Bluetooth) saiu inteiro como `[silêncio]`; as frases faladas no mic não apareceram.

### Diagnóstico: fone ou sistema?

Teste de 45 s gravando o mic do headset **ao mesmo tempo** em duas versões: o áudio **bruto** que o Windows entrega (formato do dispositivo) e o áudio **convertido** pela `FonteCaptura` do Nexus Meet. O usuário contou de 1 a 20 em voz alta.

| Medida | Bruto (Windows) | Convertido (Nexus Meet) |
|---|---|---|
| Formato | IEEE float 32 bits, 16000 Hz, 1 canal | PCM 16 bits, 16000 Hz, 1 canal |
| Picos a cada 10 s (dBFS) | −16 · −51 · −34 · −44 · −42 | −16 · −51 · −34 · −44 · −42 |
| Duração | 45,00 s (relógio do PC: 45,33 s) | 45,00 s, 0 amostras descartadas |
| Transcrição (`medium`) | `[silêncio]` | `[silêncio]` |
| Pacotes do driver | 8977, **412 com "descontinuidade"** | — |

Configuração do Windows no momento do teste:

| Microfone | Volume | Mudo |
|---|---|---|
| Headset (thinkplus-GM2 pro) | 60% (−7,6 dB) | não |
| Grupo de microfones (Realtek) | 85% (+15,0 dB) | não |

**Conclusão: o problema é o fone, não o sistema.**
- A conversão do Nexus Meet é fiel: bruto e convertido têm exatamente os mesmos níveis e a mesma duração.
- O próprio driver Bluetooth sinalizou 412 falhas em 45 s.
- Mesmo com fala em voz alta, o sinal do mic do headset fica entre −34 e −51 dBFS, baixo demais para o Whisper (a fala no mic do notebook chegou a −16 dBFS).
- Causa provável: mic Bluetooth em modo viva-voz (HFP, 16 kHz, qualidade de telefone), com o volume de entrada também baixo (60%).
- O mesmo código, com o mic do notebook, transcreveu a fala corretamente (seção 5).

**Recomendação:** gravar com **fone para ouvir + mic do notebook** (ou um mic USB/com fio). Mic de fone Bluetooth não serve para gravação.

**Atenção no app:** sem escolha, o `GravadorNAudio` usa o microfone padrão de **comunicações** do Windows. Com o fone conectado, esse padrão passa a ser o mic do headset (o padrão de console continua sendo o Realtek).

**✅ Resolvido: escolha do microfone na tela.**
- Campo "Microfone" na tela principal, com "Padrão do Windows (dispositivo atual)" e os microfones conectados. A lista se atualiza ao abrir e fica travada durante a gravação.
- A escolha fica salva por máquina em `%LOCALAPPDATA%\NexusMeet\preferencias.json` (`PreferenciasLocais`). Prioridade: tela > `Audio.DispositivoMicrofone` > padrão do Windows.
- Microfone escolhido e desconectado: aparece como "(não conectado)", e ao gravar o app explica o que fazer (`MicrofoneNaoEncontradoException`).
- O nome exato tem prioridade sobre parte do nome (`DispositivosAudio.Escolher`), porque o fone expõe dois "Headset (...)" parecidos.
- Conferido no app aberto no notebook: a lista mostrou "Padrão do Windows (Headset thinkplus-GM2 pro)", "Grupo de microfones (Realtek)" (selecionado, vindo da preferência) e "Headset (thinkplus-GM2 pro)". Abrir a lista não alterou a preferência salva.
- Testes: `EscolhaMicrofoneTests` (10). Suíte completa: **123 testes, 119 passaram, 0 falhas, 4 ignorados**.

## 5c. Configuração recomendada: fone para ouvir + mic do notebook

Mic do notebook (Realtek), hoje escolhido na tela. Gravação de 2 min: 10 s de silêncio, depois a palestra tocando no fone, com o usuário falando no mic do notebook.

```
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao/grav-fone-micnote.wav --minutos 2 --mic Realtek
```

| Métrica | Fone + mic do notebook | Referência | |
|---|---|---|---|
| Duração gravada | 00:01:59 | ~2:00 | ✅ |
| Formato mic / sistema | 48000 Hz 2ch / 48000 Hz 2ch | | ✅ |
| Buracos: microfone | 0,0 s (0,0%) | perto de 0% | ✅ |
| Buracos: sistema | 10,1 s (8,5%) | = os 10 s de silêncio | ✅ |
| Drift: microfone | −7 ms | < ±200 ms | ✅ (Bluetooth deu −580 ms) |
| Drift: sistema | −10.407 ms | negativo é normal | ✅ |
| Descartado (mic / sistema) | 0 / 0 | 0 / 0 | ✅ |
| Atividade só mic / só sistema / os dois | 1,6% / 70,9% / 8,5% | | ✅ (os 8,5% são o usuário falando por cima, sem vazamento: ver abaixo) |

| Canal | Transcrição | Fator tempo real |
|---|---|---|
| 1 (mic do notebook) | ✅ só as falas do usuário, **nenhuma frase do vídeo vazou**; silêncio marcado como `[Som do computador]` | 0,35x |
| 2 (sistema) | ⚠️ loop do Whisper: "E ele tinha um problema de câncer." repetido de 0:30 até o fim | 0,65x |

**O que está bom:** essa é a melhor configuração testada. A voz do usuário sai limpa, sem eco e sem vazamento do vídeo, e o drift fica desprezível.

### Loop de repetição do Whisper (canal 2)

Investigação no mesmo áudio:

| Teste | Resultado |
|---|---|
| Níveis do canal 2 | sinal forte e contínuo de 0:10 ao fim (picos −1 dBFS), sem saturação (0 amostras > 0,99) |
| O áudio se repete? | não: semelhança máxima entre trechos de 1 s ≤ 0,33 |
| `WithNoContext()` | ❌ continua em loop |
| Começando em 25 s (greedy) | ✅ perfeito, 14 segmentos, 0 repetições |
| Áudio inteiro com **beam search** | ✅ destrava: uma repetição curta (18–26 s) e depois se recupera; mesmo tempo (~77 s) |

**Conclusão:** o áudio está bom. É uma falha conhecida da decodificação *greedy* do Whisper: ele travou depois do silêncio inicial, quando a fala começou no meio de uma frase. Hoje o app (`WhisperTranscritor`) e o `ValidacaoWhisper` usam greedy, sem nenhuma proteção contra loop.

**✅ Corrigido: beam search no app e na ferramenta.**
- Novo `DecodificacaoWhisper.ComFeixe(...)`, usado pelo `WhisperTranscritor` e pelo `ValidacaoWhisper`.
- Nova opção `Whisper.TamanhoFeixe`: padrão 5, 1 = greedy, máximo 8. No `ValidacaoWhisper`, `--feixe <1-8>`.
- Teste de regressão `AudioTests.Integracao_nao_entra_em_loop_de_repeticao`. Usa `models/ggml-medium.bin` e a variável `NEXUSMEET_AUDIO_LOOP` com este áudio; sem eles, o teste é ignorado.

| Teste de regressão (caminho real do app) | Resultado | Tempo |
|---|---|---|
| Antes (greedy) | ❌ falhou: frase repetida até o fim | 1 min 20 s |
| Depois (beam search 5) | ✅ passou, sem loop | 1 min 12 s |

Testes unitários novos em `DecodificacaoWhisperTests`: o padrão não é greedy, o feixe é limitado entre 1 e 8 e um construtor nulo é rejeitado. Suíte completa depois da mudança: **113 testes, 109 passaram, 0 falhas, 4 ignorados** (integração sem os arquivos).

Melhorias possíveis, ainda não feitas: descartar no `AlinhadorPorTempo` segmentos iguais repetidos em sequência, e ligar o VAD (passo 8), que corta o silêncio antes do Whisper.

Observação: nesse áudio, os tempos do Whisper começaram em 0:00, embora a fala só comece em 0:10. Vale conferir no app se o alinhamento entre canais compensa isso.

## 6. Pontos de atenção (não bloqueiam)

- **Eco sem fone:** o canal do microfone captou a palestra inteira pelos alto-falantes (18,1% de atividade simultânea). Falta a gravação **A, com fone**, para comparar.
- **Marcação no silêncio do mic:** o Whisper escreveu `[música de fundo]` no minuto de silêncio do canal 1. Isso é anotação, não frase inventada; o passo 8 (VAD) decide se precisa filtrar.

## 7. Decisões

| Pergunta | Resposta |
|---|---|
| Modelo padrão do notebook | **medium** (`appsettings.json` e padrão em `OpcoesNexusMeet.cs`) |
| Threads | automático (0): já fica abaixo de 0,5x |
| Precisa de VAD? | a decidir no passo 8 |
| Gravar sempre com fone? | provavelmente sim; confirmar com a gravação A |

## 8. Pendente

- [ ] Gravação A (com fone) e comparação de eco
- [ ] Passo 4.2: baixar `tiny` + modelos de diarização e gerar áudios de teste
- [ ] Passo 8: alucinação no silêncio (VAD)
- [ ] Passo 9: teste de ponta a ponta no app
- [ ] Opcional: `medium` na bateria

## 9. Vídeo da janela: primeiro teste do protótipo (Fase 4, 19/12/2026)

`tools/ValidacaoVideo`, 1 min gravando a janela do Windows Terminal (texto mudando o tempo todo), com o áudio sendo gravado junto pelo `GravadorNAudio`. Janela de 1483x762, reduzida para **1400x720**, 5 fps, 500 kbps. `--alternar` liga e desliga o vídeo a cada 15 s (ou 30 s).

| Medida | H.264 | HEVC |
|---|---|---|
| Trechos | 2 × 15 s (0–15 s e 30–45 s) | 1 × 30 s |
| Tamanho | 0,8 MB + 0,9 MB | 5,3 MB |
| **Projeção por hora** | **165–213 MB/h** ✅ | 638 MB/h ❌ |
| Quadros gravados / recebidos | 61/131 e 64/136 (limite de 5 fps funcionando) | 126/267 |
| Duração dos `.mp4` | 14 s e 15 s (bate com o trecho) | — |
| CPU do processo com vídeo | 0,4%–0,7% | 0,5% |
| CPU só com áudio | 0,1% | — |
| Buracos no microfone | **0** (com e sem vídeo) | **0** |

**Conclusões:**
- Ligar e desligar o vídeo no meio da gravação não afetou o áudio: nenhum buraco no microfone.
- O encoder roda na GPU (Radeon integrada): o processo quase não usa CPU, então sobra CPU para o Whisper.
- H.264 ficou dentro da meta. O HEVC do notebook ignorou a taxa pedida e gerou ~3x mais: **usar H.264**.
- Corrigido durante o teste: com a tela parada o Windows não manda quadros, e o `.mp4` terminava antes do trecho (8 s em vez de 15 s). Agora o último quadro é repetido na parada.
- O microfone leva ~0,4 s para começar a entregar áudio. Isso é normal e não conta como buraco.

**Falta:** 10 min numa chamada real (rostos e tela compartilhada gastam mais que texto) e o teste com a janela mudando de tamanho.
