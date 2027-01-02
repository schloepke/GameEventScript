#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Check generated editor assets and adapters using disposable files and a fake CLI."""
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import types
import unittest
import zipfile
from unittest.mock import patch
from urllib.parse import parse_qs, urlparse, unquote
import html

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parent.parent
SUPPORT = ROOT / 'tools/editors/support'


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


if '--require-bat' in sys.argv:
    sys.argv.remove('--require-bat')
    if not (shutil.which('bat') or shutil.which('batcat')):
        raise SystemExit('bat or batcat is required for syntax-engine verification.')

GEN = load('editor_generator', ROOT / 'scripts/sync-editor-bundles.py')
DATA = json.loads((SUPPORT / 'completions.json').read_text())
sublime = types.ModuleType('sublime')
sublime.load_resource = lambda _: json.dumps(DATA)
sublime.INHIBIT_WORD_COMPLETIONS = 1
plugin = types.ModuleType('sublime_plugin')
plugin.EventListener = object
with patch.dict(sys.modules, sublime=sublime, sublime_plugin=plugin):
    COMPLETION = load('ges_completion_test', SUPPORT / 'ges_completions.py')


def tokenize(grammar, text):
    """Scope the captures of a TextMate grammar's match and begin/end rules line by line, choosing the earliest match and
    among equal ones the first rule, as TextMate does: a small model of the engine for grammar tests."""
    repository = grammar['repository']

    def expand(patterns):
        for pattern in patterns:
            if 'include' in pattern:
                yield from expand(repository[pattern['include'][1:]]['patterns'])
            elif 'match' in pattern or 'begin' in pattern:
                yield pattern
            else:
                yield from expand(pattern['patterns'])

    def scoped(match, captures, name=None):
        result = [(match.group(0), name)] if name else []
        for group, capture in captures.items():
            if match.group(int(group)):
                result.append((match.group(int(group)), capture['name']))
        return result

    tokens = []
    stack = [(None, grammar['patterns'], {})]
    for line in text.split('\n'):
        position = 0
        while position <= len(line):
            end, patterns, _ = stack[-1]
            best = None
            if end is not None and (found := re.compile(end).search(line, position)):
                best = (found.start(), found, None)
            for rule in expand(patterns):
                found = re.compile(rule.get('match') or rule['begin']).search(line, position)
                if found and (best is None or found.start() < best[0]):
                    best = (found.start(), found, rule)
            if best is None:
                break
            _, found, rule = best
            if rule is None:
                tokens.extend(scoped(found, stack.pop()[2]))
            elif 'begin' in rule:
                tokens.extend(scoped(found, rule.get('beginCaptures', {})))
                stack.append((rule['end'], rule.get('patterns', []), rule.get('endCaptures', {})))
            else:
                tokens.extend(scoped(found, rule.get('captures', {}), rule.get('name')))
            position = found.end() if found.end() > position else position + 1
    return tokens


