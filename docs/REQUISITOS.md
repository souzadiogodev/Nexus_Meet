# Especificação de Requisitos

| | |
|---|---|
| **Projeto** | Nexus Meet |
| **Organização** | NSI (Nexus Software Intelligence) |
| **Versão do documento** | 1.0 |
| **Status** | Aprovado para a Fase 0 / Fase 1 |

## 1. Objetivo

Definir o que o Nexus Meet deve fazer (requisitos funcionais) e com que qualidade (requisitos não funcionais). Este documento é a referência para os [Casos de Uso](CASOS-DE-USO.md), as [Regras de Negócio](REGRAS-DE-NEGOCIO.md) e o [Diagrama de Classes](DIAGRAMA-DE-CLASSES.md).

## 2. Escopo

O Nexus Meet é um aplicativo desktop para Windows que **grava reuniões** (online e presenciais), **transcreve** o áudio localmente, **identifica os falantes** e **organiza o resultado em pastas por cliente**, prontas para leitura humana e para consulta por IA (Claude).

**Fora de escopo:** transcrição em tempo real, nuvem obrigatória, banco de dados, aplicativo mobile, macOS e Linux.

## 3. Atores

| Ator | Tipo | Descrição |
|---|---|---|
| **Usuário** | Primário | Pessoa que grava e consulta as reuniões (ex.: consultor da NSI). |
| **Fila de Processamento** | Sistema (interno) | Serviço em segundo plano que transcreve, alinha e exporta as reuniões gravadas. |
| **Máquina Secundária** | Sistema (externo) | Outra instalação do Nexus Meet que compartilha a mesma pasta sincronizada. |
| **Serviço de Sincronização** | Sistema (externo) | OneDrive, Google Drive ou Dropbox, que replica a pasta raiz entre máquinas. |
| **Claude** | Sistema (externo) | Assistente de IA que lê as transcrições para gerar resumos, atas e respostas. |

## 4. Requisitos Funcionais

Prioridade: **M** = obrigatório (Must), **S** = importante (Should), **C** = desejável (Could).

| ID | Requisito | Fase | Prior. |
|---|---|:-:|:-:|
| RF01 | Gravar simultaneamente o microfone e o áudio do sistema (loopback) em canais separados. | 1 | M |
| RF02 | Exigir cliente, título e confirmação de consentimento antes de iniciar a gravação. | 1 | M |
| RF03 | Permitir cadastrar um cliente novo diretamente na tela de gravação. | 1 | S |
| RF04 | Exibir o indicador de gravação (bandeja do sistema) e o nível de áudio de cada canal. | 1 | S |
| RF05 | Encerrar a gravação, finalizar o arquivo de áudio e marcar a reunião como `Gravado`. | 1 | M |
| RF06 | Transcrever cada canal em português, gerando segmentos com tempo inicial e final. | 1 | M |
| RF07 | Descartar trechos sem voz antes da transcrição (VAD). | 1 | M |
| RF08 | Atribuir falantes aos segmentos (canal 1 = usuário; canal 2 = "Outros" na Fase 1). | 1 | M |
| RF09 | Remover segmentos duplicados por eco entre os canais. | 1 | S |
| RF10 | Exportar a transcrição em Markdown (`transcricao.md`) e JSON (`transcricao.json`). | 1 | M |
| RF11 | Listar as reuniões por cliente, com status, data e duração. | 1 | M |
| RF12 | Reprocessar uma reunião em `Erro` ou já processada. | 1 | S |
| RF13 | Recuperar automaticamente gravações e processamentos interrompidos ao abrir o app. | 1 | M |
| RF14 | Processar automaticamente as reuniões gravadas, se configurado. | 1 | M |
| RF15 | Identificar falantes distintos no áudio do sistema ou presencial (diarização). | 2 | M |
| RF16 | Renomear falantes ("Falante 2" → "Bruno") e regerar a transcrição. | 2 | M |
| RF17 | Comprimir o áudio para `.opus`. | 2 | C |
| RF18 | Apagar áudios mais antigos que o prazo de retenção, mantendo as transcrições. | 2 | S |
| RF19 | Disponibilizar as reuniões via servidor MCP (listar, buscar, obter). | 3 | S |
| RF20 | Reconhecer vozes cadastradas automaticamente. | 3 | C |

## 5. Requisitos Não Funcionais

| ID | Categoria | Requisito |
|---|---|---|
| RNF01 | Privacidade | Gravação, transcrição e diarização executam 100% na máquina local, sem enviar áudio para a internet. |
| RNF02 | Desempenho | Transcrever 10 min de áudio em até 10 min no notebook (modelo `small`) e em até 3 min no PC (meta a validar na Fase 0). |
| RNF03 | Responsividade | Nenhum processamento pesado na thread de UI; a interface responde em menos de 200 ms durante a transcrição. |
| RNF04 | Confiabilidade | Uma queda de energia durante a gravação perde no máximo os últimos 5 segundos de áudio. |
| RNF05 | Confiabilidade | Gravações de até 4 h sem perda de sincronia entre os canais maior que 500 ms. |
| RNF06 | Integridade | O `meta.json` é sempre gravado de forma atômica (arquivo temporário + renomear). |
| RNF07 | Portabilidade | Windows 10/11 x64; publicação self-contained (não exige .NET instalado). |
| RNF08 | Manutenibilidade | Dependências externas isoladas atrás de interfaces do Core; o Core não referencia pacotes. |
| RNF09 | Interoperabilidade | Saídas em formatos abertos (Markdown, JSON, WAV/Opus) legíveis sem o app. |
| RNF10 | Armazenamento | Áudio em 16 kHz, 16 bits, 2 canais (≈ 230 MB/h); ≈ 15 MB/h em Opus (32 kbps estéreo). |
| RNF11 | Observabilidade | Log diário em arquivo com retenção de 30 dias. |
| RNF12 | Conformidade | Atender às orientações de consentimento e retenção descritas em [LGPD.md](LGPD.md). |
| RNF13 | Usabilidade | Iniciar uma gravação em no máximo 3 cliques a partir da tela principal. |

## 6. Rastreabilidade

| Requisito | Casos de uso | Regras de negócio |
|---|---|---|
| RF01, RF02, RF03, RF04 | UC01 | RN01–RN06 |
| RF05 | UC02 | RN07, RN08 |
| RF06–RF10, RF14 | UC03 | RN09–RN16 |
| RF11 | UC04 | — |
| RF12 | UC05 | RN13 |
| RF13 | UC06 | RN17, RN18 |
| RF16 | UC07 | RN19 |
| RF18 | UC08 | RN20 |
| RF19 | UC09 | RN21 |
