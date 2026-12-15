# Casos de Uso

Descreve as interações entre os atores e o Nexus Meet. Atores e requisitos estão em [REQUISITOS.md](REQUISITOS.md); as regras citadas (`RNxx`) estão em [REGRAS-DE-NEGOCIO.md](REGRAS-DE-NEGOCIO.md).

## Diagrama de casos de uso

```mermaid
flowchart LR
    U([👤 Usuário])
    F([⚙️ Fila de Processamento])
    M([💻 Máquina Secundária])
    C([🤖 Claude])

    subgraph S[Nexus Meet]
        direction TB
        UC01([UC01 · Gravar reunião])
        UC02([UC02 · Encerrar gravação])
        UC03([UC03 · Processar reunião])
        UC04([UC04 · Consultar reuniões])
        UC05([UC05 · Reprocessar reunião])
        UC06([UC06 · Recuperar após falha])
        UC07([UC07 · Renomear falantes])
        UC08([UC08 · Aplicar retenção])
        UC09([UC09 · Consultar histórico via IA])
        UC10([UC10 · Configurar máquina])
    end

    U --- UC01
    U --- UC02
    U --- UC04
    U --- UC05
    U --- UC07
    U --- UC10
    UC03 --- F
    UC06 --- F
    UC08 --- F
    UC03 --- M
    UC09 --- C

    UC02 -. include .-> UC01
    UC05 -. extend .-> UC03
    UC07 -. include .-> UC03
```

## Visão geral

| ID | Caso de uso | Ator principal | Fase | Prioridade |
|---|---|---|:-:|:-:|
| UC01 | Gravar reunião | Usuário | 1 | Alta |
| UC02 | Encerrar gravação | Usuário | 1 | Alta |
| UC03 | Processar reunião | Fila de Processamento | 1 | Alta |
| UC04 | Consultar reuniões | Usuário | 1 | Alta |
| UC05 | Reprocessar reunião | Usuário | 1 | Média |
| UC06 | Recuperar após falha | Fila de Processamento | 1 | Alta |
| UC07 | Renomear falantes | Usuário | 2 | Alta |
| UC08 | Aplicar retenção | Fila de Processamento | 2 | Média |
| UC09 | Consultar histórico via IA | Claude | 1 / 3 | Média |
| UC10 | Configurar máquina | Usuário | 1 | Média |

---

## UC01 · Gravar reunião

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Iniciar a gravação de uma reunião online ou presencial. |
| **Pré-condições** | App aberto; microfone disponível; nenhuma gravação ativa nesta máquina (RN04). |
| **Pós-condições** | Pasta da reunião criada; `meta.json` com status `Gravando`; áudio sendo gravado em 2 canais. |
| **Requisitos** | RF01, RF02, RF03, RF04 |
| **Regras** | RN01–RN06 |

**Fluxo principal**
1. O usuário seleciona o **cliente** na lista.
2. O usuário informa o **título** da reunião.
3. O usuário marca **"Os participantes foram avisados e concordaram com a gravação"**.
4. O usuário clica em **Gravar**.
5. O sistema valida os dados (RN02, RN03, RN04).
6. O sistema gera o identificador e cria a pasta `Reunioes/<Cliente>/<id>/` (RN05).
7. O sistema grava o `meta.json` com status `Gravando`.
8. O sistema inicia a captura do microfone (canal 1) e do áudio do sistema (canal 2) (RN06).
9. O sistema exibe o ícone de gravação na bandeja, o cronômetro e os níveis de áudio, e impede a suspensão do Windows.

**Fluxos alternativos**
- **A1 · Cliente novo (passo 1):** o usuário digita um nome que não existe; o sistema cria o cliente e segue para o passo 2.
- **A2 · Reunião presencial:** sem áudio no sistema, o canal 2 fica em silêncio e é ignorado no processamento.

**Exceções**
- **E1 · Sem consentimento:** o botão **Gravar** fica desabilitado.
- **E2 · Microfone indisponível:** o sistema mostra "Nenhum microfone encontrado" e não cria a reunião.
- **E3 · Pasta raiz inacessível:** o sistema mostra o erro e sugere verificar a configuração (UC10).

---

## UC02 · Encerrar gravação

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Finalizar a gravação e deixá-la pronta para processamento. |
| **Pré-condições** | Reunião com status `Gravando` nesta máquina. |
| **Pós-condições** | `audio.wav` fechado; `meta.json` com status `Gravado`, duração, tamanho e hash do áudio. |
| **Requisitos** | RF05 |
| **Regras** | RN07, RN08 |

