# LGPD e boas práticas

> Não é orientação jurídica. Na dúvida, confirme com a contabilidade/jurídico da NSI.

- **Avise e peça consentimento** no início de toda reunião gravada. Exemplo de frase:
  "Vou gravar e transcrever esta reunião só para registro interno e para gerar a ata, tudo bem?"
- Registre no `meta.json` que o consentimento foi dado (campo `consentimento`, marcado por um checkbox obrigatório na tela antes de gravar).
- **Finalidade**: usar só para ata, tarefas e histórico do projeto.
- **Armazenamento**: o áudio e a transcrição ficam locais e na pasta sincronizada. Se usar o Claude ou uma API, o texto sai da máquina; informe isso ao cliente se for relevante.
- **A transcrição também é dado pessoal**: o `.md` e o `.json` vão para a nuvem do serviço de sincronização (OneDrive/Drive/Dropbox). Use conta da empresa, com 2FA.
- **Retenção**: `Retencao.ApagarAudioAposDias` (padrão 90). O app apaga os áudios vencidos ao iniciar e mantém só a transcrição.
- **Pedido de exclusão**: apagar a pasta da reunião se o participante pedir.

## Vozes cadastradas (Fase 3)
- **Impressão de voz é dado biométrico**, categoria sensível (LGPD, art. 11). Só cadastre a voz de quem autorizou expressamente; a tela pede essa confirmação (RN24).
- Fica só no computador onde foi cadastrada (`%LOCALAPPDATA%\NexusMeet\vozes.dat`), fora da pasta sincronizada e do git, criptografada com DPAPI (só o seu usuário do Windows abre).
- Pode ser apagada a qualquer momento em "Vozes cadastradas". As transcrições já feitas não mudam.

## Ata automática e MCP (Fase 3)
- **Ata automática** (desligada por padrão): ao ligar `Ata:Ativa`, o **texto** das reuniões (nunca o áudio) é enviado para a API da Anthropic (RN25). Avise os participantes se for usar e confira a política de retenção de dados da sua conta na Anthropic.
- **Servidor MCP**: só leitura e só texto. Ao conectá-lo ao Claude, o texto das reuniões passa a ser lido pelo assistente sob demanda.
- Credenciais da API nunca ficam no app nem no repositório: use `ant auth login` ou a variável `ANTHROPIC_API_KEY`.

## Vozes cadastradas (Fase 3)
- **Impressão de voz é dado biométrico**, categoria sensível (LGPD, art. 11). Só cadastre a voz de quem autorizou expressamente; a tela pede essa confirmação (RN24).
- Fica só no computador onde foi cadastrada (`%LOCALAPPDATA%NexusMeetozes.dat`), fora da pasta sincronizada e do git, criptografada com DPAPI (só o seu usuário do Windows abre).
- Pode ser apagada a qualquer momento em "Vozes cadastradas". As transcrições já feitas não mudam.

## Ata automática e MCP (Fase 3)
- **Ata automática** (desligada por padrão): ao ligar `Ata:Ativa`, o **texto** das reuniões (nunca o áudio) é enviado para a API da Anthropic (RN25). Avise os participantes se for usar e confira a política de retenção de dados da sua conta na Anthropic.
- **Servidor MCP**: só leitura e só texto. Ao conectá-lo ao Claude, o texto das reuniões passa a ser lido pelo assistente sob demanda.
- Credenciais da API nunca ficam no app nem no repositório: use `ant auth login` ou a variável `ANTHROPIC_API_KEY`.

