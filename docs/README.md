# Documentação do Nexus Meet

📄 **Versão em PDF (tudo em um arquivo):** [pdf/Nexus-Meet-Documentacao.pdf](pdf/Nexus-Meet-Documentacao.pdf)

## Análise e requisitos
| Documento | Conteúdo |
|---|---|
| [REQUISITOS.md](REQUISITOS.md) | Escopo, atores, requisitos funcionais e não funcionais, rastreabilidade |
| [CASOS-DE-USO.md](CASOS-DE-USO.md) | Diagrama e especificação dos casos de uso UC01–UC10 |
| [REGRAS-DE-NEGOCIO.md](REGRAS-DE-NEGOCIO.md) | Regras RN01–RN27 |
| [FLUXOGRAMAS.md](FLUXOGRAMAS.md) | Gravação, processamento, recuperação, multi-máquina e LGPD |
| [GLOSSARIO.md](GLOSSARIO.md) | Termos do domínio |

## Projeto técnico
| Documento | Conteúdo |
|---|---|
| [ARQUITETURA.md](ARQUITETURA.md) | Camadas, projetos, fluxo, formato da saída e configuração |
| [DIAGRAMA-DE-CLASSES.md](DIAGRAMA-DE-CLASSES.md) | Domínio, interfaces, implementações e ciclo de vida |
| [MODELO-DE-DADOS.md](MODELO-DE-DADOS.md) | Modelo conceitual e físico, dicionário de dados |
| [STACK.md](STACK.md) | Tecnologias, pacotes, modelos e licenças |

## Operação e planejamento
| Documento | Conteúdo |
|---|---|
| [MULTI-MAQUINA.md](MULTI-MAQUINA.md) | Uso no PC e no notebook com pasta sincronizada |
| [LGPD.md](LGPD.md) | Consentimento, retenção e privacidade |
| [ROADMAP.md](ROADMAP.md) | Fases, checklist e riscos |
| [MELHORIAS-PENDENTES.md](MELHORIAS-PENDENTES.md) | Melhorias levantadas no uso real, com proposta e prioridade |
| [ORGANOGRAMAS.md](ORGANOGRAMAS.md) | Estrutura dos módulos e da documentação |

## Gerar o PDF

```
cd tools/docs-pdf
npm install
npm run gerar
```

O PDF é gerado a partir destes arquivos `.md` (com os diagramas Mermaid renderizados) em `docs/pdf/`.
