# Uso no PC e no notebook

## Setup
1. Publicar self-contained e copiar a pasta do app para as duas máquinas.
2. Copiar `models/` para cada máquina (**não** sincronizar, são GBs).
3. Um `appsettings.json` por máquina:

| Config | Notebook | PC |
|---|---|---|
| `Whisper.Modelo` | `ggml-medium` | `ggml-medium` / `large-v3-turbo` |
| `Whisper.UsarGpu` | false | true (se tiver NVIDIA) |
| `Processamento.AutoProcessar` | false (recomendado) | true |
| `NomeUsuario` | Ana | Ana |
| `Audio.DispositivoMicrofone` | `null` (escolher na tela) | `null` (escolher na tela) |

O **microfone** se escolhe na tela principal (campo "Microfone"). A escolha fica salva **só naquela máquina**, em `%LOCALAPPDATA%\NexusMeet\preferencias.json`, fora da pasta sincronizada e do git. Assim o notebook usa o mic dele (mesmo com fone Bluetooth conectado) e o PC usa o padrão, com o mesmo `appsettings.json`. Ordem de prioridade: escolha na tela > `Audio.DispositivoMicrofone` > padrão de comunicações do Windows.

> Com um fone Bluetooth conectado, o "padrão do Windows" passa a ser o mic do fone, que tem qualidade de telefone (ver `RESULTADOS-NOTEBOOK.md`, seção 5b). A tela mostra entre parênteses qual é o padrão atual.

4. `PastaRaiz` apontando para uma pasta sincronizada (OneDrive / Google Drive / Dropbox).

## Evitar processamento duplicado
O status fica no `meta.json` da reunião:

```
Gravando → Gravado → Processando → Pronto
                         └──────→ Erro
```

- Uma máquina só pega reuniões com `Status = Gravado` **e** cujo `audio.wav` já tenha o tamanho/hash registrado no meta (sync completo).
- Ao pegar, grava `Processando` + `maquina` + `processandoDesde`.
- Se ficar `Processando` por mais de `Processamento.RetomarProcessandoAposHoras` (padrão **6 h**), outra pode retomar.
- **Escrita atômica**: `meta.json` é sempre escrito em `meta.json.tmp` e renomeado.

### Limite: corrida entre máquinas
A pasta sincronizada **não é um lock de verdade**: se as duas máquinas pegarem a mesma reunião antes do sync, as duas processam. Mitigações:
- Recomendado: `AutoProcessar = true` em **uma só máquina** (o PC). O notebook só grava.
- Antes de começar, espera ~1 min e relê o `meta.json`; se outra `maquina` já estiver nele, desiste.
- Se o OneDrive criar uma cópia em conflito (`meta-pc-escritorio.json`), o app ignora e registra no log.
- No pior caso, o resultado é só trabalho repetido (a saída é a mesma).

## Fluxo típico
- **Presencial:** o notebook grava → sincroniza → o PC transcreve → o Claude lê.
- **Online no PC:** grava e processa no próprio PC.
