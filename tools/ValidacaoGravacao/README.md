# ValidacaoGravacao (Fase 0)

Console que grava **microfone (canal 1)** e **áudio do sistema (canal 2, loopback)** em WAV 16 kHz / 16 bits / estéreo, já no formato do Nexus Meet, e mede os riscos de áudio documentados em [ARQUITETURA.md](../../docs/ARQUITETURA.md#áudio-cuidados).

> ⚠ Avise os participantes e peça consentimento antes de gravar qualquer reunião (ver [LGPD.md](../../docs/LGPD.md)). As gravações ficam fora do git (`*.wav` no `.gitignore`).

## Uso

```
dotnet run --project tools/ValidacaoGravacao -- --listar
dotnet run --project tools/ValidacaoGravacao -- --saida teste.wav --minutos 5
```

| Opção | Descrição |
|---|---|
| `--saida` | Arquivo `.wav` (obrigatório); não sobrescreve sem `--sobrescrever` |
| `--minutos` | Duração máxima, 1–240 (padrão 5); Ctrl+C encerra antes |
| `--mic` | Parte do nome do microfone (padrão: microfone de comunicação do Windows) |
| `--listar` | Lista microfones e saídas |

## O que é medido

| Métrica | Risco validado |
|---|---|
| **Buracos preenchidos** por canal | O loopback não entrega dados no silêncio; o gravador completa com silêncio pelo relógio do PC |
| **Drift** (tempo entregue − relógio) | Relógios diferentes entre mic, placa de som e PC |
| **Atividade simultânea** | Eco: sem fone de ouvido, o mic capta a voz que sai do alto-falante |
| Grava no disco a cada 1 s | Perda máxima de ~1 s em queda de energia |

## Como funciona

1. Captura com `WasapiRecorder` (NAudio 3), em modo compartilhado.
2. Cada fonte é convertida para mono e reamostrada para 16 kHz (`WdlResampler`) em tempo real.
3. A cada 100 ms, grava no WAV a quantidade de amostras que o **relógio do PC** indica (com 300 ms de margem). O que uma fonte não entregou vira silêncio, então os dois canais ficam sempre alinhados.

## Roteiro de teste da Fase 0

1. **Online com fone:** reunião de teste de 5 min. Esperado: pouca atividade simultânea.
2. **Online sem fone:** mesma reunião. Esperado: atividade simultânea alta (eco).
3. **Silêncio:** 2 min sem tocar nada. Esperado: loopback ~100% preenchido, sem erro.
4. **Longa:** 60 min. Verificar se o drift cresce.
5. Transcrever cada canal com `ValidacaoWhisper --canal 1` e `--canal 2` e comparar.

## Resultados

| Cenário | Duração | Buracos loopback | Drift mic | Simultânea | Observação |
|---|---|---|---|---|---|
| Alto-falante, voz sintética 2× | 1 min | 19,2 s (32%) | −15 ms | 0% | Canal 2 transcrito corretamente; mic sem captação útil |

**Conclusões do primeiro teste:**
- O preenchimento funciona: o loopback ficou mudo em 32% do tempo e os canais continuaram alinhados (o texto do canal 2 aparece nos tempos certos).
- Drift do microfone em 1 min: −15 ms (desprezível; repetir em 60 min).
- **Alucinação confirmada:** no canal sem fala, o Whisper gerou `[MÚSICA]`. O VAD e um filtro de marcações entre colchetes são obrigatórios na Fase 1.
