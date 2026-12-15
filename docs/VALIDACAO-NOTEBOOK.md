# Validação no notebook (Fase 0)

Roteiro para baixar o repositório numa máquina nova, rodar todos os testes e medir os números que faltam na Fase 0 do [ROADMAP](ROADMAP.md). Preencha as tabelas marcadas com **✍️** e me mande o arquivo (ou só as tabelas).

> Tudo roda local. Nenhum áudio ou transcrição sai da máquina nestes passos.
> Os arquivos gerados (`validacao/`, `models/`) ficam fora do git: **não commite**.

---

## 1. Pré-requisitos

| Item | Como conferir | Onde obter |
|---|---|---|
| Windows 10/11 64 bits | `winver` | — |
| Git | `git --version` | `winget install Git.Git` |
| .NET 10 SDK | `dotnet --version` (10.x) | `winget install Microsoft.DotNet.SDK.10` |
| ~3 GB livres | — | modelos + áudios de teste |
| Fone de ouvido | — | para o teste de eco (passo 6) |

## 2. Baixar e compilar

```powershell
cd D:\MeusProjetos           # ou outra pasta
git clone https://github.com/souzadiogodev/Nexus_Meet.git "Nexus Meet"
cd "Nexus Meet"
dotnet build
```

O build tem que terminar com **0 erro(s)** (warnings contam como erro).

## 3. Baixar os modelos (pasta `models/`)

```powershell
New-Item -ItemType Directory -Force models | Out-Null
$hf = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main"
Invoke-WebRequest "$hf/ggml-tiny.bin"   -OutFile models\ggml-tiny.bin     # usado pelos testes
Invoke-WebRequest "$hf/ggml-small.bin"  -OutFile models\ggml-small.bin
Invoke-WebRequest "$hf/ggml-medium.bin" -OutFile models\ggml-medium.bin
```

Diarização (opcional, mas necessária para os testes de vozes): baixe nas releases oficiais do repositório **k2-fsa/sherpa-onnx** no GitHub, como descrito em [STACK.md](STACK.md#onde-baixar), e salve como:
- `models\pyannote-segmentation-3-0.onnx`
- `models\3dspeaker-eres2net-base.onnx`

Confira a integridade:

```powershell
Get-FileHash models\* -Algorithm SHA256 | Format-Table Hash, @{n='Arquivo';e={Split-Path $_.Path -Leaf}} -AutoSize
```

Hashes já conferidos no PC (têm que bater):

| Arquivo | SHA-256 |
|---|---|
| `pyannote-segmentation-3-0.onnx` | `220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079` |
| `3dspeaker-eres2net-base.onnx` | `f1ee61be04000b50392a63442e5dd9feaea7e81dddd494d3647cf1c3d88a1498` |

**✍️ Hashes no notebook** (os do Whisper servem para conferir a cópia entre as máquinas):

| Arquivo | SHA-256 | Bate? |
|---|---|---|
| `ggml-tiny.bin` | | |
| `ggml-small.bin` | | |
| `ggml-medium.bin` | | |
| `pyannote-segmentation-3-0.onnx` | | |
| `3dspeaker-eres2net-base.onnx` | | |

## 4. Rodar todos os testes

### 4.1 Testes normais

```powershell
dotnet test
```

Esperado: **99 testes, 0 falhas** (alguns aparecem como "ignorados" se faltar áudio de teste; o passo 4.2 libera esses).

### 4.2 Testes com áudio real (Whisper e diarização)

Precisam de áudios que não vão para o git. Gere com as vozes do próprio Windows:

```powershell
New-Item -ItemType Directory -Force validacao\dialogo | Out-Null
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$s.GetInstalledVoices() | % { $_.VoiceInfo.Name }     # veja as vozes pt-BR disponíveis
```

- **Áudio único** (`NEXUSMEET_AUDIO_TESTE`): um WAV com fala em português.
  ```powershell
  $s.SetOutputToWaveFile("$PWD\validacao\teste-ptbr.wav")
  $s.Speak("Bom dia. Esta é uma reunião de teste do Nexus Meet. Vamos revisar o cronograma da obra e definir as próximas entregas.")
  $s.SetOutputToNull()
  ```
- **Diálogo** (`NEXUSMEET_DIALOGO`): `fala0.wav` … `fala5.wav` alternando **duas vozes diferentes** (par = voz A, ímpar = voz B). Se só houver uma voz pt-BR no `System.Speech`, grave as falas você mesmo com outra pessoa (gravador de voz do Windows, salvando em WAV) ou instale mais vozes em Configurações → Hora e idioma → Fala.

Rodar:

```powershell
$env:NEXUSMEET_AUDIO_TESTE = "$PWD\validacao\teste-ptbr.wav"
$env:NEXUSMEET_DIALOGO     = "$PWD\validacao\dialogo"
dotnet test
```

**✍️ Resultado dos testes**

| Rodada | Total | Passou | Falhou | Ignorado | Tempo |
|---|---|---|---|---|---|
| 4.1 sem áudio | | | | | |
| 4.2 com áudio | | | | | |

Se algo falhar, copie aqui o nome do teste e a mensagem:

```
(cole aqui)
```

## 5. Dados da máquina

```powershell
Get-CimInstance Win32_Processor | Select Name, NumberOfCores, NumberOfLogicalProcessors
"{0:N1} GB RAM" -f ((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory/1GB)
Get-PhysicalDisk | Select MediaType, Size
```

**✍️**

| Item | Notebook | PC (já medido / medir depois) |
|---|---|---|
| CPU (modelo) | | |
| Núcleos / threads | | |
| RAM | | |
| Disco (SSD/HDD) | | |
| Na tomada ou bateria durante o teste | | |

## 6. Gravação: mic + sistema (5 min)

Teste do item "Gravar 5 min… buracos do loopback, eco e sincronia".

```powershell
dotnet run --project tools/ValidacaoGravacao -- --listar
```

Faça **duas gravações de 5 min**. Em cada uma: fique ~1 min em silêncio total (nada tocando), depois toque um vídeo com fala no PC e fale junto por cima em alguns momentos.

```powershell
# A) COM fone de ouvido
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao\grav-fone.wav --minutos 5
# B) SEM fone (som saindo pelos alto-falantes)
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao\grav-sem-fone.wav --minutos 5
```

O programa imprime um bloco "Resultado". **✍️ Copie os números:**

| Métrica | A) Com fone | B) Sem fone | Referência |
|---|---|---|---|
| Duração gravada | | | ~5:00 |
| Formato mic / sistema | | | (só registrar) |
| Buracos — microfone | | | perto de 0% |
| Buracos — sistema (loopback) | | | alto no minuto de silêncio é **normal** (o app preenche) |
| Drift — microfone (ms) | | | < ±200 ms em 5 min |
| Drift — sistema (ms) | | | negativo é normal |
| Descartado (mic / sistema) | | | 0 / 0 |
| Atividade só microfone | | | |
| Atividade só sistema | | | |
| Atividade os dois ao mesmo tempo | | | **sem fone fica alto = eco** |

