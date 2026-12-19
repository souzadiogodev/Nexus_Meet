# Arquitetura

## Princípios

1. **Tudo local**: gravação, transcrição e diarização rodam na máquina. A nuvem não é obrigatória.
2. **Processar depois de gravar**: sem tempo real. É mais simples e mais preciso. Ao clicar em Parar, a reunião entra na fila.
3. **Interfaces no Core**: dá para trocar o Whisper por uma API, ou o sherpa pelo pyannote, sem mexer na UI.
4. **Arquivos em vez de banco**: pastas + JSON + Markdown. O Claude lê direto. O SQLite só entra se a busca ficar lenta.
5. **Começar simples**: cada fase precisa ser útil sozinha (ver [ROADMAP.md](ROADMAP.md)).

## Solução

```
NexusMeet.sln
├─ src/
│  ├─ NexusMeet.Core              // sem dependências externas
│  │  ├─ Models/
│  │  │  ├─ Reuniao.cs            (Id, Cliente, Titulo, Inicio, Duracao, Status, Participantes)
│  │  │  ├─ Segmento.cs           (Inicio, Fim, Falante, Texto, Canal)
│  │  │  ├─ Falante.cs            (Id, Nome?, Origem: Microfone|Sistema|Diarizado)
│  │  │  └─ StatusReuniao.cs      (Gravando, Gravado, Processando, Pronto, Erro)
│  │  └─ Abstractions/
│  │     ├─ IGravador.cs
│  │     ├─ Video.cs               (IGravadorVideo, JanelaCaptura, TrechoVideo — fase 4)
│  │     ├─ ITranscritor.cs
│  │     ├─ IDiarizador.cs
│  │     ├─ IAlinhador.cs
│  │     ├─ IExportador.cs
│  │     └─ IRepositorioReunioes.cs
│  │
│  ├─ NexusMeet.Infrastructure
│  │  ├─ Audio/GravadorNAudio.cs             (WASAPI mic + loopback, 2 canais)
│  │  ├─ Audio/EscritorSincronizado.cs       (intercala os canais pelo relógio do PC)
│  │  ├─ Audio/ArquivoWav.cs                 (hash e reparo do cabeçalho)
│  │  ├─ Transcricao/WhisperTranscritor.cs   (Whisper.net)
│  │  ├─ Diarizacao/SherpaDiarizador.cs      (sherpa-onnx)
│  │  ├─ Alinhamento/AlinhadorPorTempo.cs
│  │  ├─ Exportacao/MarkdownExportador.cs
│  │  ├─ Exportacao/JsonExportador.cs
│  │  ├─ Persistencia/RepositorioEmPastas.cs, LeitorTranscricaoJson.cs
│  │  ├─ Gravacao/ServicoGravacao.cs        (UC01/UC02: RN02, RN08; liga/desliga o vídeo, RN26)
│  │  ├─ Gravacao/MonitorGravacao.cs        (RN27: aviso de silêncio, parada por silêncio, lembrete)
│  │  ├─ Video/ArquivosVideo.cs, RegrasVideo.cs  (pasta local, trechos.json, retenção do vídeo)
│  │  ├─ Processamento/FilaProcessamento.cs  (BackgroundService)
│  │  ├─ Processamento/ProcessadorReuniao.cs, AcoesReuniao.cs, EditorFalantes.cs
│  │  ├─ Ata/ResumidorClaude.cs, ServicoAta.cs  (fase 3, opcional)
│  │  └─ Comum/CaminhosApp.cs, ArquivosSeguros.cs
│  │
│  ├─ NexusMeet.App                // WinForms
│  │  ├─ Program.cs                (Host + DI + config)
│  │  ├─ FrmPrincipal              (Cliente ▼ | Título | Gravar/Parar | bandeja + status)
│  │  ├─ PainelReunioes            (lista e menu de cada reunião)
│  │  ├─ FrmFalantes               (renomear "Falante 2" → "Bruno")
│  │  └─ FrmVozes                  (vozes cadastradas)
│  │
│  ├─ NexusMeet.Video (fase 4)     // captura da janela (WinRT), separado do resto
│  │  ├─ GravadorVideoWindows.cs   (IGravadorVideo: trechos, troca de tamanho, disco, paradas automáticas)
│  │  ├─ CapturaTrecho.cs          (Windows.Graphics.Capture → H.264 pela GPU, Media Foundation)
│  │  └─ Interop.cs                (lista de janelas, D3D11)
│  │
│  └─ NexusMeet.Mcp (fase 3)       // servidor MCP opcional
│     └─ Tools: listar_clientes, listar_reunioes, buscar, obter_reuniao
│
└─ tests/
   └─ NexusMeet.Tests              (alinhador, exportadores, repositório)
```

