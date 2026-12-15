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
