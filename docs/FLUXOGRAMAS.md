# Fluxogramas

Fluxos de decisão dos principais processos. Os passos citam as regras de [REGRAS-DE-NEGOCIO.md](REGRAS-DE-NEGOCIO.md).

## 1. Gravação de uma reunião

### 1.1 Iniciar a gravação

```mermaid
flowchart TD
    A([Usuário abre o app]) --> B[Seleciona ou cria o cliente]
    B --> C[Informa o título]
    C --> D{Consentimento<br/>confirmado?}
    D -- Não --> D1[Botão Gravar desabilitado<br/>RN02] --> D
    D -- Sim --> E{Já existe gravação<br/>ativa nesta máquina?}
    E -- Sim --> E1[/Aviso: uma gravação por vez · RN04/] --> Z1([Fim])
    E -- Não --> F{Microfone<br/>disponível?}
    F -- Não --> F1[/Erro: nenhum microfone/] --> Z1
    F -- Sim --> G[Gera o id e cria a pasta · RN05]
    G --> H[meta.json = Gravando]
    H --> I[Captura mic + loopback<br/>resample 16 kHz · preenche silêncio]
    I --> J[Bandeja + níveis + bloqueio de suspensão]
    J --> K([Gravando · segue no fluxo 1.2])
```

### 1.2 Encerrar a gravação

```mermaid
flowchart TD
    K{Usuário clicou<br/>em Parar?}
    K -- Não --> K0[Continua capturando] --> K
    K -- Sim --> L[Fecha o WAV · calcula tamanho e hash]
    L --> M{Áudio útil<br/>≥ 10 s?}
    M -- Não --> M1{Descartar?}
    M1 -- Sim --> M2[Apaga a pasta] --> Z1([Fim])
    M1 -- Não --> N
    M -- Sim --> N[meta.json = Gravado · RN07]
    N --> O{AutoProcessar?}
    O -- Sim --> P([Entra na fila de processamento])
    O -- Não --> Z2([Aguarda outra máquina ou ação manual])
```

## 2. Processamento (fila)

```mermaid
flowchart TD
    A([Fila verifica a cada ciclo]) --> B{Há reunião<br/>em Gravado?}
    B -- Não --> W[Aguarda] --> A
    B -- Sim --> C{Tamanho e hash<br/>conferem? · RN09}
    C -- Não --> C1[Sync incompleto: pula] --> A
    C -- Sim --> D[Reserva: Processando + maquina + processandoDesde · RN10]
    D --> E[Aguarda ~1 min e relê o meta.json]
    E --> F{Outra máquina<br/>reservou?}
    F -- Sim --> F1[Desiste] --> A
    F -- Não --> G[Separa os canais e aplica o VAD · RN12]
    G --> H[Transcreve canal 1 e canal 2]
    H --> I{Diarização<br/>habilitada?}
    I -- Sim --> J[Diariza o canal 2] --> K
    I -- Não --> K[Alinha falantes · RN14]
    K --> L[Remove ecos · RN15]
    L --> M[Exporta .json e .md]
    M --> N{Exportação<br/>ok?}
    N -- Sim --> O[Status = Pronto · RN16] --> A
    N -- Não --> X
    H -. falha .-> X[tentativas + 1]
    X --> Y{tentativas abaixo<br/>do limite?}
    Y -- Sim --> Y1[Status = Gravado] --> A
    Y -- Não --> Y2[Status = Erro · RN13] --> A
```

## 3. Recuperação ao iniciar o app

```mermaid
flowchart TD
    A([App inicia]) --> B[Lista reuniões desta máquina]
    B --> C{Status?}
    C -- Gravando --> D[Repara o cabeçalho do WAV]
    D --> E{Áudio<br/>legível?}
    E -- Sim --> F[Calcula o hash · status = Gravado · RN17]
    E -- Não --> G[Status = Erro: áudio corrompido]
    C -- Processando --> H[Status = Gravado · RN18]
    C -- outros --> I[Sem ação]
    F & G & H & I --> J{Retenção do dia<br/>já executada?}
    J -- Não --> K[Apaga áudios vencidos · RN20]
    J -- Sim --> L
    K --> L([Inicia a fila e a interface])
```

## 4. Fluxo entre máquinas

```mermaid
flowchart LR
    subgraph NB[💻 Notebook · AutoProcessar = false]
        N1[Grava reunião presencial] --> N2[meta.json = Gravado]
    end
    subgraph SYNC[☁️ Pasta sincronizada]
        S1[(Reunioes/)]
    end
    subgraph PC[🖥️ PC · AutoProcessar = true]
        P1[Fila detecta Gravado] --> P2[Confere hash] --> P3[Processa] --> P4[Pronto]
    end
    subgraph IA[🤖 Claude]
        C1[Lê transcricao.md]
    end
    N2 --> S1 --> P1
    P4 --> S1 --> C1
```

## 5. Atendimento de pedido de exclusão (LGPD)

```mermaid
flowchart TD
    A([Participante pede exclusão]) --> B[Identifica as reuniões do participante]
    B --> C{Encontrou?}
    C -- Não --> C1[Responde que não há dados] --> Z([Fim])
    C -- Sim --> D[Apaga a pasta inteira de cada reunião · RN22]
    D --> E[Aguarda o sync propagar a exclusão]
    E --> F[Verifica a lixeira do serviço de sync]
    F --> G[Confirma a exclusão ao participante] --> Z
```
