// Gera docs/pdf/Nexus-Meet-Documentacao.pdf a partir dos arquivos Markdown de docs/.
// Uso: npm install && npm run gerar   (requer Google Chrome ou Microsoft Edge instalado)

import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';
import path from 'node:path';
import { Marked } from 'marked';
import puppeteer from 'puppeteer-core';
import { PDFDocument } from 'pdf-lib';

const aqui = path.dirname(fileURLToPath(import.meta.url));
const raiz = path.resolve(aqui, '..', '..');
const docs = path.join(raiz, 'docs');
const build = path.join(aqui, '.build');
const saida = path.join(docs, 'pdf', 'Nexus-Meet-Documentacao.pdf');

const capitulos = [
  { arquivo: '../README.md', titulo: 'Visão Geral' },
  { arquivo: 'REQUISITOS.md' },
  { arquivo: 'REGRAS-DE-NEGOCIO.md' },
  { arquivo: 'CASOS-DE-USO.md' },
  { arquivo: 'FLUXOGRAMAS.md' },
  { arquivo: 'ARQUITETURA.md' },
  { arquivo: 'DIAGRAMA-DE-CLASSES.md' },
  { arquivo: 'MODELO-DE-DADOS.md' },
  { arquivo: 'STACK.md' },
  { arquivo: 'MULTI-MAQUINA.md' },
  { arquivo: 'LGPD.md' },
  { arquivo: 'ROADMAP.md' },
  { arquivo: 'ORGANOGRAMAS.md' },
  { arquivo: 'GLOSSARIO.md' },
];

const ancora = (arquivo) => 'cap-' + path.basename(arquivo, '.md').toLowerCase();
const escapar = (s) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);

function navegador() {
  const candidatos = [
    process.env.CHROME_PATH,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    '/usr/bin/google-chrome',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  ].filter(Boolean);
  const achado = candidatos.find((c) => existsSync(c));
  if (!achado) throw new Error('Chrome/Edge não encontrado. Defina a variável CHROME_PATH.');
  return achado;
}

