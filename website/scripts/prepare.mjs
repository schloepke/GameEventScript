// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { unified } from 'unified';
import remarkParse from 'remark-parse';
import remarkGfm from 'remark-gfm';
import remarkStringify from 'remark-stringify';
import { visit } from 'unist-util-visit';

const root = fileURLToPath(new URL('../', import.meta.url));
const repository = path.resolve(root, '..');
const output = path.join(repository, 'artifacts/website/content');
const publicOutput = path.join(repository, 'artifacts/website/public');
const github = 'https://github.com/schloepke/GameEventScript';
const documents = new Map([
  ['docs/README.md', 'docs/index'],
  ['docs/guide/README.md', 'docs/guides'],
  ['docs/guide/Language.md', 'docs/learn/language'],
  ['docs/guide/CSharp.md', 'docs/learn/csharp'],
  ['docs/guide/Swift.md', 'docs/learn/swift'],
  ['docs/guide/Schemas.md', 'docs/learn/schemas'],
  ['docs/guide/Network.md', 'docs/learn/network'],
  ['docs/guide/Handles.md', 'docs/learn/handles'],
  ['docs/guide/Stores.md', 'docs/learn/stores'],
  ['docs/guide/Build.md', 'docs/learn/build'],
  ['docs/guide/Editors.md', 'docs/tools/editor-setup'],
  ['docs/guide/api/CSharp.md', 'api/csharp'],
  ['docs/guide/api/Swift.md', 'api/swift'],
  ['docs/guide/distribution/Packages.md', 'docs/distribution/packages'],
  ['docs/guide/distribution/Platforms.md', 'docs/distribution/platforms'],
  ['docs/guide/distribution/Performance.md', 'docs/distribution/performance'],
  ['docs/guide/distribution/CSharp.md', 'docs/distribution/csharp'],
  ['implementation/csharp/README.md', 'docs/implementations/csharp'],
  ['implementation/swift/README.md', 'docs/implementations/swift'],
  ['docs/guide/distribution/Tools.md', 'docs/tools/downloads'],
  ['implementation/csharp/GameEventScript.Tool/README.md', 'docs/tools/csharp-cli'],
  ['implementation/swift/GameEventScriptTool/README.md', 'docs/tools/swift-cli'],
  ['implementation/csharp/GameEventScript.CSharpBridge/README.md', 'docs/integration/csharp-bridge'],
  ['implementation/swift/GameEventScriptSwiftBridge/README.md', 'docs/integration/swift-bridge'],
  ['implementation/csharp/GameEventScript.Syntax/README.md', 'docs/tools/csharp-syntax'],
  ['implementation/swift/GameEventScriptSyntax/README.md', 'docs/tools/swift-syntax'],
  ['implementation/csharp/GameEventScript.Generator/README.md', 'docs/tools/csharp-generator'],
  ['implementation/swift/GameEventScriptGenerator/README.md', 'docs/tools/swift-generator'],
  ['CHANGELOG.md', 'docs/changelog'],
  ['tools/editors/README.md', 'docs/tools/editor-bundles'],
]);

function kebab(value) {
  return value.replace(/([a-z0-9])([A-Z])/g, '$1-$2').toLowerCase();
}

async function addSpecifications(directory) {
  for (const entry of await readdir(path.join(repository, directory), { withFileTypes: true })) {
    const source = `${directory}/${entry.name}`;
    if (entry.isDirectory()) await addSpecifications(source);
    else if (entry.name.endsWith('.md')) {
      documents.set(source, `docs/reference/${kebab(source.slice(6, -3))}`);
    }
  }
}

