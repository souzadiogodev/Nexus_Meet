# NexusMeet.Infrastructure

Implementações das interfaces do Core (NAudio, Whisper.net, sherpa-onnx, arquivos).

- `Audio/`: GravadorNAudio (mic + loopback)
- `Transcricao/`: WhisperTranscritor
- `Diarizacao/`: SherpaDiarizador (Fase 2)
- `Alinhamento/`: AlinhadorPorTempo
- `Exportacao/`: MarkdownExportador, JsonExportador
- `Persistencia/`: RepositorioEmPastas
- `Processamento/`: FilaProcessamento (BackgroundService)