function criarMarked() {
  const marked = new Marked({ gfm: true });
  marked.use({
    renderer: {
      code({ text, lang }) {
        if (lang === 'mermaid') return `<figure class="diagrama"><div class="mermaid">${escapar(text)}</div></figure>`;
        return `<pre class="codigo"><code>${escapar(text)}</code></pre>`;
      },
      link({ href, tokens }) {
        const texto = this.parser.parseInline(tokens);
        const m = href.match(/^(?:\.\.\/|docs\/)?([A-Za-z-]+\.md)(#.*)?$/);
        if (m && capitulos.some((c) => path.basename(c.arquivo) === m[1])) return `<a href="#${ancora(m[1])}">${texto}</a>`;
        if (/^(LICENSE|pdf\/)/.test(href)) return `<span>${texto}</span>`;
        return `<a href="${href}">${texto}</a>`;
      },
    },
  });
  return marked;
}

async function montarHtml() {
  const marked = criarMarked();
  const partes = [];
  for (const [i, cap] of capitulos.entries()) {
    let md = await readFile(path.join(docs, cap.arquivo), 'utf8');
    const h1 = md.match(/^# (.+)$/m);
    md = md.replace(/^# .+$/m, '');
    if (cap.arquivo === '../README.md') md = md.replace(/## Documentação[\s\S]*?(?=## )/, '');
    cap.titulo ??= h1 ? h1[1] : cap.arquivo;
    cap.numero = String(i + 1).padStart(2, '0');
    partes.push(`
      <section class="capitulo" id="${ancora(cap.arquivo)}">
        <header class="cab-capitulo">
          <span class="num">${cap.numero}</span>
          <h1>${escapar(cap.titulo)}</h1>
        </header>
        ${marked.parse(md)}
      </section>`);
  }

  const sumario = capitulos
    .map((c) => `<li><a href="#${ancora(c.arquivo)}"><span class="n">${c.numero}</span><span class="t">${escapar(c.titulo)}</span></a></li>`)
    .join('');

  const css = await readFile(path.join(aqui, 'estilo.css'), 'utf8');
  const mermaidJs = pathToFileURL(path.join(aqui, 'node_modules', 'mermaid', 'dist', 'mermaid.min.js')).href;

  return `<!DOCTYPE html><html lang="pt-BR"><head><meta charset="utf-8"><title>Nexus Meet · Documentação</title>
<style>${css}</style></head><body>
<nav class="sumario">
  <p class="sobretitulo">Nexus Meet · Documentação técnica</p>
  <h1>Sumário</h1>
  <ol>${sumario}</ol>
</nav>
${partes.join('\n')}
<script src="${mermaidJs}"></script>
<script>
  mermaid.initialize({
    startOnLoad: false, theme: 'base', securityLevel: 'loose',
    fontFamily: 'Segoe UI, Inter, Arial, sans-serif',
    themeVariables: {
      primaryColor: '#EEF2FF', primaryBorderColor: '#4F46E5', primaryTextColor: '#0F172A',
      lineColor: '#64748B', secondaryColor: '#ECFEFF', tertiaryColor: '#F8FAFC',
      clusterBkg: '#F8FAFC', clusterBorder: '#CBD5E1', fontSize: '14px',
      actorBkg: '#EEF2FF', actorBorder: '#4F46E5', noteBkgColor: '#FEF9C3'
    },
    flowchart: { curve: 'basis', htmlLabels: true },
    class: { useMaxWidth: true }, er: { useMaxWidth: true }, sequence: { useMaxWidth: true }
  });
  mermaid.run({ querySelector: '.mermaid' })
    .then(() => { window.__pronto = true; })
    .catch((e) => { window.__erro = String(e); window.__pronto = true; });
</script>
</body></html>`;
}

function htmlCapa() {
  const data = new Date().toLocaleDateString('pt-BR', { month: 'long', year: 'numeric' });
  return `<!DOCTYPE html><html lang="pt-BR"><head><meta charset="utf-8"><style>
  @page { size: A4; margin: 0 }
  html, body { margin: 0; height: 100%; }
  body { font-family: 'Segoe UI', Inter, Arial, sans-serif; color: #fff;
    background: radial-gradient(circle at 85% 15%, #4F46E5 0, transparent 45%),
                radial-gradient(circle at 10% 90%, #0891B2 0, transparent 40%), #0B1120; }
  .capa { box-sizing: border-box; height: 297mm; padding: 28mm 24mm; display: flex; flex-direction: column; }
  .marca { display: flex; align-items: center; gap: 12px; font-weight: 600; letter-spacing: .18em; font-size: 11pt; color: #A5B4FC; text-transform: uppercase; }
  .logo { width: 38px; height: 38px; border-radius: 10px; background: linear-gradient(135deg, #6366F1, #06B6D4); display: grid; place-items: center; font-weight: 800; color: #fff; letter-spacing: 0; font-size: 16pt; }
  .meio { margin-top: auto; }
  h1 { font-size: 54pt; line-height: 1; margin: 0 0 10mm; font-weight: 800; letter-spacing: -.02em; }
  h1 span { background: linear-gradient(90deg, #A5B4FC, #67E8F9); -webkit-background-clip: text; color: transparent; }
  .sub { font-size: 17pt; color: #CBD5E1; max-width: 140mm; line-height: 1.4; font-weight: 300; }
  .linha { width: 60mm; height: 3px; background: linear-gradient(90deg, #6366F1, #06B6D4); margin: 14mm 0; border-radius: 2px; }
  .docs { font-size: 10.5pt; color: #94A3B8; line-height: 1.9; columns: 2; max-width: 150mm; }
  .rodape { margin-top: auto; display: flex; justify-content: space-between; font-size: 10pt; color: #94A3B8; border-top: 1px solid #1E293B; padding-top: 6mm; }
  </style></head><body><div class="capa">
    <div class="marca"><div class="logo">N</div>NSI · Nexus Software Intelligence</div>
    <div class="meio">
      <h1>Nexus <span>Meet</span></h1>
      <div class="sub">Gravação e transcrição de reuniões 100% local para Windows</div>
      <div class="linha"></div>
      <div class="docs">${capitulos.map((c) => `${c.numero} · ${escapar(c.titulo)}`).join('<br>')}</div>
    </div>
    <div class="rodape"><span>Documentação técnica · v1.0</span><span>${data}</span></div>
  </div></body></html>`;
}

async function main() {
  await mkdir(build, { recursive: true });
  await mkdir(path.dirname(saida), { recursive: true });

  const corpoHtml = await montarHtml();
  const corpoArquivo = path.join(build, 'documentacao.html');
  await writeFile(corpoArquivo, corpoHtml);

  const browser = await puppeteer.launch({ executablePath: navegador(), headless: true, args: ['--allow-file-access-from-files'] });
  try {
    const page = await browser.newPage();

    await page.setContent(htmlCapa(), { waitUntil: 'load' });
    const capa = await page.pdf({ format: 'A4', printBackground: true, preferCSSPageSize: true });

    await page.goto(pathToFileURL(corpoArquivo).href, { waitUntil: 'load' });
    await page.waitForFunction('window.__pronto === true', { timeout: 120000 });
    const erro = await page.evaluate('window.__erro');
    if (erro) throw new Error('Falha ao renderizar diagrama Mermaid: ' + erro);

    const rodape = `<div style="width:100%;font-family:'Segoe UI',Arial;font-size:8pt;color:#94A3B8;padding:0 18mm;display:flex;justify-content:space-between;">
      <span>Nexus Meet · Documentação técnica</span><span><span class="pageNumber"></span> / <span class="totalPages"></span></span></div>`;
    const corpo = await page.pdf({
      format: 'A4', printBackground: true, displayHeaderFooter: true,
      headerTemplate: '<div></div>', footerTemplate: rodape,
      margin: { top: '18mm', bottom: '20mm', left: '18mm', right: '18mm' },
    });

    const final = await PDFDocument.create();
    for (const bytes of [capa, corpo]) {
      const doc = await PDFDocument.load(bytes);
      (await final.copyPages(doc, doc.getPageIndices())).forEach((p) => final.addPage(p));
    }
    final.setTitle('Nexus Meet · Documentação técnica');
    final.setAuthor('NSI · Nexus Software Intelligence');
    final.setSubject('Requisitos, casos de uso, regras de negócio, arquitetura e modelo de dados');
    final.setLanguage('pt-BR');
    await writeFile(saida, await final.save());
    console.log(`PDF gerado: ${path.relative(raiz, saida)} (${final.getPageCount()} páginas)`);
  } finally {
    await browser.close();
  }
}

main().catch((e) => { console.error(e); process.exit(1); });