**Fluxo principal**
1. O usuário clica em **Parar**.
2. O sistema encerra a captura e finaliza o arquivo `audio.wav`.
3. O sistema calcula a duração, o tamanho e o hash SHA-256 do áudio.
4. O sistema atualiza o `meta.json` para `Gravado` (RN07).
5. O sistema libera a suspensão do Windows e remove o indicador de gravação.
6. Se `AutoProcessar = true`, a reunião entra na fila (UC03).

**Exceções**
- **E1 · Gravação muito curta:** menos de 10 s de áudio útil; o sistema pergunta se deseja descartar (RN08).
- **E2 · Disco cheio:** o sistema encerra a gravação com o que foi salvo e registra o erro no log.

---

## UC03 · Processar reunião

| | |
|---|---|
| **Ator principal** | Fila de Processamento |
| **Ator secundário** | Máquina Secundária |
| **Objetivo** | Transformar o áudio em uma transcrição identificada por falante. |
| **Pré-condições** | Reunião em `Gravado` com áudio íntegro (RN09). |
| **Pós-condições** | `transcricao.md` e `transcricao.json` gravados; status `Pronto` (RN16). |
| **Requisitos** | RF06–RF10, RF14, RF15 |
| **Regras** | RN09–RN16 |

**Fluxo principal**
1. A fila encontra uma reunião em `Gravado`.
2. A fila confere o tamanho e o hash do áudio (RN09).
3. A fila reserva a reunião: `Processando`, `maquina`, `processandoDesde` (RN10).
4. A fila separa os canais e aplica o VAD (RN12).
5. A fila transcreve cada canal com o Whisper, em português.
6. *(Fase 2)* A fila executa a diarização do canal 2.
7. A fila alinha segmentos e falantes (RN14) e remove ecos (RN15).
8. A fila exporta `transcricao.json` e `transcricao.md`.
9. A fila marca a reunião como `Pronto` (RN16).

**Fluxos alternativos**
- **A1 · Reunião reservada por outra máquina:** ao reler o `meta.json`, outra `maquina` aparece; a fila desiste e passa para a próxima.
- **A2 · Reserva expirada:** `Processando` há mais de 6 h; a fila pode assumir (RN11).

**Exceções**
- **E1 · Áudio incompleto (sync em andamento):** a reunião é ignorada nesta rodada.
- **E2 · Falha na transcrição:** incrementa `tentativas`; ao atingir o limite, marca `Erro` com a mensagem (RN13).
- **E3 · Modelo não encontrado:** marca `Erro` com instrução para baixar o modelo.

```mermaid
sequenceDiagram
    autonumber
    participant Fila as FilaProcessamento
    participant Repo as IRepositorioReunioes
    participant T as ITranscritor
    participant D as IDiarizador
    participant A as IAlinhador
    participant E as IExportador

    Fila->>Repo: ListarAsync(status = Gravado)
    Fila->>Repo: TentarReservarAsync(id, maquina)
    Repo-->>Fila: reservada
    loop canal 1 e canal 2
        Fila->>T: TranscreverAsync(audio, canal)
        T-->>Fila: segmentos
    end
    opt Fase 2 · diarização habilitada
        Fila->>D: DiarizarAsync(audio, Sistema)
        D-->>Fila: trechos por falante
    end
    Fila->>A: Alinhar(segmentos, trechos)
    A-->>Fila: segmentos com falante
    Fila->>E: ExportarAsync (.json e .md)
    Fila->>Repo: SalvarMetaAsync(status = Pronto)
```

---

## UC04 · Consultar reuniões

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Localizar reuniões e abrir suas transcrições. |
| **Pré-condições** | App aberto. |
| **Pós-condições** | Nenhuma alteração de dados. |
| **Requisitos** | RF11 |

**Fluxo principal**
1. O usuário abre a tela principal.
2. O sistema lista as reuniões (cliente, data, título, duração, status), da mais recente para a mais antiga.
3. O usuário filtra por cliente.
4. O usuário dá duplo clique em uma reunião `Pronto`.
5. O sistema abre o `transcricao.md` no visualizador padrão ou abre a pasta da reunião.

**Fluxos alternativos**
- **A1 · Reunião em `Erro`:** o sistema mostra a mensagem de erro e oferece **Reprocessar** (UC05).

---

