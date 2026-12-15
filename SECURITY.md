# Política de Segurança

## Como reportar uma vulnerabilidade

**Não abra uma issue pública.** Use o recurso **"Report a vulnerability"** na aba **Security** deste repositório (reporte privado do GitHub).

Inclua, se possível:
- descrição do problema e impacto;
- passos para reproduzir;
- versão ou commit afetado.

O primeiro retorno será dado em até 7 dias.

## Princípios de segurança do Nexus Meet

- **Dados locais:** áudio e transcrições ficam na máquina do usuário; o app não envia áudio para a internet.
- **Sem credenciais no app:** a sincronização é feita pelo cliente oficial do serviço (OneDrive, Google Drive, Dropbox).
- **Segredos fora do código:** chaves de API futuras ficam no Windows Credential Manager, nunca em arquivos versionados.
- **Logs sem conteúdo:** os logs não registram texto transcrito nem nomes de participantes.
- **Modelos verificados:** modelos de IA baixados só de fontes oficiais, com conferência de SHA-256.
- **Entradas validadas:** nomes de cliente e título são sanitizados antes de virar caminho de pasta (proteção contra *path traversal*), e os JSON lidos do disco são validados.

Ver também [docs/LGPD.md](docs/LGPD.md).