class EditorTests(unittest.TestCase):
    @unittest.skipUnless(shutil.which('node'), 'Node.js required for VS Code execution checks')
    def test_vscode_commands_and_packaged_markdown_highlighting(self):
        subprocess.run(['node', '--test', str(ROOT / 'scripts/test-vscode-extension.cjs')], check=True, capture_output=True)
        subprocess.run(['node', '--test', str(ROOT / 'scripts/test-vscode-gesb.cjs')], check=True, capture_output=True)
        with tempfile.TemporaryDirectory() as directory:
            with zipfile.ZipFile(ROOT / 'tools/editors/VS Code/GameEventScript-VSCode.vsix') as archive:
                archive.extractall(directory)
            environment = dict(os.environ, GES_VSCODE_EXTENSION_ROOT=str(Path(directory) / 'extension'))
            result = subprocess.run(['node', '--test', str(ROOT / 'scripts/test-vscode-markdown.cjs')],
                                    env=environment, capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stdout + result.stderr)

    def test_prebuilt_vscode_package_matches_sources(self):
        root = ROOT / 'tools/editors/VS Code'
        files = {
            'package.json': 'package.json',
            'extension.js': 'extension.js',
            'ges-completions.js': 'ges-completions.js',
            'language-server.js': 'language-server.js',
            'completions.json': 'completions.json',
            'markdown-preview.js': 'markdown-preview.js',
            'markdown-preview.css': 'markdown-preview.css',
            'gesb-reader.js': 'gesb-reader.js',
            'gesb-viewer.js': 'gesb-viewer.js',
            'gesb-viewer.css': 'gesb-viewer.css',
            'readme.md': 'README.md',
            'LICENSE.txt': 'LICENSE',
        }
        for pattern in ('*-language-configuration.json', 'syntaxes/*.json', 'snippets/*.json'):
            for path in root.glob(pattern):
                relative = path.relative_to(root).as_posix()
                files[relative] = relative
        with zipfile.ZipFile(root / 'GameEventScript-VSCode.vsix') as archive:
            dependencies = {name for name in archive.namelist() if name.startswith('extension/node_modules/')}
            self.assertEqual({'[Content_Types].xml', 'extension.vsixmanifest'} |
                             {'extension/' + name for name in files} | dependencies, set(archive.namelist()))
            manifest = json.loads((root / 'package.json').read_text())
            lock = json.loads((root / 'package-lock.json').read_text())
            self.assertEqual(manifest['dependencies'], lock['packages']['']['dependencies'])
            locked = {path.removeprefix('node_modules/'): package for path, package in lock['packages'].items() if path}
            self.assertEqual(set(locked), {name.split('/')[2] for name in dependencies})
            for name, package in locked.items():
                folder = 'extension/node_modules/' + name + '/'
                self.assertEqual(package['version'], json.loads(archive.read(folder + 'package.json'))['version'])
                self.assertIn(package['license'], ('MIT', 'ISC'))
                self.assertTrue(any(re.fullmatch(r'licen[cs]e(\.md|\.txt)?', file.removeprefix(folder), re.IGNORECASE) for file in dependencies if file.startswith(folder)),
                                name + ' without its license')
            for name in ('vscode-oniguruma/LICENSE.txt', 'vscode-oniguruma/NOTICES.txt',
                         'vscode-oniguruma/release/onig.wasm', 'vscode-textmate/LICENSE.md'):
                self.assertIn('extension/node_modules/' + name, dependencies)
            for packaged, source in files.items():
                self.assertEqual((root / source).read_bytes(), archive.read('extension/' + packaged),
                                 source + ': rebuild with bash scripts/package-vscode.sh')

    def test_vscode_languages_resolve_grammars_and_embedded_source(self):
        root = ROOT / 'tools/editors/VS Code'
        manifest = json.loads((root / 'package.json').read_text())
        self.assertTrue((root / manifest['main']).is_file())
        self.assertNotIn('browser', manifest)
        contributions = manifest['contributes']
        languages = {item['id']: item for item in contributions['languages']}
        self.assertEqual({'.ges'}, set(languages['ges']['extensions']))
        self.assertEqual({'.gesa'}, set(languages['gesa']['extensions']))
        self.assertEqual({'.gesd'}, set(languages['gesd']['extensions']))
        self.assertEqual({'.gess'}, set(languages['gess']['extensions']))
        scopes = {}
        for grammar in contributions['grammars']:
            data = json.loads((root / grammar['path']).read_text())
            self.assertEqual(grammar['scopeName'], data['scopeName'])
            scopes[data['scopeName']] = grammar
            for language in grammar.get('embeddedLanguages', {}).values():
                self.assertIn(language, languages)
        self.assertIn('source.gameeventscript', scopes)
        self.assertEqual({
            'meta.embedded.block.gameeventscript.assembler': 'ges',
            'meta.embedded.line.gameeventscript.assembler': 'ges',
        }, scopes['source.gameeventscript.assembler']['embeddedLanguages'])
        for language in languages.values():
            configuration = json.loads((root / language['configuration']).read_text())
            self.assertEqual('//', configuration['comments']['lineComment'])
        config = json.loads((root / languages['gesa']['configuration']).read_text())
        markers = config['folding']['markers']
        self.assertRegex('.region "Code"', markers['start'])
        self.assertNotRegex('.region-end "Code"', markers['start'])
        self.assertRegex('.region-end "Code"', markers['end'])
        for item in contributions['snippets']:
            self.assertIn(item['language'], languages)
            snippets = json.loads((root / item['path']).read_text())
            self.assertEqual({snippet['trigger'] for snippet in DATA['snippets' if item['language'] == 'ges' else 'schemaSnippets']},
                             {snippet['prefix'] for snippet in snippets.values()})

    def test_generated_files_match_and_scope_captures_are_preserved(self):
        for path, text in GEN.generate().items():
            self.assertEqual(text, path.read_text(), str(path))
        value = GEN.rules([{'begin': 'a', 'end': 'b', 'name': 'outer', 'contentName': 'inner',
                            'beginCaptures': {'1': {'name': 'start'}}, 'endCaptures': {'2': {'name': 'end'}},
                            'patterns': [{'match': 'bb', 'name': 'escaped'}], 'applyEndPatternLast': True}])[0]
        self.assertEqual({1: 'start'}, value['captures'])
        self.assertEqual({'match': 'b', 'pop': True, 'captures': {2: 'end'}}, value['push'][-1])
        self.assertEqual({'meta_content_scope': 'inner'}, value['push'][1])
        with self.assertRaises(ValueError):
            GEN.rules([{'match': '.', 'unknownFutureBehavior': True}])

    def test_document_grammar_marks_block_heads_only_at_value_starts(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptDocument.tmbundle/Syntaxes/GameEventScriptDocument.tmLanguage.json').read_text())
        heads = 'entity.name.tag.block.gameeventscript.document'
        braces = 'punctuation.section.block.gameeventscript.document'
        source = (":Schema(:View)\nroot: when addBefore {\n  text title, wrap: true\n  spacer\n  icon 'x'\n  row {text 5}\n}\n"
                  "list: [row 'a', spacer]\nkey: [a: b, c: 1]\npath: fault.text\nnone: true x\nlabel: row gap: #s, role: #main\n")
        tokens = tokenize(grammar, source)
        self.assertEqual(['when', 'text', 'icon', 'row', 'text', 'row', 'row'], [text for text, scope in tokens if scope == heads])
        self.assertEqual(['{', '{', '}', '}'], [text for text, scope in tokens if scope == braces])
        store = ":Store(@Hull)\n@Hull {\n  import 'x.gesd'\n  module drone {\n    light: [armor: 20]\n  }\n}\n"
        tokens = tokenize(grammar, store)
        self.assertEqual([], [text for text, scope in tokens if scope == heads])
        self.assertEqual(['{', '{', '}', '}'], [text for text, scope in tokens if scope == braces])
        self.assertTrue(re.search(grammar['foldingStartMarker'], 'root: row {'))
        self.assertTrue(re.search(grammar['foldingStopMarker'], '  }'))
        self.assertFalse(re.search(grammar['foldingStartMarker'], 'root: row {}'))

    def test_completion_contexts_match_in_both_editors(self):
        for line, current, expected, absent in [
            ('x as ', '', ':Number', 'emit'), ('x as :N', 'N', 'Number', ':Number'),
            ('x is :', '', 'Text', 'fold'), ('items[:f', 'f', 'fold', 'function'),
            (':Nu', 'Nu', 'Number', 'emit'), ('em', 'em', 'emit', 'Number'),
            ('"é"; x as ', '', ':Number', 'emit'),
        ]:
            with self.subTest(line=line):
                python = [w for w in COMPLETION.candidates(line) if w.lstrip(':').lower().startswith(current.lower())]
                env = dict(os.environ, TM_CURRENT_LINE=line, TM_LINE_INDEX=str(len(line.encode())), TM_CURRENT_WORD=current, TM_SCOPE='source.gameeventscript')
                perl = subprocess.check_output(['perl', str(SUPPORT / 'complete.pl')], env=env, text=True).splitlines()
                self.assertEqual(python, perl)
                if shutil.which('node'):
                    script = ('const c = require(process.argv[1]).candidates(process.argv[2]) || [];'
                              'const p = process.argv[3].toLowerCase();'
                              'console.log(c.filter(w => w.replace(/^:/, "").toLowerCase().startsWith(p)).join("\\n"))')
                    node = subprocess.check_output(['node', '-e', script, str(SUPPORT / 'ges-completions.js'), line, current], text=True).splitlines()
                    self.assertEqual(python, node)
                self.assertIn(expected, perl)
                self.assertNotIn(absent, perl)
        result = subprocess.check_output(['perl', str(SUPPORT / 'complete.pl')], env=dict(
            os.environ, TM_CURRENT_LINE='x as :N', TM_LINE_INDEX='7',
            TM_CURRENT_WORD=':N', TM_SCOPE='source.gameeventscript'), text=True).splitlines()
        self.assertIn(':Number', result)
        self.assertNotIn('Number', result)
        for scope in ('source.gameeventscript comment.line', 'source.gameeventscript string.quoted.double'):
            result = subprocess.check_output(['perl', str(SUPPORT / 'complete.pl')], env=dict(os.environ, TM_SCOPE=scope), text=True)
            self.assertEqual('', result)
        class ExcludedView:
            def match_selector(self, point, selector):
                return False
        self.assertIsNone(COMPLETION.GesCompletions().on_query_completions(ExcludedView(), '', [1]))

    def test_textmate_commands_quote_paths_preserve_status_and_escape_output(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            fake = root / 'ges'
            fake.write_text('#!' + sys.executable + '\nimport json,sys\nprint(json.dumps(sys.argv[1:]))\nprint("<script>unsafe</script>")\nsys.exit(7 if sys.argv[1]=="run" else 0)\n')
            fake.chmod(0o755)
            source = root / 'quoted " and $(touch unexpected) ü.ges'
            source.write_text('on Main {}')
            source.with_suffix('.gesb').write_bytes(b'fixture')
            env = dict(os.environ, PATH=str(root) + os.pathsep + os.environ['PATH'], TM_FILEPATH=str(source), TM_BUNDLE_SUPPORT=str(SUPPORT))
            for action in ('check', 'compile', 'run', 'dump'):
                result = subprocess.run(['bash', str(SUPPORT / 'ges-command.sh'), action], env=env, text=True, capture_output=True)
                self.assertEqual(7 if action == 'run' else 0, result.returncode, result.stderr)
                expected = str(source.with_suffix('.gesb')) if action == 'dump' else str(source)
                self.assertIn(json.dumps([action, expected]), html.unescape(result.stdout))
                self.assertIn('&lt;script&gt;', result.stdout)
                self.assertFalse((root / 'unexpected').exists())
            source.with_suffix('.gesb').unlink()
            result = subprocess.run(['bash', str(SUPPORT / 'ges-command.sh'), 'dump'], env=env, text=True, capture_output=True)
            self.assertEqual(1, result.returncode)
            self.assertIn('Compile the source first', result.stdout)
            missing = dict(env, PATH=str(root / 'missing'))
            result = subprocess.run(['/bin/bash', str(SUPPORT / 'ges-command.sh'), 'check'], env=missing, text=True, capture_output=True)
            self.assertEqual(127, result.returncode)
            self.assertIn('CLI not found', result.stdout)

    def test_error_links_preserve_special_characters(self):
        path = '/tmp/ü # " <test>.ges'
        result = subprocess.check_output(['perl', str(SUPPORT / 'output.pl')], input=path + '(4,9): error compile.example: <bad>\n', text=True)
        url = html.unescape(re.search('href="([^"]+)"', result)[1])
        query = parse_qs(urlparse(url).query)
        self.assertEqual(path, unquote(urlparse(query['url'][0]).path))
        self.assertEqual(['4'], query['line'])
        self.assertEqual(['9'], query['column'])
        self.assertIn('&lt;bad&gt;', result)

    def test_schema_extension_blocks_scope_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptSchema.tmbundle/Syntaxes/GameEventScriptSchema.tmLanguage.json').read_text())
        text = 'extension :chart.sea {\n  function find(_ key: near: :Text) -> :List(:Boat) optional\n  predicate max(function: @Dock)\n}\nschema :A as { extension: :Text max 8, function: :Boolean }\n'
        tokens = [(token, scope.removesuffix('.gameeventscript.schema')) for token, scope in tokenize(grammar, text)]
        for expected in (('extension', 'keyword.other'), (':chart.sea', 'support.function.extension'), ('function', 'keyword.other'), ('find', 'entity.name.function'),
                         ('key', 'variable.parameter'), ('near', 'variable.parameter'), ('optional', 'keyword.other'), ('predicate', 'keyword.other'),
                         ('max', 'entity.name.function'), ('function', 'variable.parameter'), ('max', 'keyword.other')):
            self.assertIn(expected, tokens)
        # Outside a block the words are ordinary field names.
        self.assertEqual(1, tokens.count(('extension', 'keyword.other')))
        self.assertEqual(1, tokens.count(('function', 'keyword.other')))

    def test_schema_external_blocks_scope_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptSchema.tmbundle/Syntaxes/GameEventScriptSchema.tmLanguage.json').read_text())
        text = ('external :Arc_Line as {\n  start: :Point(unit)\n  constructor: :Text\n  constructor (max, step: near: :Quantity( unit ) | :Number integer, key) // unit\n}\n'
                'extension :a { function f(unit: :Quantity(unit)) -> :Arc_Line }\nschema :A as { external: :Text max 8, constructor: :Boolean, unit: :Quantity(m) }\n')
        tokens = [(token, scope.removesuffix('.gameeventscript.schema')) for token, scope in tokenize(grammar, text)]
        for expected in (('external', 'keyword.other'), (':Arc_Line', 'support.type'), ('start', 'variable.parameter'), ('constructor', 'variable.parameter'), ('constructor', 'keyword.other'),
                         ('max', 'variable.parameter'), ('step', 'variable.parameter'), ('near', 'variable.parameter'), ('integer', 'keyword.other'), ('key', 'variable.parameter'),
                         ('unit', 'variable.parameter'), ('max', 'keyword.other')):
            self.assertIn(expected, tokens)
        # The unit words of three types; outside a block the words are ordinary field names.
        self.assertEqual(3, tokens.count(('unit', 'keyword.other')))
        self.assertEqual(1, tokens.count(('external', 'keyword.other')))
        self.assertEqual(1, tokens.count(('constructor', 'keyword.other')))

    def test_schema_import_sets_scope_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptSchema.tmbundle/Syntaxes/GameEventScriptSchema.tmLanguage.json').read_text())
        text = ('imports Drones {\n  Common, engine.world // all\n  inbound Hit leading (from, unit) from engine.damage\n  :Size, @Unit, :navigation.core\n  open outbound Ping partial\n'
                '  open engine.maps\n  outbound Log by name from by.name\n  open.core\n}\nschema :A as { imports: :Text max 8, open: :Boolean, inbound: :Boolean }\n')
        tokens = [(token, scope.removesuffix('.gameeventscript.schema')) for token, scope in tokenize(grammar, text)]
        for expected in (('imports', 'keyword.other'), ('Drones', 'entity.name.type.message'), ('engine.world', 'entity.name.namespace'), ('inbound', 'keyword.other'), ('leading', 'keyword.other'),
                         ('from', 'variable.parameter'), ('unit', 'variable.parameter'), ('from', 'keyword.other'), ('engine.damage', 'entity.name.namespace'), (':Size', 'support.type'),
                         ('@Unit', 'support.type.handle'), (':navigation.core', 'support.function.extension'), ('outbound', 'keyword.other'), ('partial', 'keyword.other'),
                         ('engine.maps', 'entity.name.namespace'), ('by name', 'keyword.other'), ('by.name', 'entity.name.namespace'), ('open.core', 'entity.name.namespace')):
            self.assertIn(expected, tokens)
        # Outside a block the words are ordinary field names.
        self.assertEqual(1, tokens.count(('imports', 'keyword.other')))
        self.assertEqual(2, tokens.count(('open', 'keyword.other')))
        self.assertEqual(1, tokens.count(('inbound', 'keyword.other')))

    def test_schema_module_scopes_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptSchema.tmbundle/Syntaxes/GameEventScriptSchema.tmLanguage.json').read_text())
        text = '// The engine.\nmodule engine.damage2 // here\nschema :A as {\n  module: :Boolean\n  other: :Boolean\n}\nmessage B(module: :Text)\n'
        tokens = [(token, scope.removesuffix('.gameeventscript.schema')) for token, scope in tokenize(grammar, text)]
        self.assertEqual(1, tokens.count(('module', 'keyword.other')))
        self.assertIn(('engine.damage2', 'entity.name.namespace'), tokens)

    def test_schema_added_fields_scope_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScriptSchema.tmbundle/Syntaxes/GameEventScriptSchema.tmLanguage.json').read_text())
        text = 'open schema :A as { open: :Boolean, extend: :Number }\nextend schema :A with { b: :Number optional }\n'
        tokens = [(token, scope.removesuffix('.gameeventscript.schema')) for token, scope in tokenize(grammar, text)]
        for word in ('open', 'extend', 'with', 'optional'):
            self.assertEqual(1, tokens.count((word, 'keyword.other')), word)

    def test_imports_scope_like_the_highlighter(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScript.tmbundle/Syntaxes/GameEventScript.tmLanguage.json').read_text())
        text = ('import engine.damage // here\nimport :Size, @Target from engine.length\nimport :math.core,\n  :Unit_State\n'
                'import inbound Hit partial leading (drone, from)\nimport outbound Log by name\nimport by.name\non inbound(by, name) { let import be leading }\n')
        tokens = [(token, scope.removesuffix('.gameeventscript')) for token, scope in tokenize(grammar, text) if scope]
        for expected in (('engine.damage', 'entity.name.namespace'), (':Size', 'entity.name.type.custom'), ('@Target', 'entity.name.type.custom'),
                         ('engine.length', 'entity.name.namespace'), (':math.core', 'support.function.extension'), (':Unit_State', 'entity.name.type.custom'),
                         ('Hit', 'entity.name.type.class.message'), ('by.name', 'entity.name.namespace'), ('drone', 'variable.parameter.label'), ('from', 'variable.parameter.label')):
            self.assertIn(expected, tokens)
        # Behind the imports the words are ordinary names.
        for word, count in {'import': 6, 'from': 1, 'inbound': 1, 'outbound': 1, 'partial': 1, 'leading': 1, 'by name': 1, 'by': 0, 'name': 0}.items():
            self.assertEqual(count, tokens.count((word, 'keyword.other.definition')), word)

    def test_export_is_a_keyword_only_before_function(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScript.tmbundle/Syntaxes/GameEventScript.tmLanguage.json').read_text())
        for text, expected in {'export function damage(x) be x\n': [('export', True), ('function', True), ('damage', False)],
                               'on A(export) { emit B(export: export) }\n': [('export', False)]}.items():
            tokens = tokenize(grammar, text)
            for word, keyword in expected:
                scopes = [scope or '' for token, scope in tokens if token == word]
                self.assertTrue(all(scope.startswith('keyword') == keyword for scope in scopes), (text, word, scopes))
        self.assertIn(('damage', 'entity.name.function.gameeventscript'), tokenize(grammar, 'export function damage(x) be x\n'))

    def test_return_is_a_keyword_only_at_the_start_of_a_statement(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScript.tmbundle/Syntaxes/GameEventScript.tmLanguage.json').read_text())
        for text, count in {'function f(x) {\n  if x > 1 return x\n  if x { return "a"; return }\n  return [x]\n}\n': 4,
                            'on A(return) {\n  emit B(\n    return: return, c: a.return + return * 2)\n}\n': 0}.items():
            tokens = [token for token, scope in tokenize(grammar, text) if scope == 'keyword.control.gameeventscript']
            self.assertEqual(count, tokens.count('return'), text)

    def test_failure_words_are_keywords_only_in_their_forms(self):
        grammar = json.loads((ROOT / 'tools/editors/TextMate/GameEventScript.tmbundle/Syntaxes/GameEventScript.tmLanguage.json').read_text())
        for text, words in {'function f(x) {\n  try let y be x on failure as reason, details {\n    fail reason with [a: details]\n  }\n  try x on failure { fail }\n'
                            '  return x default fail #a\n}\n': ['try', 'on', 'failure', 'as', 'fail', 'try', 'on', 'failure', 'fail'],
                            'on A(x) {\n  let try be failure of x\n  let fail be failure details of x\n  emit B(fail: x.fail, failure: x, c: fail is 2, try: try)\n}\n': []}.items():
            tokens = [token.strip() for token, scope in tokenize(grammar, text) if scope == 'keyword.control.gameeventscript']
            self.assertEqual(words, [token for token in tokens if token in ('try', 'on', 'failure', 'as', 'fail')], text)

    @unittest.skipUnless(shutil.which('bat') or shutil.which('batcat'), 'bat not installed; adapter checks still run')
    def test_bat_loads_all_grammars_and_highlights_embedded_source(self):
        bat = shutil.which('bat') or shutil.which('batcat')
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            syntax = root / 'config/syntaxes'
            syntax.mkdir(parents=True)
            for path in (ROOT / 'tools/editors/Sublime Text/GameEventScript').glob('*.sublime-syntax'):
                shutil.copy2(path, syntax / path.name)
            env = dict(os.environ, BAT_CONFIG_DIR=str(root / 'config'), BAT_CACHE_PATH=str(root / 'cache'))
            subprocess.run([bat, 'cache', '--build'], env=env, check=True, capture_output=True)
            languages = subprocess.check_output([bat, '--list-languages', '--color=never'], env=env, text=True)
            self.assertIn('GameEventScript', languages)
            self.assertIn('gesa', languages)
            self.assertIn('gesd', languages)
            examples = {
                'ges': 'module test.bot\n// comment\non Main(args) { emit ConsoleOut("Hello ""pilot""", 20%) with #ready }\n'
                       'on Hit(target: @Unit|@Building~) { if target is @Unit~ { emit ConsoleOut(target as @Unit) } }\n',
                'gesa': '.segment source "bot.ges"\non Main(args) { emit ConsoleOut("hello", 20%) }\n.segment code\n.source-line "bot.ges" 1 | let x be 2\n',
                'gesd': ":Schema(:DriveUnit)\n// comment\nid: 'drive', kind: #drive\nspeed: 10m/s\ndone: :Message(Done(v: 1) with #a)\n",
            }
            for extension, source in examples.items():
                path = root / ('sample.' + extension)
                path.write_text(source)
                output = subprocess.check_output([bat, '--style=plain', '--paging=never', '--color=always', '--theme=Monokai Extended', str(path)], env=env, text=True)
                ansi = r'\x1b\[[0-9;]*m'
                self.assertEqual(source, re.sub(ansi, '', output))
                self.assertGreater(len(set(re.findall(ansi, output))), 3)
                if extension == 'gesa':
                    embedded = output.splitlines()[1]
                    self.assertGreater(len(set(re.findall(ansi, embedded))), 3)


if __name__ == '__main__':
    unittest.main()