Ouça os dois arquivos (canal esquerdo = você, direito = sistema). **✍️** Os canais estão sincronizados no fim da gravação (sem atraso perceptível)? ______

## 7. Transcrição: tempo de `small` × `medium` (10 min de áudio)

Este é o número principal para decidir o modelo do notebook.

### 7.1 Preparar 10 minutos de áudio

Use uma gravação real sua de ~10 min (reunião com autorização, podcast em PT-BR, vídeo seu). Ou grave 10 min com a ferramenta do passo 6:

```powershell
dotnet run --project tools/ValidacaoGravacao -c Release -- --saida validacao\dez-min.wav --minutos 10
```

### 7.2 Medir

Feche outros programas pesados. Rode cada modelo **na tomada**:

```powershell
dotnet run --project tools/ValidacaoWhisper -c Release -- --modelo models\ggml-small.bin  --audio validacao\dez-min.wav --saida validacao\small.md
dotnet run --project tools/ValidacaoWhisper -c Release -- --modelo models\ggml-medium.bin --audio validacao\dez-min.wav --saida validacao\medium.md
```

Opcional (se der tempo): repetir o `small` **na bateria** e o `small` com `--threads` = metade dos núcleos (para ver se o notebook continua usável durante a transcrição).

**✍️ Resultado** (copie da saída do programa: "Carga do modelo", "Transcrição", "Fator tempo real" e "Estimativa 10 min"; abaixo de 1x = mais rápido que o áudio)

| Modelo | Condição | Carga do modelo (s) | Transcrição (s) | Fator tempo real | Estimativa 10 min | RAM máx. (Gerenciador de Tarefas) | Notebook usável durante? |
|---|---|---|---|---|---|---|---|
| small | tomada | | | | | | |
| medium | tomada | | | | | | |
| small | bateria (opcional) | | | | | | |
| small | metade das threads (opcional) | | | | | | |

**✍️ Qualidade** (abra `small.md` e `medium.md` e compare com o que foi dito):

| Modelo | Erros graves (nomes, números, termos técnicos) | Nota 1–5 |
|---|---|---|
| small | | |
| medium | | |

## 8. Alucinação no silêncio

O Whisper às vezes "inventa" frases em trechos sem fala ("Obrigado por assistir", "Legendas…"). O app já filtra parte disso; aqui medimos se precisa do VAD.

Use a gravação A do passo 6 (que tem 1 min de silêncio) e transcreva **cada canal**:

```powershell
dotnet run --project tools/ValidacaoWhisper -c Release -- --modelo models\ggml-small.bin --audio validacao\grav-fone.wav --canal 1 --saida validacao\silencio-c1.md
dotnet run --project tools/ValidacaoWhisper -c Release -- --modelo models\ggml-small.bin --audio validacao\grav-fone.wav --canal 2 --saida validacao\silencio-c2.md
```

**✍️**

| Canal | Apareceu texto no minuto de silêncio? | Qual? |
|---|---|---|
| 1 (mic) | | |
| 2 (sistema) | | |

Se aparecer texto inventado com frequência, a decisão é ligar o VAD Silero (item pendente da Fase 1).

## 9. Teste de ponta a ponta no app

```powershell
dotnet run --project src/NexusMeet.App -c Release
```

1. Escolha um cliente fictício, um título, marque o consentimento e grave ~2 min (fale e toque um vídeo).
2. Pare e espere o status virar **Pronto**.
3. Botão direito → **Abrir transcrição**.

**✍️**

| Item | Resultado |
|---|---|
| Gravou e parou sem erro? | |
| Tempo entre parar e "Pronto" | |
| Falas do mic atribuídas a você? | |
| Falas do vídeo em "Outros" (ou falantes separados, se a diarização estiver ligada)? | |
| Eco duplicado na transcrição (sem fone)? | |
| Algum erro no log (`%LOCALAPPDATA%\NexusMeet\logs`)? | |

## 10. Decisão (preencher no fim)

**✍️**

| Pergunta | Resposta |
|---|---|
| Modelo padrão do notebook | small / medium |
| Threads a usar no notebook | |
| Precisa de VAD? | sim / não |
| Gravar sempre com fone? | sim / não |
| Algo travou, esquentou demais ou ficou lento? | |
| Observações | |

---

## Limpeza

Os áudios de teste contêm a sua voz: apague quando terminar.

```powershell
Remove-Item -Recurse validacao
```

Os modelos em `models/` podem ficar (são reaproveitados pelo app).