## UC05 · Reprocessar reunião

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Processar novamente uma reunião que falhou ou que se deseja refazer (ex.: com outro modelo). |
| **Pré-condições** | Reunião em `Erro` ou `Pronto`, com áudio disponível. |
| **Pós-condições** | Reunião volta para `Gravado` com `tentativas = 0` e entra na fila. |
| **Requisitos** | RF12 |
| **Regras** | RN13 |

**Fluxo principal**
1. O usuário seleciona a reunião e clica em **Reprocessar**.
2. O sistema pede confirmação, avisando que a transcrição atual será substituída.
3. O sistema zera `tentativas` e `erro` e muda o status para `Gravado`.
4. O sistema dispara o UC03.

**Exceções**
- **E1 · Áudio apagado pela retenção:** a opção fica desabilitada com a dica "Áudio não disponível".

---

## UC06 · Recuperar após falha

| | |
|---|---|
| **Ator principal** | Fila de Processamento |
| **Objetivo** | Não perder reuniões quando o app fecha inesperadamente ou falta energia. |
| **Gatilho** | Inicialização do app. |
| **Requisitos** | RF13 |
| **Regras** | RN17, RN18 |

**Fluxo principal**
1. Ao iniciar, o sistema procura reuniões desta máquina em `Gravando` ou `Processando`.
2. Para cada uma em `Gravando`: repara o cabeçalho do WAV com o tamanho real, calcula o hash e marca `Gravado` (RN17).
3. Para cada uma em `Processando`: volta para `Gravado` (RN18).
4. O sistema informa ao usuário quantas reuniões foram recuperadas.

**Exceções**
- **E1 · Áudio corrompido sem recuperação:** marca `Erro` com "Áudio corrompido" e mantém o arquivo para análise.

---

## UC07 · Renomear falantes *(Fase 2)*

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Trocar rótulos genéricos ("Falante 2") pelo nome real. |
| **Pré-condições** | Reunião `Pronto` com falantes diarizados. |
| **Pós-condições** | `meta.json` com o mapa `falantes` atualizado; `.md` e `.json` regerados. |
| **Requisitos** | RF16 |
| **Regras** | RN19 |

**Fluxo principal**
1. O usuário abre a reunião e clica em **Falantes**.
2. O sistema lista cada falante com um trecho de exemplo da fala.
3. O usuário digita o nome de cada um.
4. O sistema atualiza o mapa `falantes` e regera os arquivos de transcrição (RN19).

---

## UC08 · Aplicar retenção *(Fase 2)*

| | |
|---|---|
| **Ator principal** | Fila de Processamento |
| **Objetivo** | Cumprir o prazo de retenção de áudio (LGPD) e economizar disco. |
| **Gatilho** | Inicialização do app (uma vez por dia). |
| **Requisitos** | RF18 |
| **Regras** | RN20 |

**Fluxo principal**
1. O sistema procura reuniões `Pronto` com mais de `ApagarAudioAposDias`.
2. O sistema apaga o áudio e define `audio.arquivo = null` no `meta.json`.
3. O sistema registra no log quantos arquivos foram apagados e o espaço liberado.

---

## UC09 · Consultar histórico via IA

| | |
|---|---|
| **Ator principal** | Claude |
| **Objetivo** | Responder perguntas sobre reuniões ("quais tarefas ficaram comigo?"). |
| **Pré-condições** | Pasta `Reunioes` conectada ao Claude (Fase 1) ou servidor MCP ativo (Fase 3). |
| **Requisitos** | RF19 |
| **Regras** | RN21 |

**Fluxo principal**
1. O usuário faz uma pergunta ao Claude.
2. O Claude localiza as reuniões relevantes (por cliente, data ou texto).
3. O Claude lê os `transcricao.md` e responde citando a reunião e o horário.

---

## UC10 · Configurar máquina

| | |
|---|---|
| **Ator principal** | Usuário |
| **Objetivo** | Ajustar a pasta raiz, os modelos, o microfone e o processamento desta máquina. |
| **Pós-condições** | `appsettings.json` atualizado. |

**Fluxo principal**
1. O usuário edita o `appsettings.json` desta máquina (ver [ARQUITETURA.md](ARQUITETURA.md#configuração-appsettingsjson)).
2. Ao reiniciar, o sistema valida a pasta raiz, os modelos e o microfone.
3. O sistema registra no log a configuração efetiva.

**Exceções**
- **E1 · Modelo ausente:** o sistema avisa e mostra o caminho esperado e o link de download ([STACK.md](STACK.md)).
