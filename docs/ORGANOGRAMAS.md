# Organogramas

Projeto desenvolvido e mantido por um único desenvolvedor; os organogramas mostram a estrutura do software e da documentação.

## 1. Organograma dos módulos

```mermaid
flowchart TD
    SOL[NexusMeet.sln]
    SOL --> APP[NexusMeet.App<br/>WinForms]
    SOL --> INF[NexusMeet.Infrastructure]
    SOL --> CORE[NexusMeet.Core]
    SOL --> MCP[NexusMeet.Mcp · Fase 3]
    SOL --> TST[NexusMeet.Tests]

    APP --> APP1[FrmPrincipal]
    APP --> APP4[PainelReunioes]
    APP --> APP2[FrmFalantes · Fase 2]
    APP --> APP5[FrmVozes · Fase 3]
    APP --> APP3[Program · Host + DI]

    CORE --> C1[Models]
    CORE --> C2[Abstractions]

    INF --> I1[Audio]
    INF --> I2[Transcricao]
    INF --> I3[Diarizacao]
    INF --> I4[Alinhamento]
    INF --> I5[Exportacao]
    INF --> I6[Persistencia]
    INF --> I7[Processamento]

    I1 --> I1a[GravadorNAudio]
    I2 --> I2a[WhisperTranscritor]
    I3 --> I3a[SherpaDiarizador]
    I4 --> I4a[AlinhadorPorTempo]
    I5 --> I5a[MarkdownExportador]
    I5 --> I5b[JsonExportador]
    I6 --> I6a[RepositorioEmPastas]
    I7 --> I7a[FilaProcessamento]
    I7 --> I7b[ProcessadorReuniao]
    I7 --> I7c[AcoesReuniao]
    INF --> I8[Gravacao]
    I8 --> I8a[ServicoGravacao]
    INF --> I9[Ata · Fase 3]
    I9 --> I9a[ResumidorClaude]
```

## 2. Organograma da documentação

```mermaid
flowchart LR
    D[📚 Documentação]
    D --> A[Análise]
    D --> T[Projeto técnico]
    D --> O[Operação]
    A --> A1[Requisitos]
    A --> A2[Casos de uso]
    A --> A3[Regras de negócio]
    A --> A4[Fluxogramas]
    A --> A5[Glossário]
    T --> T1[Arquitetura]
    T --> T2[Diagrama de classes]
    T --> T3[Modelo de dados]
    T --> T4[Stack]
    O --> O1[Multi-máquina]
    O --> O2[LGPD]
    O --> O3[Roadmap]
    O --> O4[Organogramas]
```
