# Modelo de Dados

## Decisão: arquivos em vez de banco de dados

O Nexus Meet **não usa banco de dados**. Cada reunião é uma pasta com arquivos abertos (JSON, Markdown, WAV). Motivos:

| Critério | Pastas + JSON | Banco de dados |
|---|---|---|
| Leitura por IA (Claude) | Direta, sem integração | Exige exportação ou MCP |
| Sincronização entre máquinas | Nativa (OneDrive/Drive) | Arquivo de banco corrompe com sync |
| Backup e exclusão (LGPD) | Copiar ou apagar a pasta | Scripts e consultas |
| Volume esperado | Centenas de reuniões | Folgado |

Se a busca ficar lenta, um **índice SQLite local e descartável** pode ser gerado a partir das pastas (ver [Evolução](#evolução-índice-opcional)). As pastas continuam sendo a fonte da verdade.

## Modelo conceitual

```mermaid
erDiagram
    CLIENTE ||--o{ REUNIAO : possui
    REUNIAO ||--|| META : "descrita por (meta.json)"
    REUNIAO ||--o| AUDIO : "grava (audio.wav)"
    REUNIAO ||--o| TRANSCRICAO : "gera (transcricao.json)"
    TRANSCRICAO ||--|{ SEGMENTO : contém
    REUNIAO ||--|{ FALANTE : "tem participantes"
    FALANTE ||--o{ SEGMENTO : fala

    CLIENTE {
        string nome PK "nome da pasta"
    }
    REUNIAO {
        string id PK "AAAA-MM-DD_HHmm_slug"
        string cliente FK
    }
    META {
        int versao
        string titulo
        datetime inicio
        int duracaoSegundos
        string tipo
        string status
        bool consentimento
        string maquina
        int tentativas
        string erro
    }
    AUDIO {
        string arquivo
        long bytes
        string sha256
    }
    TRANSCRICAO {
        int versao
        string reuniaoId FK
        string modelo
        datetime geradoEm
    }
    SEGMENTO {
        int indice PK
        float inicio
        float fim
        string canal
        string falanteId FK
        string texto
    }
    FALANTE {
        string id PK "MIC, OUT, F1, F2..."
        string nome "nullable"
        string origem
    }
```

## Modelo físico (estrutura em disco)

```
<PastaRaiz>/Reunioes/
└─ <Cliente>/                         ← CLIENTE
   └─ <AAAA-MM-DD_HHmm_slug>/         ← REUNIAO
      ├─ meta.json                    ← META + AUDIO + FALANTE
      ├─ audio.wav | audio.opus       ← AUDIO (pode ser apagado pela retenção)
      ├─ transcricao.json             ← TRANSCRICAO + SEGMENTO
      └─ transcricao.md               ← visão para leitura (derivada do .json)
```

## Dicionário de dados

### `meta.json`

| Campo | Tipo | Obrig. | Descrição | Regra |
|---|---|:-:|---|---|
| `versao` | int | ✔ | Versão do formato do arquivo (atual: `1`). | — |
| `id` | string | ✔ | Identificador = nome da pasta. | RN05 |
| `cliente` | string | ✔ | Nome do cliente = pasta pai. | RN01 |
| `titulo` | string | ✔ | Título informado pelo usuário (3–100 caracteres). | RN03 |
| `inicio` | datetime (ISO 8601 com offset) | ✔ | Data e hora local de início. | — |
| `duracaoSegundos` | int | | Preenchido ao parar a gravação. | — |
| `tipo` | `online` \| `presencial` | ✔ | Definido pela presença de áudio no canal 2. | RN06 |
| `status` | enum | ✔ | `Gravando`, `Gravado`, `Processando`, `Pronto`, `Erro`. | RN07–RN18 |
| `consentimento` | bool | ✔ | Precisa ser `true`. | RN02 |
| `maquinaGravacao` | string | ✔ | Máquina que gravou. | RN17 |
| `maquina` | string | | Máquina que processa ou processou. | RN10 |
| `processandoDesde` | datetime | | Início da reserva de processamento. | RN11 |
| `tentativas` | int | ✔ | Processamentos automáticos que falharam. | RN13 |
| `modeloWhisper` | string | | Modelo usado na transcrição. | — |
| `audio.arquivo` | string | | `audio.wav`, `audio.opus` ou `null` após a retenção. | RN20 |
| `audio.bytes` | long | | Tamanho do áudio. | RN09 |
| `audio.sha256` | string | | Hash para verificar se o sync terminou. | RN09 |
| `falantes` | objeto `id → nome` | ✔ | Mapa de rótulos; `null` = sem nome. | RN19 |
| `erro` | string | | Última mensagem de erro. | RN13 |

### `transcricao.json`

| Campo | Tipo | Descrição |
|---|---|---|
| `versao` | int | Versão do formato (atual: `1`). |
| `reuniaoId` | string | Referência ao `meta.json`. |
| `modelo` | string | Modelo Whisper usado. |
| `geradoEm` | datetime | Data e hora da geração. |
| `segmentos[]` | array | Lista ordenada por `inicio`. |
| `segmentos[].inicio` / `fim` | float (segundos) | Posição no áudio. |
| `segmentos[].canal` | `Microfone` \| `Sistema` | Canal de origem. |
| `segmentos[].falante` | string | Chave do mapa `falantes` do meta. |
| `segmentos[].texto` | string | Texto transcrito. |

```json
{
  "versao": 1,
  "reuniaoId": "2026-12-15_1400_alinhamento-rh",
  "modelo": "ggml-small",
  "geradoEm": "2026-12-15T15:02:10-03:00",
  "segmentos": [
    { "inicio": 72.0, "fim": 78.4, "canal": "Microfone", "falante": "MIC", "texto": "Bom, a ideia hoje é fechar o módulo de RH..." },
    { "inicio": 90.1, "fim": 95.0, "canal": "Sistema",   "falante": "F1",  "texto": "Antes disso, preciso que o ponto..." }
  ]
}
```

### `appsettings.json` (por máquina)

Ver [ARQUITETURA.md](ARQUITETURA.md#configuração-appsettingsjson).

## Integridade e concorrência

- **Escrita atômica:** todo JSON é escrito em `*.tmp` e renomeado.
- **Versionamento:** o campo `versao` permite migrar arquivos antigos ao ler.
- **Concorrência entre máquinas:** controlada pelo `status` + `maquina` + `processandoDesde` (ver [MULTI-MAQUINA.md](MULTI-MAQUINA.md)).
- **Derivados:** `transcricao.md` sempre pode ser regerado a partir de `meta.json` + `transcricao.json`.

## Evolução: índice opcional

Se a listagem ou a busca ficarem lentas (milhares de reuniões), um índice SQLite **local, não sincronizado e reconstruível** pode ser criado:

```mermaid
erDiagram
    reuniao ||--o{ segmento : contem
    reuniao {
        TEXT id PK
        TEXT cliente
        TEXT titulo
        TEXT inicio
        TEXT status
        TEXT caminho
    }
    segmento {
        TEXT reuniao_id FK
        REAL inicio
        TEXT falante
        TEXT texto "FTS5"
    }
```