Dependências: `App → Video → Infrastructure → Core`, `Mcp → Infrastructure → Core`. O Core não referencia ninguém. Só o `NexusMeet.Video` e o App usam o TFM `net10.0-windows10.0.22621.0` (APIs WinRT de captura); o resto continua em `net10.0-windows`.

A tela não tem regra de negócio: ela chama serviços da Infrastructure (`ServicoGravacao`, `AcoesReuniao`, `EditorFalantes`, `ServicoAta`), que dependem só das interfaces do Core (`IGravador`, `ITranscritor`, `IDiarizador`, `IResumidor`, `ICompressorAudio`, `ILeitorTranscricao`, `IRepositorioReunioes`). Quais recursos opcionais existem (diarização, ata) é decidido uma vez no `Program.cs`.

## Fluxo de uma reunião

1. O usuário escolhe o cliente, digita o título e clica em **Gravar**.
2. O `GravadorNAudio` captura:
   - **Canal 1**: microfone (você)
   - **Canal 2**: loopback do sistema (os outros participantes, em reunião online)
   - Em reunião presencial, o canal 2 fica em silêncio e é ignorado.
   - Captura em 48 kHz float (padrão WASAPI), convertida para **16 kHz / 16 bits** por canal antes de gravar.
   - O loopback **não entrega dados quando o sistema está em silêncio**: o gravador preenche os buracos com silêncio, usando o relógio do microfone como referência, para manter os canais sincronizados (ver [Áudio](#áudio-cuidados)).
   - Enquanto grava: impede a suspensão do Windows (`SetThreadExecutionState`), mostra um ícone na bandeja e o nível de áudio.
3. Clica em **Parar**: fecha o `audio.wav` e só **depois** grava o `meta.json` com `Status = Gravado`, mais o tamanho e o hash do áudio (para detectar sync incompleto).
4. A `FilaProcessamento` pega as reuniões em `Gravado` (de forma atômica, ver [MULTI-MAQUINA.md](MULTI-MAQUINA.md)), troca o status para `Processando` e:
   0. **VAD/filtro de silêncio**: descarta trechos sem voz, para o Whisper não "alucinar" (ex.: "Legendas pela comunidade Amara.org").
   1. **Transcreve** cada canal (Whisper, `language=pt`), gerando segmentos com tempo.
   2. **Diariza** (fase 2), gerando trechos `[inicio, fim, falanteX]`.
   3. **Alinha**: cada segmento recebe o falante com maior sobreposição de tempo.
      - Canal 1 → `NomeUsuario` da config (ex.: "Ana"); "Você" se não configurado. Sem diarização.
      - Fase 1 (sem diarização): canal 2 → "Outros".
      - Eco: se o mesmo texto aparecer nos dois canais com tempos próximos (sem fone de ouvido), fica só o do canal 2.
      - Canal 2 ou presencial → diarização → "Falante N".
   4. **Exporta** `transcricao.json` + `transcricao.md`.
   5. Marca `Status = Pronto` (ou `Erro`, com a mensagem no `meta.json`).
   6. Falha: até **3 tentativas** (`tentativas` no meta); depois fica em `Erro` até reprocessar pela tela.

### Recuperação ao abrir o app
- Reunião em `Gravando` desta máquina (app fechou ou faltou energia): corrige o cabeçalho do `.wav` com o tamanho real e marca `Gravado`.
- Reunião em `Processando` desta máquina: volta para `Gravado`.

## Áudio: cuidados
| Problema | Solução |
|---|---|
| Loopback mudo no silêncio | Preencher com silêncio pelo relógio do mic |
| Drift entre mic e saída (relógios diferentes) | Ressincronizar pelo total de amostras esperado; validar em reunião de 1h+ |
| Eco sem fone de ouvido | Recomendar fone; deduplicação no alinhador |
| Alucinação do Whisper em silêncio | VAD antes da transcrição + descartar segmentos só com marcações (`[MÚSICA]`, `[Música]`), confirmado na Fase 0 |
| Espaço em disco | 16 kHz × 2 canais × 16 bits ≈ **230 MB/h** |

## Memória e robustez

| Ponto | Proteção |
|---|---|
| Reunião longa na transcrição | Canal dividido em blocos de 10 min em arquivos temporários, com corte no silêncio; a memória não cresce com a duração |
| Modelo Whisper (0,5–2 GB) | Carregado sob demanda e liberado quando a fila fica vazia |
| Temporários com áudio | Em `%TEMP%\NexusMeet`, apagados após cada canal e na inicialização |
| Buffers de captura | Limitados a 30 s por dispositivo; sem alocação a cada pacote de áudio |
| Gravação esquecida | RN27: ícone vermelho e tempo no título; o X pergunta e para a gravação; aviso com 10 min de silêncio, parada com 30 min; lembrete a partir de 2 h. Último recurso: para sozinha após `MaxHorasGravacao` (padrão 8 h; limite do WAV ≈ 17 h) |
| Disco cheio | Para sozinha abaixo de `MinimoEspacoLivreMb` (padrão 500 MB) |
| Falha em uma reunião | Vira tentativa registrada (RN13); a fila continua com as outras |
| Falha num assinante de evento (tela) | Cada assinante é chamado isolado; não derruba a gravação nem a fila |
| Eco em reunião longa | Comparação só dentro da janela de 2 s (busca binária), não todos contra todos |
| Diarização em reunião longa | Blocos de 20 min (o sherpa exige o áudio inteiro em memória); falantes ligados entre blocos pela voz |
| Falha na diarização | A reunião é transcrita com "Outros" em vez de falhar |
| Compressão Opus | Conversão em fluxo, 1 s por vez; WAV só apagado depois do `.opus` registrado |
| Mensagens de erro no meta.json | Caminhos pessoais trocados por `%USERPROFILE%`, `%TEMP%` e `<PastaRaiz>` |

## Nome da pasta da reunião
- `AAAA-MM-DD_HHmm_<slug>`: título em minúsculas, sem acentos, com caracteres inválidos e espaços trocados por `-`, até 50 caracteres.
- Se a pasta já existir (mesmo minuto), acrescenta `-2`, `-3`...
- Data e hora no horário local da máquina; o `inicio` no meta guarda o offset real (`DateTimeOffset.Now`).

## Estrutura de saída

```
<PastaRaiz>/Reunioes/
└─ Construtora-Alfa/
   └─ 2026-12-15_1400_alinhamento-rh/
      ├─ audio.wav            (ou audio.opus, se a compressão estiver ativa)
      ├─ meta.json
      ├─ transcricao.json     (para código / MCP)
      └─ transcricao.md       (para leitura e para o Claude)

%LOCALAPPDATA%\NexusMeet\videos\      (fase 4, só nesta máquina, nunca sincronizado — RN26)
└─ Construtora-Alfa/
   └─ 2026-12-15_1400_alinhamento-rh/
      ├─ video-001.mp4        (um arquivo por vez que o vídeo foi ligado, ou por troca de tamanho da janela)
      ├─ video-002.mp4
      └─ trechos.json         (arquivo, início e fim em relação ao áudio, bytes)
```

### meta.json
```json
{
  "versao": 1,
  "id": "2026-12-15_1400_alinhamento-rh",
  "cliente": "Construtora-Alfa",
  "titulo": "Alinhamento RH",
  "inicio": "2026-12-15T14:00:00-03:00",
  "duracaoSegundos": 3120,
  "tipo": "online",
  "consentimento": true,
  "status": "Pronto",
  "maquina": "pc-escritorio",
  "maquinaGravacao": "notebook-01",
  "processandoDesde": null,
  "tentativas": 0,
  "audio": { "arquivo": "audio.wav", "bytes": 199680044, "sha256": "..." },
  "modeloWhisper": "ggml-small",
  "falantes": { "MIC": "Ana", "F1": "Bruno", "F2": null },
  "erro": null
}
```

### transcricao.md
```markdown
# Alinhamento RH
**Cliente:** Construtora-Alfa · **Data:** 15/12/2026 14:00 · **Duração:** 52 min
**Participantes:** Ana, Bruno

---

[00:01:12] **Ana:** Bom, a ideia hoje é fechar o módulo de RH...
[00:01:30] **Bruno:** Antes disso, preciso que o ponto...
```

## Configuração (`appsettings.json`)

```json
{
  "NexusMeet": {
    "PastaRaiz": "D:\\NexusMeet",
    "NomeUsuario": "Ana",
    "PastaModelos": "models",
    "Clientes": ["NSI", "Construtora-Alfa", "Cliente-Beta"],
    "Audio": {
      "DispositivoMicrofone": null,
      "GravarSistema": true,
      "MaxHorasGravacao": 8,
      "MinutosSilencioAviso": 10,
      "MinutosSilencioParar": 30,
      "HorasLembreteGravacao": 2,
      "MinimoEspacoLivreMb": 500,
      "ComprimirAposTranscrever": false,
      "KbpsOpus": 32
    },
    "Whisper": {
      "Modelo": "models/ggml-medium.bin",
      "Idioma": "pt",
      "UsarGpu": false
    },
    "Diarizacao": {
      "Ativa": true,
      "ModeloSegmentacao": "models/pyannote-segmentation-3-0.onnx",
      "ModeloEmbedding": "models/3dspeaker-eres2net-base.onnx",
      "NumeroFalantes": 0
    },
    "Processamento": {
      "AutoProcessar": true,
      "MaxTentativas": 3,
      "RetomarProcessandoAposHoras": 6
    },
    "Retencao": {
      "ApagarAudioAposDias": 90
    },
    "Video": {
      "Ativo": true,
      "Pasta": null,
      "Fps": 5,
      "AlturaMaxima": 720,
      "Kbps": 500,
      "ApagarAposDias": 30,
      "LimiteGb": 20,
      "MinimoEspacoLivreMb": 2000
    }
  }
}
```

Cada máquina tem o próprio `appsettings.json` (ver [MULTI-MAQUINA.md](MULTI-MAQUINA.md)).

- `Video` (fase 4): `Ativo` mostra os controles de vídeo na tela (cada reunião começa sem vídeo). `Pasta` vazia usa `%LOCALAPPDATA%\NexusMeet\videos`; uma pasta dentro da `PastaRaiz` é recusada. O vídeo para sozinho, sem parar o áudio, se o disco ficar abaixo de `MinimoEspacoLivreMb` (o áudio só para abaixo de `Audio:MinimoEspacoLivreMb`, que é menor).
- Caminhos relativos (`PastaModelos`, `Whisper.Modelo`) são resolvidos a partir da **pasta do executável**. Se o arquivo não estiver lá, o app procura até 6 pastas acima: rodando do código-fonte (`bin\Release\net10.0-windows10.0.22621.0\`), acha o `models/` da raiz do repositório sem copiar nem criar atalho.
- Clientes: a lista inicial vem da config; a tela permite digitar um cliente novo, que passa a existir como pasta em `Reunioes/`. A lista exibida = config ∪ pastas existentes.
- Log (Serilog): `logs/nexusmeet-AAAAMMDD.log` na pasta do executável, mantendo 30 dias.

## Integração com o Claude

- **Fase 1–2:** conectar a pasta `Reunioes` ao Claude desktop e pedir: "resume a reunião de hoje com o Construtora-Alfa", "quais tarefas ficaram comigo?".
- **Fase 3:** servidor MCP próprio (`NexusMeet.Mcp`) com busca por cliente, data, falante e texto.
- O resumo automático via API é opcional e fica atrás de uma interface `IResumidor`, se um dia fizer sentido.
