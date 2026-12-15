# ValidacaoWhisper (Fase 0)

Console que transcreve um áudio em PT-BR com Whisper.net e mede o tempo, para escolher o modelo padrão de cada máquina. Roda 100% local.

## Uso

```
dotnet run --project tools/ValidacaoWhisper -- --modelo models/ggml-small.bin --audio caminho/reuniao.wav
```

| Opção | Descrição |
|---|---|
| `--modelo` | Arquivo `ggml-*.bin` (obrigatório) |
| `--audio` | `.wav`, `.mp3`, `.m4a` ou `.flac` (obrigatório); convertido para 16 kHz mono |
| `--idioma` | Padrão `pt` |
| `--canal` | `1` ou `2`: transcreve só um canal de um WAV estéreo |
| `--threads` | Padrão: núcleos lógicos |
| `--saida` | Salva a transcrição em um `.md` |
| `--sha256` | Confere o hash do modelo antes de usar (recomendado) |

Saída: transcrição com tempo, tempo de cada etapa, **fator tempo real** (tempo de transcrição ÷ duração do áudio) e estimativa para 10 min.

## Modelos (SHA-256 oficiais)

Baixar de `https://huggingface.co/ggerganov/whisper.cpp/resolve/main/<arquivo>` para `models/` e conferir com `--sha256`:

| Arquivo | SHA-256 |
|---|---|
| `ggml-tiny.bin` | `be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21` |

> Os hashes dos demais modelos estão na API do Hugging Face (`/api/models/ggerganov/whisper.cpp/tree/main`, campo `lfs.oid`).

## Resultados

| Máquina | Modelo | Áudio | Fator tempo real | Observação |
|---|---|---|:-:|---|
| PC (12 threads, CPU) | `tiny` | 19 s, voz sintética pt-BR | 0,03x | 1 erro em 38 palavras |
| PC | `small` | 10 min reais | — | a medir |
| PC | `medium` | 10 min reais | — | a medir |
| Notebook | `small` | 10 min reais | — | a medir |
