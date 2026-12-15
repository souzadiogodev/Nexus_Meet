# Diagrama de Classes

Modelo de domínio (`NexusMeet.Core`) e suas implementações (`NexusMeet.Infrastructure`). As setas pontilhadas indicam a implementação de interfaces. O Core não depende de nenhuma outra camada.

## Domínio (NexusMeet.Core · Models)

```mermaid
classDiagram
    direction LR

    class Reuniao {
        +int Versao
        +string Id
        +string Cliente
        +string Titulo
        +DateTimeOffset Inicio
        +TimeSpan Duracao
        +TipoReuniao Tipo
        +StatusReuniao Status
        +bool Consentimento
        +string MaquinaGravacao
        +string Maquina
        +DateTimeOffset ProcessandoDesde
        +int Tentativas
        +string ModeloWhisper
        +InfoAudio Audio
        +Dictionary~string,string~ Falantes
        +string Erro
        +MarcarGravado(InfoAudio audio)
        +Reservar(string maquina, DateTimeOffset agora)
        +MarcarPronto()
        +RegistrarFalha(string erro, int maxTentativas)
        +PrepararReprocessamento()
    }

    class InfoAudio {
        +string Arquivo
        +long Bytes
        +string Sha256
        +int TaxaAmostragem
        +int Canais
    }

    class Segmento {
        +TimeSpan Inicio
        +TimeSpan Fim
        +Canal Canal
        +string FalanteId
        +string Texto
        +Duracao() TimeSpan
        +Sobreposicao(TrechoFalante t) TimeSpan
    }

    class Falante {
        +string Id
        +string Nome
        +OrigemFalante Origem
        +NomeExibicao() string
    }

    class TrechoFalante {
        +TimeSpan Inicio
        +TimeSpan Fim
        +string FalanteId
    }

    class StatusReuniao {
        <<enumeration>>
        Gravando
        Gravado
        Processando
        Pronto
        Erro
    }

    class TipoReuniao {
        <<enumeration>>
        Online
        Presencial
    }

    class Canal {
        <<enumeration>>
        Microfone
        Sistema
    }

    class OrigemFalante {
        <<enumeration>>
        Microfone
        Sistema
        Diarizado
    }

    Reuniao "1" *-- "0..1" InfoAudio
    Reuniao "1" o-- "1..*" Falante : participantes
    Reuniao "1" *-- "0..*" Segmento : transcrição
    Segmento "*" --> "1" Falante
    Reuniao --> StatusReuniao
    Reuniao --> TipoReuniao
    Segmento --> Canal
    Falante --> OrigemFalante
```

## Contratos (NexusMeet.Core · Abstractions) e implementações

```mermaid
classDiagram
    direction TB

    class IGravador {
        <<interface>>
        +bool Gravando
        +event NivelAudioAlterado
        +IniciarAsync(Reuniao r, string pasta, CancellationToken ct) Task
        +PararAsync() Task~InfoAudio~
    }
    class ITranscritor {
        <<interface>>
        +TranscreverAsync(string audio, Canal canal, CancellationToken ct) Task~IReadOnlyList~Segmento~~
    }
    class IDiarizador {
        <<interface>>
        +DiarizarAsync(string audio, Canal canal, CancellationToken ct) Task~IReadOnlyList~TrechoFalante~~
    }
    class IAlinhador {
        <<interface>>
        +Alinhar(segmentos, trechos, OpcoesAlinhamento op) IReadOnlyList~Segmento~
    }
    class IExportador {
        <<interface>>
        +string Formato
        +ExportarAsync(Reuniao r, segmentos, string pasta, CancellationToken ct) Task
    }
    class IRepositorioReunioes {
        <<interface>>
        +CriarAsync(Reuniao r) Task~string~
        +ObterAsync(string id) Task~Reuniao~
        +ListarAsync(string cliente, StatusReuniao status) Task~IReadOnlyList~Reuniao~~
        +SalvarMetaAsync(Reuniao r) Task
        +TentarReservarAsync(string id, string maquina) Task~bool~
        +ObterPasta(string id) string
    }

    class GravadorNAudio
    class WhisperTranscritor
    class SherpaDiarizador
    class AlinhadorPorTempo
    class MarkdownExportador
    class JsonExportador
    class RepositorioEmPastas
    class FilaProcessamento {
        <<BackgroundService>>
        #ExecuteAsync(CancellationToken ct) Task
        -ProcessarAsync(Reuniao r) Task
        -RecuperarPendentesAsync() Task
    }

    IGravador <|.. GravadorNAudio
    ITranscritor <|.. WhisperTranscritor
    IDiarizador <|.. SherpaDiarizador
    IAlinhador <|.. AlinhadorPorTempo
    IExportador <|.. MarkdownExportador
    IExportador <|.. JsonExportador
    IRepositorioReunioes <|.. RepositorioEmPastas

    FilaProcessamento --> IRepositorioReunioes
    FilaProcessamento --> ITranscritor
    FilaProcessamento --> IDiarizador
    FilaProcessamento --> IAlinhador
    FilaProcessamento --> "1..*" IExportador
```

## Ciclo de vida da reunião

```mermaid
stateDiagram-v2
    [*] --> Gravando : UC01 Gravar
    Gravando --> Gravado : UC02 Parar
    Gravando --> Gravado : UC06 Recuperar (RN17)
    Gravado --> Processando : Fila reserva (RN10)
    Processando --> Pronto : exportação concluída (RN16)
    Processando --> Gravado : falha com tentativas restantes (RN13)
    Processando --> Gravado : recuperação / reserva expirada (RN11, RN18)
    Processando --> Erro : tentativas esgotadas (RN13)
    Erro --> Gravado : UC05 Reprocessar
    Pronto --> Gravado : UC05 Reprocessar
    Pronto --> Pronto : UC07 Renomear falantes
    Pronto --> [*]
```

## Dependências entre projetos

```mermaid
flowchart LR
    App[NexusMeet.App<br/>WinForms] --> Infra[NexusMeet.Infrastructure]
    Mcp[NexusMeet.Mcp<br/>Fase 3] --> Infra
    Infra --> Core[NexusMeet.Core<br/>sem dependências]
    Tests[NexusMeet.Tests] --> Infra
    Infra -.-> NAudio & Whisper[Whisper.net] & Sherpa[sherpa-onnx]
```
