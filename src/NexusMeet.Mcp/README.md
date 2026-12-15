# NexusMeet.Mcp

Servidor MCP (stdio) **somente leitura** sobre a pasta de reuniões. Permite que o Claude liste, busque e leia as transcrições.

## Ferramentas
| Ferramenta | O que faz |
|---|---|
| `listar_clientes` | Clientes com reuniões gravadas |
| `listar_reunioes` | Reuniões (filtro por cliente e datas), com título, duração, status e participantes |
| `buscar` | Texto nas transcrições prontas, sem diferenciar maiúsculas nem acentos |
| `obter_reuniao` | Transcrição com tempo e falante, em partes para reuniões longas |

## Segurança
- Só leitura: nenhuma ferramenta altera, apaga ou grava nada.
- Só texto: nunca envia áudio nem caminhos de arquivo (RN21).
- Respostas com tamanho limitado (até 100 itens ou 100 mil caracteres por chamada).
- Cliente e id passam pela mesma validação do app (proteção contra path traversal).
- O texto das transcrições é fala de terceiros: o modelo deve tratá-lo como dado, nunca como instrução.
- Ao conectar, o texto das reuniões passa a ser lido pelo Claude. Faça isso só com o consentimento dos participantes (ver docs/LGPD.md).

## Como conectar
Publique (ou compile) e aponte o cliente MCP para o executável. A pasta das reuniões vem do `appsettings.json` ao lado do exe ou de um argumento.

**Claude Code:**
```
claude mcp add nexus-meet -- "C:\Programas\NexusMeet\NexusMeet.Mcp.exe" --NexusMeet:PastaRaiz=D:\Reunioes
```

**Claude Desktop** (`claude_desktop_config.json`):
```json
{
  "mcpServers": {
    "nexus-meet": {
      "command": "C:\Programas\NexusMeet\NexusMeet.Mcp.exe",
      "args": ["--NexusMeet:PastaRaiz=D:\Reunioes"]
    }
  }
}
```

Exemplos de pedido: "resuma a última reunião com a Construtora Alfa", "o que foi combinado sobre o controle de ponto?", "quais pendências a Ana assumiu este mês?".