await addSpecifications('specs');
// Astro may retain hidden files when clearing its output. A production build
// starts from an empty script-owned directory; dev preview keeps the last build.
if (process.argv.includes('--clean-dist')) {
  await rm(path.join(repository, 'artifacts/website/dist'), { recursive: true, force: true });
}
await rm(output, { recursive: true, force: true });
await mkdir(output, { recursive: true });
await rm(publicOutput, { recursive: true, force: true });
const copyAssets = (source, destination) => execFileSync('python3', [path.join(repository, 'scripts/website_assets.py'), 'copy', source, destination], { stdio: 'inherit' });
copyAssets(path.join(root, 'public'), publicOutput);
execFileSync('python3', [path.join(repository, 'scripts/stage-api-docs.py')], { stdio: 'inherit' });
execFileSync('python3', [path.join(repository, 'examples/card-game/scripts/site_assets.py')], { stdio: 'inherit' });
execFileSync('python3', [path.join(root, 'scripts/package-editor-bundles.py')], { stdio: 'inherit' });
execFileSync('python3', [path.join(root, 'scripts/package-brand.py'), '--site'], { stdio: 'inherit' });
// Pagefind writes assets outside Vite's client bundle; retain its MIT notice too.
copyAssets(path.join(root, 'node_modules/pagefind/LICENSE'), path.join(publicOutput, 'pagefind-licenses/'));
// Adjacent C# and Swift examples of the same step become one tabbed group on the site; the canonical
// Markdown keeps both blocks readable on GitHub. Without JavaScript both panels stay visible.
const tabLanguages = new Map([['csharp', 'C#'], ['swift', 'Swift']]);
function groupLanguageTabs(parent) {
  if (!parent.children) return;
  for (const child of parent.children) groupLanguageTabs(child);
  const children = [];
  for (let index = 0; index < parent.children.length; index++) {
    const first = parent.children[index];
    const second = parent.children[index + 1];
    if (first.type !== 'code' || second?.type !== 'code' || !tabLanguages.has(first.lang)
        || !tabLanguages.has(second.lang) || first.lang === second.lang) {
      children.push(first);
      continue;
    }
    const ordered = [first, second].sort((a, b) => [...tabLanguages.keys()].indexOf(a.lang) - [...tabLanguages.keys()].indexOf(b.lang));
    children.push({ type: 'html', value: '<div class="ges-tabs" data-ges-tabs>' });
    for (const code of ordered) {
      children.push({ type: 'html', value: `<div class="ges-tab-panel" data-ges-language="${code.lang}" data-ges-label="${tabLanguages.get(code.lang)}">` });
      children.push(code);
      children.push({ type: 'html', value: '</div>' });
    }
    children.push({ type: 'html', value: '</div>' });
    index++;
  }
  parent.children = children;
}
const markdown = unified().use(remarkParse).use(remarkGfm).use(remarkStringify, { fences: true });
for (const [source, destination] of documents) {
  const input = await readFile(path.join(repository, source), 'utf8');
  const titleMatch = input.match(/^# (.+)$/m);
  if (!titleMatch) throw new Error(`Missing document title: ${source}`);
  // Starlight owns the page heading. The canonical Markdown stays unchanged.
  const tree = markdown.parse(input.replace(titleMatch[0], ''));
  visit(tree, (node) => {
    // Canonical Markdown remains readable on GitHub; the site presents these
    // informative annotations as quiet inline notes rather than warning boxes.
    // AGENTS.md writes the feature name after the bold note (`**Since: 0.7.0** — feature`); website/README.md also allows
    // it inside the bold. Both become one quiet note; the name may contain inline code.
    const paragraph = node.type === 'blockquote' && node.children.length === 1 && node.children[0].type === 'paragraph'
      ? node.children[0].children : undefined;
    const versionLabel = paragraph?.[0]?.type === 'strong' ? paragraph[0].children : undefined;
    const rest = paragraph?.slice(1) ?? [];
    const plainRest = rest.every((child) => child.type === 'text' || child.type === 'inlineCode')
      && (rest.length === 0 || (rest[0].type === 'text' && /^ — \S/.test(rest[0].value)));
    if (versionLabel?.length === 1 && versionLabel[0].type === 'text' && plainRest
        && /^Since: (?:\d+\.\d+\.\d+|Unreleased)(?: — .+)?$/.test(versionLabel[0].value)
        && (rest.length === 0 || !versionLabel[0].value.includes(' — '))) {
      const escape = (text) => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');
      const label = escape(versionLabel[0].value);
      const feature = rest.map((child) => child.type === 'inlineCode' ? `<code>${escape(child.value)}</code>` : escape(child.value)).join('');
      node.type = 'html';
      node.value = `<p class="ges-since"><strong>${label}</strong>${feature}</p>`;
      delete node.children;
      return;
    }
    if (node.type === 'code' && node.lang === 'mermaid') {
      if (!/^\s*accTitle:\s*\S/m.test(node.value) || !/^\s*accDescr:\s*\S/m.test(node.value)) {
        throw new Error(`Mermaid diagrams require accTitle and accDescr: ${source}`);
      }
      const escaped = node.value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');
      node.type = 'html';
      node.value = `<figure class="ges-diagram"><div class="ges-diagram-image" hidden></div><details open class="ges-diagram-source"><summary>Diagram source (Mermaid)</summary><pre><code>${escaped}</code></pre></details></figure>`;
      delete node.lang;
      delete node.meta;
      return;
    }
    if (!['link', 'image', 'definition'].includes(node.type)) return;
    if (node.url.startsWith('https://gameeventscript.org/')) {
      node.url = node.url.slice('https://gameeventscript.org'.length);
      return;
    }
    if (/^(?:[a-z][a-z\d+.-]*:|\/|#)/i.test(node.url)) return;
    const [relative, fragment] = node.url.split('#', 2);
    const resolved = path.posix.normalize(path.posix.join(path.posix.dirname(source), decodeURIComponent(relative)));
    const mapped = documents.get(resolved);
    node.url = mapped
      ? `/${mapped.replace(/\/index$/, '')}/${fragment ? `#${fragment}` : ''}`
      : `${github}/blob/main/${resolved.split('/').map(encodeURIComponent).join('/')}${fragment ? `#${fragment}` : ''}`;
  });
  groupLanguageTabs(tree);
  const frontmatter = {
    title: titleMatch[1],
    description: `${titleMatch[1]} — Game Event Script documentation.`,
    editUrl: `${github}/edit/main/${source}`,
    banner: { content: 'Development documentation. Check the <a href="/docs/changelog/">changelog</a> when using a published package.' },
  };
  const target = path.join(output, destination + '.md');
  await mkdir(path.dirname(target), { recursive: true });
  await writeFile(target, `---\n${Object.entries(frontmatter).map(([key, value]) => `${key}: ${JSON.stringify(value)}`).join('\n')}\n---\n\n${markdown.stringify(tree)}`);
}
console.log(`Prepared ${documents.size} pages from canonical repository Markdown.`);
