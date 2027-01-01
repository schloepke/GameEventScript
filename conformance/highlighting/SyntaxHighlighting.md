<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Shared syntax-highlighting cases

These presentation cases are consumed by the independent C# and Swift
Syntax native test adapters. They are not VM/language acceptance
cases and do not require Runtime, Compiler or Conformance packages.

Each `highlight` block has source, language and expected ranges selected by text
and optional zero-based occurrence. Every UTF-16 code unit of the selected range
must have the specified kind. `diagnostics`, when present, lists every diagnostic
of the result in order: its code and the range it covers, selected the same way;
an optional `length` replaces the selected text's length, such as 0 for a position,
and `after` selects the position after the text.
A diagnostic is an error unless its `severity` says `warning`.
`validation`, when present, highlights the source as `source.ges` of a validation instead of alone, by
[the rules for findings](../../specs/SyntaxHighlighting.md#findings-of-a-validation): `schemas` are the texts of its
schema set, `open`, `imports` and `messages` (`off`, `warn` or `error`) what the host sets, and `sources` maps the
names of further sources, which stand behind it, to their texts. A schema is highlighted as `source.gess` of a validation of schemas, which takes
only `sources`.
Cases without the key `diagnostics` do not check them; most are fragments, not programs. Adapters additionally verify
complete coverage, that each span lists exactly the diagnostics overlapping it,
and ANSI text preservation.

```highlight
{"name":"declarations and dispatch","language":"ges","source":"module bot.demo\non Main(args) { let result be 12; emit Done(result) }","expect":[{"text":"module","kind":"keyword"},{"text":"bot.demo","kind":"module"},{"text":"on","kind":"keyword"},{"text":"Main","kind":"message"},{"text":"args","kind":"identifier"},{"text":"let","kind":"keyword"},{"text":"result","kind":"identifier"},{"text":"12","kind":"number"},{"text":"emit","kind":"keyword"},{"text":"Done","kind":"message"}]}
```

```highlight
{"name":"strings quotes and comments","language":"ges","source":"'a''emit 42' \"b\"\"#ready\" // emit 12\nlet x be 7","expect":[{"text":"'a''emit 42'","kind":"string"},{"text":"''","kind":"string"},{"text":"\"b\"\"#ready\"","kind":"string"},{"text":"// emit 12","kind":"comment"},{"text":"let","kind":"keyword"},{"text":"7","kind":"number"}]}
```

```highlight
{"name":"unfinished multiline string unicode","language":"ges","source":"emit Out(\"😀é\r\nemit Nothing\nlast","expect":[{"text":"emit","kind":"keyword"},{"text":"\"😀é\r\nemit Nothing\nlast","kind":"string"}]}
```

```highlight
{"name":"units types and constants","language":"ges","source":"constant $speed be 12m\nlet amount be 10%\nlet dice be roll dice 2d6\nlet x be :Number(42)\nemit Done(#ready, $speed)","expect":[{"text":"$speed","kind":"constant"},{"text":"12m","kind":"number"},{"text":"10%","kind":"number"},{"text":"2d6","kind":"number"},{"text":":Number","kind":"type"},{"text":"#ready","kind":"tag"}]}
```

```highlight
{"name":"physical unit literals and quantity types","language":"ges","source":"let speed be 10m/s\nlet split be 10m / s\nlet delay be 250ms\nlet turn be 120deg/s\nlet x be 5 as :Quantity(m/s^2)\nlet f be 21400N\nlet gap be 10mm\nlet energy be 1.5kWh\nlet push be 6m/s²\nlet rate be 5 as :Quantity(Hz)","expect":[{"text":"10m/s","kind":"number"},{"text":"10m","kind":"number","occurrence":1},{"text":"250ms","kind":"number"},{"text":"120deg/s","kind":"number"},{"text":"Quantity","kind":"type"},{"text":"m/s^2","kind":"builtin"},{"text":"21400N","kind":"number"},{"text":"10mm","kind":"number"},{"text":"1.5kWh","kind":"number"},{"text":"6m/s²","kind":"number"},{"text":"Quantity","kind":"type","occurrence":1},{"text":"Hz","kind":"builtin"}]}
```

```highlight
{"name":"meter per watt literals and quantity type","language":"ges","source":"let a be 5m/kW\nlet b be 5m / kW\nlet c be 5m/kWh\nlet d be 50m/2kW\nlet x be 5 as :Quantity(m/W)","expect":[{"text":"5m/kW","kind":"number"},{"text":"5m","kind":"number","occurrence":1},{"text":"kW","kind":"identifier","occurrence":1},{"text":"5m","kind":"number","occurrence":2},{"text":"kWh","kind":"identifier"},{"text":"50m","kind":"number"},{"text":"2kW","kind":"number"},{"text":"m/W","kind":"builtin"}]}
```

```highlight
{"name":"thermal unit literals and quantity types","language":"ges","source":"let g be 3W/K\nlet m be 250mW/K\nlet c be 2kJ/K\nlet split be 10W / K\nlet x be 5 as :Quantity(J/K)","expect":[{"text":"3W/K","kind":"number"},{"text":"250mW/K","kind":"number"},{"text":"2kJ/K","kind":"number"},{"text":"10W","kind":"number"},{"text":"J/K","kind":"builtin","occurrence":1}]}
```

```highlight
{"name":"mechanical and electrical unit literals and quantity types","language":"ges","source":"let p be 101.3kPa\nlet c be 4.18kJ/(kg*K)\nlet t be 5N*m\nlet r be 4.7kΩ\nlet q be 2Ah\nlet split be 10N / 2m²\nlet x be 5 as :Quantity(J/(kg·K))","expect":[{"text":"101.3kPa","kind":"number"},{"text":"4.18kJ/(kg*K)","kind":"number"},{"text":"5N*m","kind":"number"},{"text":"4.7kΩ","kind":"number"},{"text":"2Ah","kind":"number"},{"text":"10N","kind":"number"},{"text":"2m²","kind":"number"},{"text":"J/(kg·K)","kind":"builtin"}]}
```

```highlight
{"name":"area volume flux level and rate literals","language":"ges","source":"let area be 2m²\nlet sq be 2m^2\nlet vol be 0.5m³\nlet flux be 14mW/m²\nlet level be 6dB\nlet mass be 2t\nlet split be 4 / s\nlet rate be 4/s\nlet power be (2m)²\nlet x be 5 as :Quantity(W/m^2)","expect":[{"text":"2m²","kind":"number"},{"text":"2m^2","kind":"number"},{"text":"0.5m³","kind":"number"},{"text":"14mW/m²","kind":"number"},{"text":"6dB","kind":"number"},{"text":"2t","kind":"number"},{"text":"4","kind":"number","occurrence":1},{"text":"s","kind":"identifier","occurrence":4},{"text":"4/s","kind":"number"},{"text":"2m","kind":"number","occurrence":2},{"text":"²","kind":"keyword","occurrence":2},{"text":"W/m^2","kind":"builtin"}]}
```

```highlight
{"name":"new syntax and selectors","language":"ges","source":"if let x be value; x has value { emit after 0.2s Done(x) }\nlet result be values[:fold acc be 0, item => acc + item]\nlet parts be text[:split on whitespace]","expect":[{"text":"if","kind":"keyword"},{"text":"let","kind":"keyword"},{"text":"after","kind":"keyword"},{"text":"0.2s","kind":"number"},{"text":":fold","kind":"builtin"},{"text":":split","kind":"builtin"},{"text":"=>","kind":"keyword"}]}
```

```highlight
{"name":"named timers and cancel","language":"ges","source":"on Start { emit every 1s named 'beat' Beat(); let gone be cancel 'beat'; let some be cancel named; let any be cancel all }\non Beat(`cancel`) { let `cancel` be 1 }","expect":[{"text":"every","kind":"keyword"},{"text":"1s","kind":"number"},{"text":"named","kind":"keyword"},{"text":"'beat'","kind":"string"},{"text":"cancel","kind":"keyword"},{"text":"named","kind":"keyword","occurrence":1},{"text":"cancel","kind":"keyword","occurrence":2},{"text":"all","kind":"keyword"},{"text":"`cancel`","kind":"identifier"},{"text":"`cancel`","kind":"identifier","occurrence":1}]}
```

```highlight
{"name":"remove first names a binding unless from follows on its line","language":"ges","source":"record :Wave as { speed: :Number default 0, tags: :List(:Text) max 2 default [] }\nhandle @Wave of :Wave with id :Number integer between 0 and 9\non Go(first as @Wave) {\n  transaction {\n    remove first from first.tags\n    remove first\n    set @Wave(1).speed to 2\n  }\n}","expect":[{"text":"first","kind":"identifier"},{"text":"first","kind":"keyword","occurrence":1},{"text":"from","kind":"keyword"},{"text":"first","kind":"identifier","occurrence":2},{"text":"remove","kind":"keyword","occurrence":1},{"text":"first","kind":"identifier","occurrence":3},{"text":"set","kind":"keyword"}]}
```

```highlight
{"name":"transactions verbs and deferred sends","language":"ges","source":"record :Wave as { speed: :Number default 0, tags: :List(:Text) max 2 default [] }\nhandle @Wave of :Wave with id :Number integer between 0 and 9\non Go(set) {\n  let t be transaction { set @Wave(1).speed to 2; add 1 to @Wave(1).speed; scale @Wave(1).speed by 2; raise @Wave(1).speed to at least 1; append 'x' to @Wave(1).tags; remove first from @Wave(1).tags; remove @Wave(2) }\n  emit on every change of @Wave(1) named 'w' Seen()\n  emit on creation of @Wave as wave Seen()\n  emit on success of t Done()\n}","expect":[{"text":"handle","kind":"keyword"},{"text":"transaction","kind":"keyword"},{"text":"set","kind":"identifier"},{"text":"set","kind":"keyword","occurrence":1},{"text":"to","kind":"keyword"},{"text":"add","kind":"keyword"},{"text":"scale","kind":"keyword"},{"text":"by","kind":"keyword"},{"text":"raise","kind":"keyword"},{"text":"at","kind":"keyword"},{"text":"least","kind":"keyword"},{"text":"append","kind":"keyword"},{"text":"remove","kind":"keyword"},{"text":"first","kind":"keyword","occurrence":0},{"text":"remove","kind":"keyword","occurrence":1},{"text":"on","kind":"keyword","occurrence":1},{"text":"every","kind":"keyword"},{"text":"change","kind":"keyword"},{"text":"of","kind":"keyword","occurrence":1},{"text":"creation","kind":"keyword"},{"text":"success","kind":"keyword"},{"text":"@Wave","kind":"type","occurrence":2}]}
```

```highlight
{"name":"change request refusals","language":"ges","source":"on changeRequest(request) for @P {\n  for change in request.changes { refuse change at steps[1].name with #empty }\n  accept\n}\non Check(refuse) { emit Out(value: refuse) }\n","expect":[{"text":"refuse","kind":"keyword"},{"text":"at","kind":"keyword"},{"text":"with","kind":"keyword"},{"text":"steps","kind":"identifier"},{"text":"name","kind":"identifier"},{"text":"#empty","kind":"tag"},{"text":"accept","kind":"keyword"},{"text":"refuse","occurrence":1,"kind":"identifier"},{"text":"refuse","occurrence":2,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"exported functions","language":"ges","source":"export function damage(export) { return export }\nfunction export(x) be x\non A(export) { emit B(export: export(x: export)) }\n","expect":[{"text":"export","occurrence":0,"kind":"keyword"},{"text":"function","occurrence":0,"kind":"keyword"},{"text":"damage","kind":"function"},{"text":"export","occurrence":1,"kind":"identifier"},{"text":"export","occurrence":2,"kind":"identifier"},{"text":"export","occurrence":3,"kind":"function"},{"text":"export","occurrence":4,"kind":"identifier"},{"text":"export","occurrence":6,"kind":"function"},{"text":"export","occurrence":7,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"function blocks and return","language":"ges","source":"predicate find(xs, return)\n{\n  for x in xs { if x.return > return return true }\n  return\n}\n","expect":[{"text":"find","kind":"function"},{"text":"return","occurrence":0,"kind":"identifier"},{"text":"return","occurrence":1,"kind":"identifier"},{"text":"return","occurrence":2,"kind":"identifier"},{"text":"return","occurrence":3,"kind":"keyword"},{"text":"true","kind":"keyword"},{"text":"return","occurrence":4,"kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"failures","language":"ges","source":"function find(xs, fail) {\n  try let n be fail + 1 on failure as reason, details { return failure of n }\n  try find(xs: n, fail: 1)\n  on failure { fail #none with [n: n] }\n  if n is not failure return failure details of n default :Failure(#a)\n  return n default fail when xs then #b otherwise #c\n}\non Go(try, failure) { emit Out(value: try + failure) }\n","expect":[{"text":"fail","occurrence":0,"kind":"identifier"},{"text":"try","occurrence":0,"kind":"keyword"},{"text":"fail","occurrence":1,"kind":"identifier"},{"text":"failure","occurrence":0,"kind":"keyword"},{"text":"reason","kind":"identifier"},{"text":"details","occurrence":0,"kind":"identifier"},{"text":"failure","occurrence":1,"kind":"keyword"},{"text":"of","occurrence":0,"kind":"keyword"},{"text":"try","occurrence":1,"kind":"keyword"},{"text":"fail","occurrence":4,"kind":"identifier"},{"text":"fail","occurrence":6,"kind":"keyword"},{"text":"fail","occurrence":9,"kind":"keyword"},{"text":"#none","kind":"tag"},{"text":"with","kind":"keyword"},{"text":"failure","occurrence":3,"kind":"keyword"},{"text":"failure","occurrence":4,"kind":"keyword"},{"text":"details","occurrence":1,"kind":"keyword"},{"text":"of","occurrence":1,"kind":"keyword"},{"text":":Failure","kind":"type"},{"text":"try","occurrence":2,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"zero-width end and embedded block","language":"gesa","source":".segment source \"bot.ges\"\nlet x be 42\n.region-end \"source\"\n.segment code\nLoadInteger r1, #42\n","expect":[{"text":".segment","kind":"keyword"},{"text":"let","kind":"keyword"},{"text":"42","kind":"number"},{"text":"LoadInteger","kind":"keyword"},{"text":"r1","kind":"register"},{"text":"#42","kind":"number"}]}
```

```highlight
{"name":"embedded boundary inside multiline string","language":"gesa","source":".segment source \"x\"\nemit Done('😀\n.segment code\n.region-end \"source\"\nstill a string')\n.region-end \"source\"\nReturnVoid\n","expect":[{"text":"emit","kind":"keyword"},{"text":"'😀\n.segment code\n.region-end \"source\"\nstill a string'","kind":"string"},{"text":"ReturnVoid","kind":"keyword"}]}
```

```highlight
{"name":"single embedded source line CRLF","language":"gesa","source":".source-line \"file.ges\" 3 | emit Done('r2 // quoted', 12) // r3\r\nL_0: LoadInteger r1, #42\r\n","expect":[{"text":"emit","kind":"keyword"},{"text":"'r2 // quoted'","kind":"string"},{"text":"// r3","kind":"comment"},{"text":"LoadInteger","kind":"keyword"},{"text":"r1","kind":"register"},{"text":"#42","kind":"number"}]}
```

```highlight
{"name":"assembler JSON escapes","language":"gesa","source":".module \"😀\\\"name\\\\path\"\nLoadFloat r0, #1e-5\n","expect":[{"text":"\"😀\\\"name\\\\path\"","kind":"string"},{"text":"LoadFloat","kind":"keyword"},{"text":"#1e-5","kind":"number"}]}
```

```highlight
{"name":"anchors and unicode offsets","language":"ges","source":"😀\tlet x be \"é\"\r// café\rlet y be 2","expect":[{"text":"let","kind":"keyword"},{"text":"x","kind":"identifier"},{"text":"\"é\"","kind":"string"},{"text":"// café","kind":"comment"},{"text":"2","kind":"number"}]}
```

```highlight
{"name":"function predicate labels and extension","language":"ges","source":"function double(_ x as :Number) be x + x\npredicate ready(value) be value has value\nlet x be :math.distance(x: 1, y: 2)","expect":[{"text":"double","kind":"function"},{"text":"ready","kind":"function"},{"text":":Number","kind":"type"},{"text":"1","kind":"number"},{"text":"2","kind":"number"}]}
```

```highlight
{"name":"unfinished strings in source-line stop at line boundary","language":"gesa","source":".source-line \"x\" 1 | emit Done('open\nReturnVoid\n.source-line \"x\" 2 | emit Done(\"open\r\nLoadInteger r1, #42\n","expect":[{"text":"'open","kind":"string"},{"text":"ReturnVoid","kind":"keyword"},{"text":"\"open","kind":"string"},{"text":"LoadInteger","kind":"keyword"},{"text":"#42","kind":"number"}]}
```

```highlight
{"name":"ges comments retain Unicode separators","language":"ges","source":"// a\u0085b\u2028c\u2029d\u000be\ff emit Hidden()\nemit Done()","expect":[{"text":"// a\u0085b\u2028c\u2029d\u000be\ff emit Hidden()","kind":"comment"},{"text":"emit","occurrence":1,"kind":"keyword"}]}
```

```highlight
{"name":"gesa comments retain Unicode separators","language":"gesa","source":"// a\u0085b\u2028c\u2029d\u000be\ff emit Hidden()\nReturnVoid","expect":[{"text":"// a\u0085b\u2028c\u2029d\u000be\ff emit Hidden()","kind":"comment"},{"text":"ReturnVoid","occurrence":0,"kind":"keyword"}]}
```

```highlight
{"name":"source-line double string retains Unicode separators","language":"gesa","source":".source-line \"bot.ges\" 1 | emit Done(\"a\u0085b\u2028c\u2029d\u000be\ff\")\r\nReturnVoid\n","expect":[{"text":"\"a\u0085b\u2028c\u2029d\u000be\ff\"","kind":"string"},{"text":"ReturnVoid","kind":"keyword"}]}
```

```highlight
{"name":"source-line single string retains Unicode separators","language":"gesa","source":".source-line \"bot.ges\" 1 | emit Done('a\u0085b\u2028c\u2029d\u000be\ff')\r\nReturnVoid\n","expect":[{"text":"'a\u0085b\u2028c\u2029d\u000be\ff'","kind":"string"},{"text":"ReturnVoid","kind":"keyword"}]}
```

```highlight
{"name":"multiline handler declaration","language":"ges","source":"module review.test\non\nMain(args) { emit Done(args) }","expect":[{"text":"on","kind":"keyword"},{"text":"Main","kind":"message"},{"text":"emit","kind":"keyword"}]}
```

```highlight
{"name":"standalone declaration keywords while editing","language":"ges","source":"module\non\rlet\r\nrecord\nfunction\npredicate\nconstant","expect":[{"text":"module","kind":"keyword"},{"text":"on","kind":"keyword"},{"text":"let","kind":"keyword"},{"text":"record","kind":"keyword"},{"text":"function","kind":"keyword"},{"text":"predicate","kind":"keyword"},{"text":"constant","kind":"keyword"}]}
```

```highlight
{"name":"postfix chains after parenthesized extensions","language":"ges","source":":board.top(zone: #discard).id\n:board.cards(zone: #draw)[:filter card where card.id > 1][:count]","expect":[{"text":"id","kind":"identifier"},{"text":"#discard","kind":"tag"},{"text":":filter","kind":"builtin"},{"text":":count","kind":"builtin"}]}
```

```highlight
{"name":"parameterless predicate shorthand","language":"ges","source":"if is drawable and is not blocked { emit Ready() }","expect":[{"text":"is","kind":"keyword"},{"text":"not","kind":"keyword"},{"text":"drawable","kind":"function"},{"text":"blocked","kind":"function"}]}
```

```highlight
{"name":"inline assembly registers and instructions","language":"ges","source":"let result be asm {\n    .register temp\n    LoadInteger temp, 7\n    Multiply result, temp, temp // preserve instructions\n}\nemit Done(value: result)","expect":[{"text":"asm","kind":"keyword"},{"text":".register","kind":"keyword"},{"text":"LoadInteger","kind":"builtin"},{"text":"Multiply","kind":"builtin"},{"text":"7","kind":"number"},{"text":"// preserve instructions","kind":"comment"},{"text":"emit","kind":"keyword"}]}
```

```highlight
{"name":"inclusive between comparisons","language":"ges","source":"if x is between 1 and 10 or x is not between 20 and 30 {}","expect":[{"text":"is","occurrence":0,"kind":"keyword"},{"text":"between","occurrence":0,"kind":"keyword"},{"text":"and","occurrence":0,"kind":"keyword"},{"text":"not","kind":"keyword"},{"text":"between","occurrence":1,"kind":"keyword"}]}
```

```highlight
{"name":"combined pipeline selectors","language":"ges","source":"[:cartesian a, b :filter x, y where x = y :select x, y => x][:foreach value => :ext.save(value)]","expect":[{"text":":cartesian","kind":"builtin"},{"text":":filter","kind":"builtin"},{"text":":select","kind":"builtin"},{"text":":foreach","kind":"builtin"}]}
```

```highlight
{"name":"condition-first guarded choice","language":"ges","source":"let rank be\n  when value = 14 then 'A',\n  when value = 13 then 'K'\n  otherwise value as :Text","expect":[{"text":"when","kind":"keyword"},{"text":"then","kind":"keyword"},{"text":"when","occurrence":1,"kind":"keyword"},{"text":"then","occurrence":1,"kind":"keyword"},{"text":"otherwise","kind":"keyword"}]}
```

```highlight
{"name":"type values and signature checks","language":"ges","source":"let t be type of x\nlet ok be x is Hit(target, _) and t = :Type(:Quantity(m))\nlet type be 1","expect":[{"text":"type","occurrence":0,"kind":"keyword"},{"text":"of","occurrence":0,"kind":"keyword"},{"text":"Hit","kind":"message"},{"text":"target","kind":"identifier"},{"text":":Type","kind":"type"},{"text":":Quantity","kind":"type"},{"text":"type","occurrence":1,"kind":"identifier"}]}
```

```highlight
{"name":"document type values","language":"gesd","source":"speed: :Type(:Quantity(m/s))\ndrone: :Type(@Drone(:View))\n","expect":[{"text":":Type","occurrence":0,"kind":"type"},{"text":":Quantity","kind":"type"},{"text":":Type","occurrence":1,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"handler sets","language":"ges","source":"let actions be :HandlerSet(SetLevel(level), Stop())","expect":[{"text":":HandlerSet","kind":"type"},{"text":"SetLevel","kind":"message"},{"text":"Stop","kind":"message"}]}
```

```highlight
{"name":"document bare names under a schema","language":"gesd","source":":Schema(:View)\nsource: @Generator(:Display)\nactions: GeneratorActions\nsend: SetLevel(level)\npath: fault.text\n","expect":[{"text":":View","kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"store bare names","language":"gesd","source":":Store(@View)\nmain: [source: @Generator, actions: GeneratorActions, send: SetLevel(level), path: fault.text]\n","expect":[],"diagnostics":[]}
```

```highlight
{"name":"document bare name without a schema","language":"gesd","source":"path: fault.text\n","expect":[],"diagnostics":[{"code":"document.unquotedText","text":"fault.text"}]}
```

```highlight
{"name":"document handler sets","language":"gesd","source":"actions: :HandlerSet(SetLevel(level), Stop())\n","expect":[{"text":":HandlerSet","kind":"type"},{"text":"SetLevel","kind":"message"},{"text":"level","kind":"identifier"},{"text":"Stop","kind":"message"}],"diagnostics":[]}
```

```highlight
{"name":"strict literal parsing","language":"ges","source":"let a be parse strict input\nlet b be parse input\nlet strict be 1","expect":[{"text":"parse","occurrence":0,"kind":"keyword"},{"text":"strict","occurrence":0,"kind":"keyword"},{"text":"input","occurrence":0,"kind":"identifier"},{"text":"parse","occurrence":1,"kind":"keyword"},{"text":"strict","occurrence":1,"kind":"identifier"}]}
```

```highlight
{"name":"syntax error diagnostic","language":"ges","source":"on Start() {\n  let x be\n}\nemit Done()","expect":[{"text":"let","kind":"keyword"},{"text":"emit","kind":"keyword"}],"diagnostics":[{"code":"parse.syntax","text":"}"},{"code":"parse.syntax","text":"emit"}]}
```

```highlight
{"name":"single-source rule diagnostics","language":"ges","source":"on Start(a, a) {\n  let total be 1\n  let total be 2\n}","expect":[{"text":"total","occurrence":1,"kind":"identifier"}],"diagnostics":[{"code":"validate.duplicateHandlerParameter","text":"a","occurrence":2},{"code":"validate.duplicateVariable","text":"let total be 2"}]}
```

```highlight
{"name":"unresolved variable diagnostics","language":"ges","source":"on Boot(bot) { publish Probe(value: x) }\non Start(items) { if let first be items; first > 1 { emit Found(value: first) }; emit Gone(value: first) }","expect":[{"text":"x","kind":"identifier"},{"text":"first","occurrence":3,"kind":"identifier"}],"diagnostics":[{"code":"validate.unresolvedVariable","text":"x"},{"code":"validate.unresolvedVariable","text":"first","occurrence":3}]}
```

```highlight
{"name":"bindings and later declarations resolve","language":"ges","source":"on Start(items) {\n  let best be items[:max s => s.level]\n  if let first be best; first > $limit { emit Found(value: double(first)) }\n  for item in items and copy in [item] emit Seen(value: copy)\n  emit Sum(total: items[:fold total be 0, entry => total + entry], picked: :List[:select n in 10 => n], ext: :navigation.intercept(n: unknownArgument))\n}\nfunction double(_ x) be x + x\nconstant $limit be 2","expect":[{"text":"double","kind":"function"}],"diagnostics":[{"code":"validate.unresolvedVariable","text":"unknownArgument"}]}
```

```highlight
{"name":"pattern values resolve like other expressions","language":"ges","source":"on Start(items, wanted) {\n  emit Has(found: items[:has [level: wanted]], gone: items[:has [level: lost]], pair: items[:take pair of none])\n}","expect":[{"text":"wanted","occurrence":1,"kind":"identifier"}],"diagnostics":[{"code":"validate.unresolvedVariable","text":"lost"},{"code":"validate.unresolvedVariable","text":"none"}]}
```

```highlight
{"name":"assembler names are not resolved","language":"gesa","source":".segment source \"bot.ges\"\non Start() { emit Done(value: missing) }\n.region-end \"source\"\n.segment code\nLoadInteger answer, 0\nAdd answer, answer, missing\n","expect":[{"text":"LoadInteger","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema source categories","language":"gess","source":"// note\nconstant $max be 135\nparameter width: :Quantity(m)\nschema :Bot as {\n  id: :Number integer between 0 and $max key\n  x: :Quantity(m) between 0m and width step 1cm\n  kind: :Tag(#a) | :Text\n}\nmessage Hit(_ damage: :Boolean)\n","expect":[{"text":"// note","kind":"comment"},{"text":"constant","kind":"keyword"},{"text":"$max","occurrence":0,"kind":"constant"},{"text":"135","kind":"number"},{"text":":Quantity","occurrence":0,"kind":"type"},{"text":"schema","kind":"keyword"},{"text":":Bot","kind":"type"},{"text":"between","occurrence":0,"kind":"keyword"},{"text":"key","kind":"keyword"},{"text":"1cm","kind":"number"},{"text":"#a","kind":"tag"},{"text":"Hit","kind":"message"}],"diagnostics":[]}
```

```highlight
{"name":"schema handle clauses","language":"gess","source":"handle @Unit of :Unit with id :Text max 64 versioned by hash(#ges)\nhandle @Repository with id :Text max 16\n  versioned by revision max 1000\nhandle @File attached to @Repository with part :Text max 256\nhandle @Stats of :Unit keyed by @Unit with part :Number integer between 0 and 9 versioned by hash(#sha1)\n","expect":[{"text":"handle","kind":"keyword"},{"text":"@Unit","kind":"type"},{"text":"of","kind":"keyword"},{"text":"versioned","occurrence":0,"kind":"keyword"},{"text":"by","occurrence":0,"kind":"keyword"},{"text":"hash","occurrence":0,"kind":"keyword"},{"text":"#ges","kind":"tag"},{"text":"@Repository","occurrence":0,"kind":"type"},{"text":"revision","kind":"keyword"},{"text":"1000","kind":"number"},{"text":"attached","kind":"keyword"},{"text":"to","occurrence":1,"kind":"keyword"},{"text":"part","occurrence":0,"kind":"keyword"},{"text":"keyed","kind":"keyword"},{"text":"@Unit","occurrence":1,"kind":"type"},{"text":"#sha1","kind":"tag"}],"diagnostics":[]}
```

```highlight
{"name":"schema recursive list","language":"gess","source":"schema :Bind as { units: :List(:Bind) max 4 depth 3 }\n","expect":[{"text":":List","kind":"type"},{"text":"max","kind":"keyword"},{"text":"depth","kind":"keyword"},{"text":"3","kind":"number"}],"diagnostics":[]}
```

```highlight
{"name":"schema hexadecimal numbers","language":"gess","source":"schema :Hex as {\n  id: :Number integer between -0x80 and 0x7f\n  color: :Number integer between 0 and 0xff_ff_ff default 0xFF\n  units: :List(:Hex) max 0x10 depth 0x3\n}\n","expect":[{"text":"-0x80","kind":"number"},{"text":"0x7f","kind":"number"},{"text":"0xff_ff_ff","kind":"number"},{"text":"0xFF","kind":"number"},{"text":"0x10","kind":"number"},{"text":"depth","kind":"keyword"},{"text":"0x3","kind":"number"}],"diagnostics":[]}
```

```highlight
{"name":"schema record default","language":"gess","source":"schema :C as { a: :Percentage default 1%, m: :Tag(#x, #y) default #x }\nschema :S as { c: :C default [a: 90%, m: #y] }\n","expect":[{"text":"default","occurrence":2,"kind":"keyword"},{"text":"90%","kind":"number"},{"text":"#y","occurrence":1,"kind":"tag"}],"diagnostics":[]}
```

```highlight
{"name":"schema text default","language":"gess","source":"schema :T as {\n  due: :Text max 5 default \"17:00\" // usual\n  note: :Text default 'it''s // no comment'\n  open: :Text default \"x\n}\n","expect":[{"text":"\"17:00\"","kind":"string"},{"text":"// usual","kind":"comment"},{"text":"'it''s // no comment'","kind":"string"},{"text":"\"x","kind":"string"}],"diagnostics":[{"code":"schema.syntax","text":"\"x"}]}
```

```highlight
{"name":"schema functions and names in backticks","language":"gess","source":"schema :S as {\n  length: :Number\n  half: :Number computed by sqrt `length` + round half up length2\n}\n","expect":[{"text":"sqrt","kind":"keyword"},{"text":"`length`","kind":"identifier"},{"text":"round","kind":"keyword"},{"text":"half","occurrence":1,"kind":"keyword"},{"text":"up","kind":"keyword"},{"text":"length2","kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema selectors with a condition","language":"gess","source":"schema :S as {\n  with :T all optional\n  steps: :List(:T) max 2\n  ready: :Boolean computed by steps[:all s where s.on] and steps[:any s where s.on]\n  count: :Number computed by steps[:count s where s.on]\n}\n","expect":[{"text":"all","occurrence":0,"kind":"keyword"},{"text":"all","occurrence":1,"kind":"identifier"},{"text":"where","occurrence":0,"kind":"keyword"},{"text":"any","kind":"identifier"},{"text":"count","occurrence":1,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema named type","language":"gess","source":"type :Speed as :Percentage | gear: :Tag(#low, #high)\nschema :S as { s: :Speed, type: :Number | label: :Text max 4 }\n","expect":[{"text":"type","occurrence":0,"kind":"keyword"},{"text":"type","occurrence":1,"kind":"identifier"},{"text":":Speed","occurrence":0,"kind":"type"},{"text":"as","occurrence":0,"kind":"keyword"},{"text":"gear","kind":"identifier"},{"text":"#low","kind":"tag"},{"text":":Speed","occurrence":1,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema dependent fields","language":"gess","source":"schema :V as {\n  source: :Type handle\n  set: :HandlerSet\n  send: :Handler in set\n  path: :Text max 8 path in source with roots state relative to other\n  initial: type at path\n  name: :Text argument of send\n  relative: :Boolean\n  args: :List(:A) max 2 covering send\n}\n","expect":[{"text":"handle","kind":"keyword"},{"text":":HandlerSet","kind":"type"},{"text":"in","occurrence":0,"kind":"keyword"},{"text":"path","occurrence":0,"kind":"identifier"},{"text":"path","occurrence":1,"kind":"keyword"},{"text":"in","occurrence":1,"kind":"keyword"},{"text":"roots","kind":"keyword"},{"text":"relative","occurrence":0,"kind":"keyword"},{"text":"to","kind":"keyword"},{"text":"other","kind":"identifier"},{"text":"type","kind":"keyword"},{"text":"at","occurrence":3,"kind":"keyword"},{"text":"path","occurrence":2,"kind":"identifier"},{"text":"name","kind":"identifier"},{"text":"argument","kind":"keyword"},{"text":"relative","occurrence":1,"kind":"identifier"},{"text":"covering","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema named type values","language":"gess","source":"type :Name as :Text max 8\nschema :V as {\n  named: :Type named\n  user: :Type of :Name\n}\nhandle @P with id :Name\n","expect":[{"text":"named","occurrence":0,"kind":"identifier"},{"text":"named","occurrence":1,"kind":"keyword"},{"text":":Type","occurrence":0,"kind":"type"},{"text":"of","kind":"keyword"},{"text":":Name","occurrence":1,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema enclosing paths and tag names","language":"gess","source":"schema :N as {\n  at: :Text path in source relative to enclosing path\n  set: :Tag max 8 name in state\n  enclosing: :Boolean\n}\n","expect":[{"text":"relative","kind":"keyword"},{"text":"to","kind":"keyword"},{"text":"enclosing","occurrence":0,"kind":"keyword"},{"text":"path","occurrence":1,"kind":"identifier"},{"text":":Tag","kind":"type"},{"text":"name","kind":"keyword"},{"text":"in","occurrence":1,"kind":"keyword"},{"text":"state","kind":"identifier"},{"text":"enclosing","occurrence":1,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name": "schema conditions of a name", "language": "gess", "source": "schema :N as {\n  kind: :Tag(#row, #slot)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  use: :Text name in names\n    or first\n    when kind (\n      #row // one\n    )\n  first: :Number\n  path: :Text path in source relative to enclosing first or first (#row: :N)\n}\n", "expect": [{"text": "or", "occurrence": 0, "kind": "keyword"}, {"text": "first", "occurrence": 0, "kind": "keyword"}, {"text": "when", "occurrence": 0, "kind": "keyword"}, {"text": "kind", "occurrence": 1, "kind": "identifier"}, {"text": "#slot", "occurrence": 1, "kind": "tag"}, {"text": "or", "occurrence": 1, "kind": "keyword"}, {"text": "first", "occurrence": 1, "kind": "keyword"}, {"text": "when", "occurrence": 1, "kind": "keyword"}, {"text": "// one", "occurrence": 0, "kind": "comment"}, {"text": "first", "occurrence": 2, "kind": "identifier"}, {"text": "first", "occurrence": 3, "kind": "identifier"}, {"text": "or", "occurrence": 2, "kind": "keyword"}, {"text": "first", "occurrence": 4, "kind": "identifier"}], "diagnostics": []}
```

```highlight
{"name": "schema names in another entry", "language": "gess", "source": "schema :N as {\n  slot: :Tag name in view.slots or first optional\n  children: :List(:N) max 4\n    covering view.slots by kind (#fill: slot) or first unless open when kind (#view)\n  unless: :Number\n  by: :Number\n  revision: :List(:N) max 4 covering view.slots by revision unless hash\n}\n", "expect": [{"text": "in", "occurrence": 0, "kind": "keyword"}, {"text": "view", "occurrence": 0, "kind": "identifier"}, {"text": "slots", "occurrence": 0, "kind": "identifier"}, {"text": "covering", "occurrence": 0, "kind": "keyword"}, {"text": "by", "occurrence": 0, "kind": "keyword"}, {"text": "#fill", "kind": "tag"}, {"text": "or", "occurrence": 1, "kind": "keyword"}, {"text": "first", "occurrence": 1, "kind": "keyword"}, {"text": "unless", "occurrence": 0, "kind": "keyword"}, {"text": "open", "kind": "identifier"}, {"text": "when", "kind": "keyword"}, {"text": "unless", "occurrence": 1, "kind": "identifier"}, {"text": "revision", "occurrence": 1, "kind": "identifier"}, {"text": "unless", "occurrence": 2, "kind": "keyword"}, {"text": "hash", "kind": "identifier"}], "diagnostics": []}
```

```highlight
{"name": "schema handles restricted by their entry", "language": "gess", "source": "schema :N as {\n  kind: :Tag(#list, #row)\n  in: @View\n  view: @View in :Page when kind (#list) optional\n  open: view: @View(:Head)~ in :Page | in: :Number\n}\n", "expect": [{"text": "in", "occurrence": 1, "kind": "identifier"}, {"text": "@View", "occurrence": 0, "kind": "type"}, {"text": "in", "occurrence": 2, "kind": "keyword"}, {"text": ":Page", "occurrence": 0, "kind": "type"}, {"text": "when", "kind": "keyword"}, {"text": "kind", "occurrence": 1, "kind": "identifier"}, {"text": "#list", "occurrence": 1, "kind": "tag"}, {"text": "@View(:Head)~", "kind": "type"}, {"text": "in", "occurrence": 4, "kind": "keyword"}, {"text": "in", "occurrence": 5, "kind": "identifier"}], "diagnostics": []}
```

```highlight
{"name":"schema named type without space","language":"gess","source":"type:Speed as :Percentage | :Boolean\n","expect":[{"text":"type","kind":"keyword"},{"text":":Speed","kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema block markers","language":"gess","source":"schema :N as {\n  kind: :Tag(#row, #text) block word\n  value: :Text max 8 optional block value\n  body: :List(:N) max 4 depth 3 optional block body\n  block: :Number\n  word: :Boolean default block\n}\n","expect":[{"text":"block","occurrence":0,"kind":"keyword"},{"text":"word","occurrence":0,"kind":"keyword"},{"text":"value","occurrence":0,"kind":"identifier"},{"text":"block","occurrence":1,"kind":"keyword"},{"text":"value","occurrence":1,"kind":"keyword"},{"text":"body","occurrence":0,"kind":"identifier"},{"text":"block","occurrence":2,"kind":"keyword"},{"text":"body","occurrence":1,"kind":"keyword"},{"text":"block","occurrence":3,"kind":"identifier"},{"text":"word","occurrence":1,"kind":"identifier"},{"text":"block","occurrence":4,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema clauses on their own lines","language":"gess","source":"schema :N as {\n  path: :Text\n    max 8 // a size\n    path in source\n    with roots state\n    relative to other\n    optional\n    block value\n  list: :List(:N)\n    depth 3\n    covering send\n    default []\n  n: :Number\n    integer\n    between 0 and 9\n    key\n  relative: :Number\n    computed by n\n  block: :Boolean\n}\n","expect":[{"text":"path","occurrence":0,"kind":"identifier"},{"text":"max","kind":"keyword"},{"text":"// a size","kind":"comment"},{"text":"path","occurrence":1,"kind":"keyword"},{"text":"in","occurrence":0,"kind":"keyword"},{"text":"with","kind":"keyword"},{"text":"roots","kind":"keyword"},{"text":"state","kind":"identifier"},{"text":"relative","occurrence":0,"kind":"keyword"},{"text":"to","kind":"keyword"},{"text":"optional","kind":"keyword"},{"text":"block","occurrence":0,"kind":"keyword"},{"text":"value","kind":"keyword"},{"text":"depth","kind":"keyword"},{"text":"covering","kind":"keyword"},{"text":"default","kind":"keyword"},{"text":"integer","kind":"keyword"},{"text":"between","kind":"keyword"},{"text":"key","kind":"keyword"},{"text":"relative","occurrence":1,"kind":"identifier"},{"text":"computed","kind":"keyword"},{"text":"by","kind":"keyword"},{"text":"block","occurrence":1,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema error in a clause on its own line","language":"gess","source":"schema :N as {\n  a: :Number\n    integer\n    between 0 or 9\n}\n","expect":[{"text":"integer","kind":"keyword"},{"text":"between","kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"or"}]}
```

```highlight
{"name": "document blocks under a schema", "language": "gesd", "source": ":Schema(:View)\nroot: column gap: #s, role: #main {\n  text title, wrap:\n  spacer\n  when addBefore {\n    icon 'x'\n  }\n  [kind: #text]\n}\n", "expect": [{"text": "column", "kind": "tag"}, {"text": "gap", "kind": "identifier"}, {"text": "role", "kind": "identifier"}, {"text": "{", "occurrence": 0, "kind": "symbol"}, {"text": "text", "occurrence": 0, "kind": "tag"}, {"text": "title", "kind": "plain"}, {"text": "wrap", "kind": "identifier"}, {"text": "spacer", "kind": "plain"}, {"text": "when", "kind": "tag"}, {"text": "addBefore", "kind": "plain"}, {"text": "{", "occurrence": 1, "kind": "symbol"}, {"text": "icon", "kind": "tag"}, {"text": "}", "occurrence": 0, "kind": "symbol"}, {"text": "kind", "kind": "identifier"}, {"text": "}", "occurrence": 1, "kind": "symbol"}], "diagnostics": []}
```

```highlight
{"name": "document block without a schema", "language": "gesd", "source": "root: column {\n  text title\n}\n", "expect": [{"text": "column", "kind": "plain"}, {"text": "{", "kind": "symbol"}, {"text": "}", "kind": "symbol"}], "diagnostics": [{"code": "document.unquotedText", "text": "column"}]}
```

```highlight
{"name": "store blocks", "language": "gesd", "source": ":Store(@View)\nmain: [root: row { text 'a', spacer }]\n", "expect": [{"text": "row", "kind": "tag"}, {"text": "{", "kind": "symbol"}, {"text": "text", "kind": "tag"}, {"text": "'a'", "kind": "string"}, {"text": "spacer", "kind": "plain"}, {"text": "}", "kind": "symbol"}], "diagnostics": []}
```

```highlight
{"name": "document block reading error", "language": "gesd", "source": ":Schema(:View)\nroot: row gap: #s extra\n", "expect": [{"text": "row", "kind": "tag"}, {"text": "gap", "kind": "identifier"}, {"text": "extra", "kind": "plain"}], "diagnostics": [{"code": "document.unexpectedToken", "text": "extra", "length": 1}]}
```

```highlight
{"name": "document block bodies end tokens", "language": "gesd", "source": ":Schema(:View)\nroot: row {text 5}\nother: row {@Hull:a}\n", "expect": [{"text": "text", "kind": "tag"}, {"text": "5", "kind": "number"}, {"text": "}", "occurrence": 0, "kind": "symbol"}, {"text": "@Hull", "kind": "type"}, {"text": "}", "occurrence": 1, "kind": "symbol"}], "diagnostics": []}
```

```highlight
{"name":"schema roles","language":"gess","source":"wire(world) model(view) schema :Arena as { size: :Number integer between 1 and 64 }\nwire messages Events as (Hit)\nmessage Hit()\n","expect":[{"text":"wire","occurrence":0,"kind":"keyword"},{"text":"model","kind":"keyword"},{"text":"schema","kind":"keyword"},{"text":"wire","occurrence":1,"kind":"keyword"},{"text":"messages","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema role on a constant","language":"gess","source":"wire constant $a be 1\n","expect":[{"text":"wire","kind":"keyword"}],"diagnostics":[{"code":"schema.invalidRole","text":"wire"}]}
```

```highlight
{"name":"schema shared constant","language":"gess","source":"shared constant $cap be 3\nshared schema :S as { n: :Number }\n","expect":[{"text":"shared","occurrence":0,"kind":"keyword"},{"text":"constant","kind":"keyword"},{"text":"$cap","kind":"constant"},{"text":"shared","occurrence":1,"kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"schema"}]}
```

```highlight
{"name":"schema network routes","language":"gess","source":"wire schema :World as { tick: :Boolean }\nwire messages Commands as (Move)\nmessage Move()\nnetwork :Game as {\n  client sends Commands reliable\n  server publishes :World latest at most every 50ms\n  server sends :World bulk\n}\n","expect":[{"text":"network","kind":"keyword"},{"text":":Game","kind":"type"},{"text":"client","kind":"keyword"},{"text":"sends","occurrence":0,"kind":"keyword"},{"text":"reliable","kind":"keyword"},{"text":"server","occurrence":0,"kind":"keyword"},{"text":"publishes","kind":"keyword"},{"text":":World","occurrence":1,"kind":"type"},{"text":"latest","kind":"keyword"},{"text":"at","kind":"keyword"},{"text":"most","kind":"keyword"},{"text":"every","kind":"keyword"},{"text":"50ms","kind":"number"},{"text":"bulk","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema owns with a projection and sending state","language":"gess","source":"schema :C as { state: :Boolean }\nprojection :P of :C as { state }\nhandle @U of :C with id :Text max 8 versioned by hash(#ges)\nwire schema :W as { u: @U(:P) }\nnetwork :G as {\n  server publishes :W latest\n  server owns @U as :P sending state\n}\n","expect":[{"text":"state","occurrence":0,"kind":"identifier"},{"text":"projection","kind":"keyword"},{"text":"state","occurrence":1,"kind":"identifier"},{"text":"owns","kind":"keyword"},{"text":":P","occurrence":2,"kind":"type"},{"text":"sending","kind":"keyword"},{"text":"state","occurrence":2,"kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema owns accepting changes","language":"gess","source":"schema :C as { state: :Boolean }\nhandle @U of :C with id :Text max 8 versioned by hash(#ges)\nwire schema :W as { u: @U }\nnetwork :G as {\n  server publishes :W latest\n  server owns @U sending state accepting changes from client\n}\n","expect":[{"text":"sending","kind":"keyword"},{"text":"accepting","kind":"keyword"},{"text":"changes","kind":"keyword"},{"text":"from","kind":"keyword"},{"text":"client","occurrence":0,"kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema party values and a visibility rule","language":"gess","source":"schema :C as { isPublic: :Boolean, party: :Boolean, visible: :Boolean, self: :Boolean }\nhandle @U of :C with id :Text max 8\nwire schema :W as { u: @U }\nnetwork :G as {\n  party viewer: @U\n  server publishes :W latest\n  server owns @U visible where isPublic or `party` or\n    self = party.viewer\n}\n","expect":[{"text":"party","occurrence":0,"kind":"identifier"},{"text":"visible","occurrence":0,"kind":"identifier"},{"text":"self","occurrence":0,"kind":"identifier"},{"text":"party","occurrence":1,"kind":"keyword"},{"text":"viewer","occurrence":0,"kind":"identifier"},{"text":"visible","occurrence":1,"kind":"keyword"},{"text":"where","kind":"keyword"},{"text":"`party`","kind":"identifier"},{"text":"self","occurrence":1,"kind":"keyword"},{"text":"party","occurrence":3,"kind":"keyword"},{"text":"viewer","occurrence":1,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema meta members of handles in a visibility rule","language":"gess","source":"schema :C as { open: :Boolean, peer: @S optional }\nhandle @G with id :Number integer between 0 and 9\nhandle @S of :C keyed by @G with part :Number integer between 0 and 9\nwire schema :W as { open: :Boolean }\nnetwork :N as {\n  party guild: @G\n  server publishes :W latest\n  server owns @S visible where self.@root = party.guild and self.@part < 5 or\n    peer has value and peer.@root.@id = 3\n}\n","expect":[{"text":"self","kind":"keyword"},{"text":"@root","occurrence":0,"kind":"builtin"},{"text":"@part","kind":"builtin"},{"text":"peer","occurrence":2,"kind":"identifier"},{"text":"@root","occurrence":1,"kind":"builtin"},{"text":"@id","kind":"builtin"},{"text":"@G","occurrence":2,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema owns block","language":"gess","source":"schema :C as { state: :Boolean, open: :Boolean }\nprojection :P of :C as { state }\nhandle @U of :C with id :Text max 8\nhandle @S of :C attached to @U\nwire schema :W as { u: @U(:P) }\nnetwork :G as {\n  server publishes :W latest\n  server owns @U {\n    as @U sending state accepting changes from client where open visible where open\n    as :P, attached @S visible where open\n  }\n  client subscribes @U(:P)\n}\n","expect":[{"text":"attached","occurrence":0,"kind":"keyword"},{"text":"as","occurrence":4,"kind":"keyword"},{"text":"@U","occurrence":4,"kind":"type"},{"text":"sending","kind":"keyword"},{"text":"accepting","kind":"keyword"},{"text":"changes","kind":"keyword"},{"text":"from","kind":"keyword"},{"text":"where","occurrence":0,"kind":"keyword"},{"text":"visible","occurrence":0,"kind":"keyword"},{"text":"open","occurrence":1,"kind":"identifier"},{"text":":P","occurrence":2,"kind":"type"},{"text":"attached","occurrence":1,"kind":"keyword"},{"text":"@S","occurrence":1,"kind":"type"},{"text":"open","occurrence":3,"kind":"identifier"},{"text":"subscribes","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema owns block without a view","language":"gess","source":"schema :C as { state: :Boolean, open: :Boolean }\nprojection :P of :C as { state }\nhandle @U of :C with id :Text max 8\nhandle @S of :C attached to @U\nwire schema :W as { u: @U(:P) }\nnetwork :G as {\n  server publishes :W latest\n  server owns @U {\n    attached @S visible where open\n  }\n  client subscribes @U(:P)\n}\n","expect":[{"text":"owns","kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"{","occurrence":4}]}
```

```highlight
{"name":"schema handle conflict policy","language":"gess","source":"schema :C as { keep: :Boolean, overwrite: :Boolean }\nhandle @U of :C with id :Text max 8 versioned by revision\n  conflicts keep max 8 without overwrite\nhandle @V with id :Text max 8 conflicts reject\n","expect":[{"text":"keep","occurrence":0,"kind":"identifier"},{"text":"overwrite","occurrence":0,"kind":"identifier"},{"text":"conflicts","occurrence":0,"kind":"keyword"},{"text":"keep","occurrence":1,"kind":"keyword"},{"text":"max","occurrence":1,"kind":"keyword"},{"text":"8","occurrence":2,"kind":"number"},{"text":"without","kind":"keyword"},{"text":"overwrite","occurrence":1,"kind":"keyword"},{"text":"reject","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema handle removal policy","language":"gess","source":"schema :C as { on: :Boolean, remove: :Boolean, keep: :Boolean }\nprojection :P of :C as { on, remove, keep }\nhandle @R of :C with id :Text max 8\nhandle @U of :C keyed by @R without overwrite\n  on remove cascade\nhandle @V of :C keyed by @R on remove restrict\nhandle @W of :C keyed by @R on remove keep\n","expect":[{"text":"on","occurrence":0,"kind":"identifier"},{"text":"remove","occurrence":0,"kind":"identifier"},{"text":"keep","occurrence":0,"kind":"identifier"},{"text":"on","occurrence":2,"kind":"identifier"},{"text":"remove","occurrence":1,"kind":"identifier"},{"text":"keep","occurrence":1,"kind":"identifier"},{"text":"on","occurrence":3,"kind":"keyword"},{"text":"remove","occurrence":2,"kind":"keyword"},{"text":"cascade","occurrence":0,"kind":"keyword"},{"text":"on","occurrence":4,"kind":"keyword"},{"text":"remove","occurrence":3,"kind":"keyword"},{"text":"restrict","occurrence":0,"kind":"keyword"},{"text":"on","occurrence":5,"kind":"keyword"},{"text":"remove","occurrence":4,"kind":"keyword"},{"text":"keep","occurrence":2,"kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema lease type","language":"gess","source":"schema :C as { leases: :Boolean, idle: :Boolean, grace: :Boolean }\nhandle @U of :C with id :Text max 8\nhandle @L of :C\n  leases @U // who edits\n  idle 900s\n  grace $g\nprojection :P of :C as { leases, idle, grace }\n","expect":[{"text":"leases","occurrence":0,"kind":"identifier"},{"text":"idle","occurrence":0,"kind":"identifier"},{"text":"grace","occurrence":0,"kind":"identifier"},{"text":"leases","occurrence":1,"kind":"keyword"},{"text":"@U","occurrence":1,"kind":"type"},{"text":"idle","occurrence":1,"kind":"keyword"},{"text":"900s","occurrence":0,"kind":"number"},{"text":"grace","occurrence":1,"kind":"keyword"},{"text":"$g","occurrence":0,"kind":"constant"},{"text":"leases","occurrence":2,"kind":"identifier"},{"text":"idle","occurrence":2,"kind":"identifier"},{"text":"grace","occurrence":2,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema failures","language":"gess","source":"schema :S as {\n  a: :Number | :Nothing | :Failure(#noPath, #blocked) with :Why optional\n  failure: :Text max 8 | :Failure // any\n}\n","expect":[{"text":":Failure","occurrence":0,"kind":"type"},{"text":"#noPath","occurrence":0,"kind":"tag"},{"text":"with","occurrence":0,"kind":"keyword"},{"text":":Why","occurrence":0,"kind":"type"},{"text":"failure","occurrence":0,"kind":"identifier"},{"text":":Failure","occurrence":1,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"document failure","language":"gesd","source":":Schema(:S)\na: :Failure(#blocked, [cell: 3])\n","expect":[{"text":":Failure","occurrence":0,"kind":"type"},{"text":"#blocked","occurrence":0,"kind":"tag"}],"diagnostics":[]}
```

```highlight
{"name":"schema untrimmed Text","language":"gess","source":"schema :S as {\n  a: :Text max 8 untrimmed\n  b: :Text max 8\n    untrimmed // keeps its edges\n  untrimmed: :Boolean\n  trim: :Text max 8 // trim\n}\n","expect":[{"text":"untrimmed","occurrence":0,"kind":"keyword"},{"text":"untrimmed","occurrence":1,"kind":"keyword"},{"text":"untrimmed","occurrence":2,"kind":"identifier"},{"text":"trim","occurrence":3,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema Duration forms","language":"gess","source":"schema :S as {\n  a: :Duration exact between 'PT0S' and 'PT1H'\n  b: :Duration calendar\n  exact: :Date default '2026-12-16'\n}\n","expect":[{"text":"exact","occurrence":0,"kind":"keyword"},{"text":"calendar","occurrence":0,"kind":"keyword"},{"text":"exact","occurrence":1,"kind":"identifier"},{"text":":Date","occurrence":0,"kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema network trims the client","language":"gess","source":"wire message M(trim: :Text max 8, text: :Text max 8, from: :Text max 8)\nnetwork :G as {\n  trim text from client\n  client sends M reliable\n}\n","expect":[{"text":"trim","occurrence":0,"kind":"identifier"},{"text":"text","occurrence":0,"kind":"identifier"},{"text":"from","occurrence":0,"kind":"identifier"},{"text":"trim","occurrence":1,"kind":"keyword"},{"text":"text","occurrence":1,"kind":"keyword"},{"text":"from","occurrence":1,"kind":"keyword"},{"text":"client","occurrence":0,"kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"schema network trims the server","language":"gess","source":"network :G as {\n  trim text from server\n}\n","expect":[{"text":"trim","occurrence":0,"kind":"keyword"},{"text":"text","occurrence":0,"kind":"keyword"},{"text":"from","occurrence":0,"kind":"keyword"},{"text":"server","occurrence":0,"kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"server"}]}
```

```highlight
{"name":"schema lease type without idle time","language":"gess","source":"handle @L of :C leases @U grace 60s\n","expect":[{"text":"leases","occurrence":0,"kind":"keyword"},{"text":"grace","occurrence":0,"kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"grace"}]}
```

```highlight
{"name":"schema network without routes","language":"gess","source":"network :Game as {\n}\n","expect":[{"text":"network","kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"}"}]}
```

```highlight
{"name":"schema source every syntax error","language":"gess","source":"module Game\nschema :A as {\n  title\r\n  count: :Number integer betwen 0 and 5\n}\nmessage Hit(unit: @Unit amount: 😀)\nwire handle @Unit with id :Text max 8","expect":[{"text":"count","kind":"identifier"}],"diagnostics":[{"code":"schema.syntax","text":"Game"},{"code":"schema.syntax","text":"title","after":true,"length":0},{"code":"schema.syntax","text":"betwen"},{"code":"schema.syntax","text":"amount"},{"code":"schema.syntax","text":"😀"},{"code":"schema.invalidHandle","text":"wire"}]}
```

```highlight
{"name":"schema source first syntax error","language":"gess","source":"schema :A as { a }\n","expect":[{"text":"schema","kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"}"}]}
```

```highlight
{"name":"schema error at the end of the text","language":"gess","source":"schema :A as {\n  a: :Number\n","expect":[{"text":":Number","kind":"type"}],"diagnostics":[{"code":"schema.syntax","text":":Number\n","after":true,"length":0}]}
```

```highlight
{"name":"schema error on a scalar outside the BMP","language":"gess","source":"schema :A as { \ud83d\ude00 }\n","expect":[{"text":"schema","kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"\ud83d\ude00"}]}
```

```highlight
{"name":"inline assembly operands are not resolved","language":"ges","source":"on Start(input) {\n  asm {\n    .register temp, list\n    LoadInteger temp, input\n    Call temp, scale(value: temp, by: list[1])\n    CreateList list, [temp, temp]\n    emit Done(value: temp, first: list[1], total: list[:fold acc be 0, item => acc + temp])\n  }\n}","expect":[{"text":"asm","kind":"keyword"}],"diagnostics":[]}
```

```highlight
{"name":"unterminated string runs to the end","language":"ges","source":"on Start() { emit Done('open\nemit Next() }","expect":[{"text":"'open\nemit Next() }","kind":"string"}],"diagnostics":[{"code":"parse.syntax","text":"'open\nemit Next() }"},{"code":"parse.syntax","text":"}","after":true,"length":0}]}
```

```highlight
{"name":"declared names calls and records","language":"ges","source":"module game.rules\nrecord :Card as {\n  _ rank: :Number,\n  twice: :Number computed by rank * 2\n}\nfunction double(_ x) be x + x\non Start() { emit Done(value: double(2), card: :Card(1).twice, tag: #s) }","expect":[{"text":"game.rules","kind":"module"},{"text":":Card","kind":"type"},{"text":"_","kind":"symbol"},{"text":"rank","kind":"identifier"},{"text":"computed","kind":"keyword"},{"text":"double","kind":"function"},{"text":"Start","kind":"message"},{"text":"double","occurrence":1,"kind":"function"},{"text":":Card","occurrence":1,"kind":"type"},{"text":"twice","occurrence":1,"kind":"identifier"},{"text":"value","kind":"identifier"},{"text":"#s","kind":"tag"}]}
```

```highlight
{"name":"contextual keywords and intrinsics","language":"ges","source":"let a be values[:take first 2]\nlet b be values[:sort ascending]\nlet c be angle between(v, w)\nlet d be x is less than 3\nfor i from 1 to 9 step 2 {}","expect":[{"text":":take","kind":"builtin"},{"text":"first","kind":"keyword"},{"text":"ascending","kind":"keyword"},{"text":"angle","kind":"builtin"},{"text":"between","kind":"builtin"},{"text":"less","kind":"keyword"},{"text":"than","kind":"keyword"},{"text":"from","kind":"keyword"},{"text":"step","kind":"keyword"}]}
```

```highlight
{"name":"dice units and math constants","language":"ges","source":"let r be roll dice 2d6\nlet s be 2x + pi\nlet q be speed as :Quantity(m/s)","expect":[{"text":"roll","kind":"keyword"},{"text":"2d6","kind":"number"},{"text":"x","occurrence":0,"kind":"identifier"},{"text":"pi","kind":"number"},{"text":":Quantity","kind":"type"},{"text":"m/s","kind":"builtin"},{"text":"(","occurrence":0,"kind":"symbol"}]}
```

```highlight
{"name":"brackets braces and argument labels","language":"ges","source":"let m be [a: 1, b: 2]\non Start() { emit Done(to: 1, nothing: [1, 2], abs: m) }","expect":[{"text":"[","kind":"symbol"},{"text":"a","occurrence":0,"kind":"identifier"},{"text":"{","kind":"symbol"},{"text":"}","kind":"symbol"},{"text":"to","kind":"identifier"},{"text":"nothing","kind":"identifier"},{"text":"abs","kind":"identifier"}]}
```

```highlight
{"name":"extension names","language":"ges","source":"let d be :math.distance(x: 1, y: 2)","expect":[{"text":":math.distance","kind":"builtin"},{"text":"x","kind":"identifier"}]}
```

```highlight
{"name":"nested extension names","language":"ges","source":"on Probe(z) {\nlet d be :navigation.core.distance(x: 1).length\nlet seen be d is :sensor.radar.visible\nlet f be [:myNav.`if`.f 1, d[:count.words(d) :count]]\nlet g be asm {\n  CallExternal g, :ui.text.f(d)\n}\n}","expect":[{"text":":navigation.core.distance","kind":"builtin"},{"text":".","occurrence":2,"kind":"symbol"},{"text":"length","kind":"identifier"},{"text":":sensor.radar.visible","kind":"builtin"},{"text":":myNav.`if`.f","kind":"builtin"},{"text":":count.words","kind":"builtin"},{"text":":count","occurrence":1,"kind":"builtin"},{"text":":ui.text.f","kind":"builtin"}],"diagnostics":[]}
```

```highlight
{"name":"names in backticks and keyword-like field names","language":"ges","source":"record :Shape as { length: :Number, `if`: :Number, half: :Number computed by `length` / 2 }\nlet s be :Shape(length: 2, `if`: 1)\nlet t be s.length + s.`if` + pi","expect":[{"text":"length","occurrence":0,"kind":"identifier"},{"text":"`if`","occurrence":0,"kind":"identifier"},{"text":"`length`","kind":"identifier"},{"text":"length","occurrence":2,"kind":"identifier"},{"text":"length","occurrence":3,"kind":"identifier"},{"text":"`if`","occurrence":2,"kind":"identifier"},{"text":"pi","kind":"number"}]}
```

```highlight
{"name":"invalid names in backticks","language":"ges","source":"on Start() { let a be `` }\non Stop() { let b be `Fire` }\non Go() { let c be `open }","expect":[{"text":"let","occurrence":2,"kind":"keyword"},{"text":"`Fire`","kind":"plain"}],"diagnostics":[{"code":"parse.syntax","text":"``"},{"code":"parse.syntax","text":"`Fire`"},{"code":"parse.syntax","text":"`","occurrence":4}]}
```

```highlight
{"name":"assembler labels registers and units","language":"gesa","source":".segment code\nStart:              // handler Start()\n    @0000  LoadInteger r5, #6, unit:newton\n           Multiply r1, r0(value), r0(value) mode=Numeric\n           Jump L_0\nL_0:       ReturnVoid\n","expect":[{"text":"code","kind":"tag"},{"text":"Start","kind":"label"},{"text":"// handler Start()","kind":"comment"},{"text":"@0000","kind":"comment"},{"text":"LoadInteger","kind":"keyword"},{"text":"r5","kind":"register"},{"text":"#6","kind":"number"},{"text":"unit","kind":"keyword"},{"text":":newton","kind":"tag"},{"text":"r0","kind":"register"},{"text":"value","kind":"label"},{"text":"mode","kind":"identifier"},{"text":"Numeric","kind":"type"},{"text":"L_0","kind":"label"},{"text":"L_0","occurrence":1,"kind":"label"}]}
```

```highlight
{"name":"assembler text with line breaks and regions","language":"gesa","source":".region \"Text\"\n.segment text\nT_note:             .text \"first\nNULL: second\"\nT_x:                .text \"x\"\n.region-end \"Text\"\n","expect":[{"text":".region \"Text\"","kind":"comment"},{"text":".text","kind":"keyword"},{"text":"\"first\nNULL: second\"","kind":"string"},{"text":"T_x","kind":"label"},{"text":".region-end \"Text\"","kind":"comment"}]}
```

```highlight
{"name": "document header keys and scalars", "language": "gesd", "source": ":Schema(:DriveUnit)\n// Engine and gearbox\nid: 'drive.tracked.basic'\nkind: #drive\ntier: 1\nmaxSpeed: 10m/s\nefficiency: 90%\nready: true\n", "expect": [{"text": ":Schema", "kind": "keyword"}, {"text": ":DriveUnit", "kind": "type"}, {"text": "// Engine and gearbox", "kind": "comment"}, {"text": "id", "kind": "identifier"}, {"text": ":", "kind": "symbol", "occurrence": 2}, {"text": "'drive.tracked.basic'", "kind": "string"}, {"text": "#drive", "kind": "tag"}, {"text": "1", "kind": "number"}, {"text": "10m/s", "kind": "number"}, {"text": "90%", "kind": "number"}, {"text": "true", "kind": "keyword"}], "diagnostics": []}
```

```highlight
{"name": "document series kinds and message forms", "language": "gesd", "source": "a: :Series(fibonacci)\nb: :Series(offset: 2, kind: factorial)\nc: :Message(Done())\n", "expect": [{"text": "fibonacci", "kind": "builtin"}, {"text": "offset", "kind": "identifier"}, {"text": "kind", "kind": "identifier"}, {"text": "factorial", "kind": "builtin"}, {"text": "Done", "kind": "message"}], "diagnostics": []}
```

```highlight
{"name": "document containers and forms", "language": "gesd", "source": "cost: [buildCost: 80, 'weight': 550kg]\nmount: :Vector(x: 0m, y: -0.8m)\nrolls: :Dice[6, 3]\nrange: :Range(from: 1, to: 5)\nseries: :Series(fibonacci)\n", "expect": [{"text": "[", "kind": "symbol"}, {"text": "buildCost", "kind": "identifier"}, {"text": "'weight'", "kind": "string"}, {"text": "550kg", "kind": "number"}, {"text": ":Vector", "kind": "type"}, {"text": "x", "kind": "identifier", "occurrence": 0}, {"text": "-0.8m", "kind": "number"}, {"text": ":Dice", "kind": "type"}, {"text": "6", "kind": "number"}, {"text": "from", "kind": "identifier"}, {"text": "fibonacci", "kind": "builtin"}], "diagnostics": []}
```

```highlight
{"name": "document messages and handlers", "language": "gesd", "source": "done: :Message(Done(v: 1) with #a)\non: :Handler(Done(v, _))\n", "expect": [{"text": ":Message", "kind": "type"}, {"text": "Done", "kind": "message"}, {"text": "v", "kind": "identifier"}, {"text": "with", "kind": "keyword"}, {"text": "#a", "kind": "tag"}, {"text": ":Handler", "kind": "type"}, {"text": "Done", "kind": "message", "occurrence": 1}, {"text": "v", "kind": "identifier", "occurrence": 1}, {"text": "_", "kind": "identifier"}], "diagnostics": []}
```

```highlight
{"name": "document unquoted text", "language": "gesd", "source": "name: Basic Track Drive\n", "expect": [{"text": "name", "kind": "identifier"}, {"text": "Basic", "kind": "plain"}], "diagnostics": [{"code": "document.unquotedText", "text": "Basic"}]}
```

```highlight
{"name": "document unknown unit and comment end", "language": "gesd", "source": "cooling: 2   // per second\nspeed: 12furlongs// note\n", "expect": [{"text": "// per second", "kind": "comment"}, {"text": "12furlongs", "kind": "number"}, {"text": "// note", "kind": "comment"}], "diagnostics": [{"code": "document.unknownUnit", "text": "12furlongs"}]}
```

```highlight
{"name": "document unclosed bracket and duplicate key", "language": "gesd", "source": "a: 1\na: [1,\n  2\n", "expect": [{"text": "a", "kind": "identifier", "occurrence": 1}], "diagnostics": [{"code": "document.duplicateKey", "text": "a", "occurrence": 1}]}
```

```highlight
{"name": "document unclosed list", "language": "gesd", "source": "items: [1, 2\n", "expect": [{"text": "[", "kind": "symbol"}], "diagnostics": [{"code": "document.unclosedBracket", "text": "["}]}
```

```highlight
{"name": "document missing colon at a line break", "language": "gesd", "source": "tier 1\n", "expect": [{"text": "tier", "kind": "plain"}], "diagnostics": [{"code": "document.missingColon", "text": "tier ", "after": true, "length": 1}]}
```

```highlight
{"name": "document unknown type and misplaced header", "language": "gesd", "source": "hit: :Hit(5)\n", "expect": [{"text": ":Hit", "kind": "type"}], "diagnostics": [{"code": "document.unknownType", "text": ":Hit"}]}
```

```highlight
{"name": "document NaN constructs no value", "language": "gesd", "source": "ratio: NaN\n", "expect": [{"text": "NaN", "kind": "number"}], "diagnostics": [{"code": "document.invalidLiteral", "text": "NaN"}]}
```

```highlight
{"name": "document unclosed text runs to the end", "language": "gesd", "source": "\ufeffname: 'open\nnext: 1\n", "expect": [{"text": "'open\nnext: 1\n", "kind": "string"}], "diagnostics": [{"code": "document.unclosedText", "text": "'"}]}
```

```highlight
{"name": "document handles", "language": "gesd", "source": "target: @Drone:7~120\nhome: @Base:'north'~#live/hangar\nseen: [@Drone:7: true]\n", "expect": [{"text": "@Drone", "kind": "type"}, {"text": ":", "kind": "symbol", "occurrence": 1}, {"text": "7", "kind": "number"}, {"text": "~", "kind": "symbol"}, {"text": "120", "kind": "number"}, {"text": "@Base", "kind": "type"}, {"text": "'north'", "kind": "string"}, {"text": "#live", "kind": "tag"}, {"text": "/", "kind": "symbol"}, {"text": "hangar", "kind": "plain"}, {"text": "@Drone", "kind": "type", "occurrence": 1}, {"text": "true", "kind": "keyword"}], "diagnostics": []}
```

```highlight
{"name": "document handle key with a version", "language": "gesd", "source": "seen: [@Drone:7~3: true]\n", "expect": [{"text": "@Drone", "kind": "type"}, {"text": "3", "kind": "number"}], "diagnostics": [{"code": "document.invalidHandle", "text": "@Drone:7~3"}]}
```

```highlight
{"name":"imports","language":"ges","source":"module ai.drone\nimport engine.damage // here\nimport :Size, @Target, :math.core from engine.length\nimport :Unit_State,\n  :Boat\nimport inbound Hit partial leading (drone, from) from engine; import outbound Order\non Start { emit Order }\n","expect":[{"text":"import","kind":"keyword"},{"text":"import","kind":"keyword","occurrence":1},{"text":"import","kind":"keyword","occurrence":2},{"text":"import","kind":"keyword","occurrence":3},{"text":"import","kind":"keyword","occurrence":4},{"text":"from","kind":"keyword"},{"text":"inbound","kind":"keyword"},{"text":"partial","kind":"keyword"},{"text":"leading","kind":"keyword"},{"text":"from","kind":"keyword","occurrence":2},{"text":"outbound","kind":"keyword"},{"text":"ai.drone","kind":"module"},{"text":"engine.damage","kind":"module"},{"text":"engine.length","kind":"module"},{"text":"engine","kind":"module","occurrence":2},{"text":":Size","kind":"type"},{"text":"@Target","kind":"type"},{"text":":Unit_State","kind":"type"},{"text":":Boat","kind":"type"},{"text":":math.core","kind":"builtin"},{"text":"Hit","kind":"message"},{"text":"Order","kind":"message"},{"text":"drone","kind":"identifier","occurrence":1},{"text":"from","kind":"identifier","occurrence":1},{"text":"// here","kind":"comment"}],"diagnostics":[]}
```

```highlight
{"name":"import words as names","language":"ges","source":"import inbound.core\nimport from.partial\nimport :X from leading.outbound\non Inbound(partial, leading) { let import be partial; emit Out(import: import, outbound: leading) }\n","expect":[{"text":"import","kind":"keyword"},{"text":"import","kind":"keyword","occurrence":1},{"text":"import","kind":"keyword","occurrence":2},{"text":"from","kind":"keyword","occurrence":1},{"text":"let","kind":"keyword"},{"text":"inbound.core","kind":"module"},{"text":"from.partial","kind":"module"},{"text":"leading.outbound","kind":"module"},{"text":"import","kind":"identifier","occurrence":3},{"text":"import","kind":"identifier","occurrence":4},{"text":"import","kind":"identifier","occurrence":5},{"text":"partial","kind":"identifier","occurrence":1},{"text":"leading","kind":"identifier","occurrence":1},{"text":"outbound","kind":"identifier","occurrence":1}],"diagnostics":[]}
```

```highlight
{"name":"import by name","language":"ges","source":"import outbound Log, Hit by name from by.name\nimport by.name\non Hit(by, name) { emit Out(by: name) }\n","expect":[{"text":"by","kind":"keyword","occurrence":0},{"text":"name","kind":"keyword","occurrence":0},{"text":"from","kind":"keyword"},{"text":"by","kind":"module","occurrence":1},{"text":"name","kind":"module","occurrence":1},{"text":"by.name","kind":"module","occurrence":1},{"text":"by","kind":"identifier","occurrence":3},{"text":"name","kind":"identifier","occurrence":3},{"text":"name","kind":"identifier","occurrence":4}],"diagnostics":[]}
```

```highlight
{"name":"import with an error keeps the next one","language":"ges","source":"import :Size from\nimport @Target\non Start { emit Done }\n","expect":[{"text":"import","kind":"keyword"},{"text":"import","kind":"keyword","occurrence":1},{"text":"on","kind":"keyword"},{"text":":Size","kind":"type"},{"text":"@Target","kind":"type"},{"text":"Start","kind":"message"},{"text":"Done","kind":"message"}],"diagnostics":[{"code":"parse.syntax","text":"\n"}]}
```

```highlight
{"name":"late import","language":"ges","source":"on Start { emit Done }\nimport :Size\non Stop { emit Done }\n","expect":[{"text":":Size","kind":"type"},{"text":"on","kind":"keyword"},{"text":"on","kind":"keyword","occurrence":2},{"text":"Start","kind":"message"},{"text":"Stop","kind":"message"}],"diagnostics":[{"code":"parse.syntax","text":"import"}]}
```

```highlight
{"name": "store file", "language": "gesd", "source": ":Store(@Unit)\nimport 'extra'\nscout-1: [name: 'Scout', hull: @Hull:light~, escort: @drone.brakk~]\nmodule drone.heavy {\n  Brakk: import 'brakk.gesd'\n}\nimport: [name: 'I']\n", "expect": [{"text": ":Store", "kind": "keyword"}, {"text": "@Unit", "kind": "type"}, {"text": "import", "kind": "keyword"}, {"text": "'extra'", "kind": "string"}, {"text": "scout-1", "kind": "identifier"}, {"text": "@Hull", "kind": "type"}, {"text": "light", "kind": "plain"}, {"text": "~", "kind": "symbol"}, {"text": "@", "kind": "symbol", "occurrence": 2}, {"text": "drone", "kind": "identifier"}, {"text": ".", "kind": "symbol"}, {"text": "brakk", "kind": "identifier"}, {"text": "~", "kind": "symbol", "occurrence": 1}, {"text": "module", "kind": "keyword"}, {"text": "drone", "kind": "identifier", "occurrence": 1}, {"text": ".", "kind": "symbol", "occurrence": 1}, {"text": "heavy", "kind": "identifier"}, {"text": "{", "kind": "symbol"}, {"text": "Brakk", "kind": "identifier"}, {"text": "import", "kind": "keyword", "occurrence": 1}, {"text": "}", "kind": "symbol"}, {"text": "import", "kind": "identifier", "occurrence": 2}], "diagnostics": []}
```

```highlight
{"name": "store file reading error", "language": "gesd", "source": ":Store(@Unit)\nmodule a {\n  import 'x.gesd'\n}\n", "expect": [{"text": "module", "kind": "keyword"}, {"text": "import", "kind": "keyword"}], "diagnostics": [{"code": "document.unexpectedToken", "text": "import"}]}
```

```highlight
{"name": "store file with sections", "language": "gesd", "source": ":Store(@Hull, @Unit)\n@Hull {\n  light: [armor: 20]\n}\n@Unit {\n  import 'units.gesd'\n  scout: [hull: @Hull:light~]\n}\n", "expect": [{"text": ":Store", "kind": "keyword"}, {"text": "@Hull", "kind": "type"}, {"text": "@Unit", "kind": "type"}, {"text": "@Hull", "kind": "type", "occurrence": 1}, {"text": "{", "kind": "symbol"}, {"text": "light", "kind": "identifier"}, {"text": "}", "kind": "symbol"}, {"text": "@Unit", "kind": "type", "occurrence": 1}, {"text": "import", "kind": "keyword"}, {"text": "'units.gesd'", "kind": "string"}, {"text": "scout", "kind": "identifier"}, {"text": "@Hull", "kind": "type", "occurrence": 2}], "diagnostics": []}
```

```highlight
{"name": "state document with references", "language": "gesd", "source": ":Schema(:Composition)\nname: 'Brakk', escort: @gnabblo, hull: @Hull:light~\n", "expect": [{"text": ":Schema", "kind": "keyword"}, {"text": "@", "kind": "symbol"}, {"text": "gnabblo", "kind": "identifier"}, {"text": "@Hull", "kind": "type"}, {"text": "~", "kind": "symbol"}], "diagnostics": []}
```

```highlight
{"name":"underscore names","language":"ges","source":"record :Unit_Weapon as {\n  a: :Number\n}\non Unit_Fire(x) {\n  emit Unit_Fire(x: x is :Unit_Weapon)\n}\n","expect":[{"text":":Unit_Weapon","occurrence":0,"kind":"type"},{"text":":Unit_Weapon","occurrence":1,"kind":"type"},{"text":"Unit_Fire","occurrence":0,"kind":"message"},{"text":"Unit_Fire","occurrence":1,"kind":"message"}]}
```

```highlight
{"name":"schema underscore names","language":"gess","source":"schema :Unit_Weapon as { a: :Boolean }\nmessage Unit_Fire()\n","expect":[{"text":":Unit_Weapon","kind":"type"},{"text":"Unit_Fire","kind":"message"}],"diagnostics":[]}
```

```highlight
{"name":"schema names with a doubled underscore","language":"gess","source":"schema :Unit__Weapon as { a: :Boolean }\n","expect":[{"text":":Unit","kind":"type"}],"diagnostics":[{"code":"schema.syntax","text":"_"}]}
```

```highlight
{"name":"schema module","language":"gess","source":"﻿// The engine.\n\n  module\tengine.damage2 // here\nschema :A as { module: :Boolean, engine: :Tag }\nprojection :B of :A as { module }\n","expect":[{"text":"module","kind":"keyword","occurrence":0},{"text":"engine.damage2","kind":"module"},{"text":"// here","kind":"comment"},{"text":"module","kind":"identifier","occurrence":1},{"text":"engine","kind":"identifier","occurrence":2},{"text":"module","kind":"identifier","occurrence":2}],"diagnostics":[]}
```

```highlight
{"name":"schema module only before a name","language":"gess","source":"module\nengine\n","expect":[{"text":"module","kind":"identifier"},{"text":"engine","kind":"identifier"}],"diagnostics":[{"code":"schema.syntax","text":"\n","length":0}]}
```

```highlight
{"name":"schema module late","language":"gess","source":"message Hit()\nmodule engine.damage\n","expect":[{"text":"module","kind":"identifier"},{"text":"engine","kind":"identifier"},{"text":"damage","kind":"identifier"}],"diagnostics":[{"code":"schema.syntax","text":"module"}]}
```

```highlight
{"name":"schema module with an invalid name","language":"gess","source":"module engine.Damage\n","expect":[{"text":"module","kind":"keyword"},{"text":"engine","kind":"module"},{"text":"Damage","kind":"message"}],"diagnostics":[{"code":"schema.syntax","text":"Damage"}]}
```

```highlight
{"name":"schema module behind a name","language":"gess","source":"modules engine\n","expect":[{"text":"modules","kind":"identifier"},{"text":"engine","kind":"identifier"}],"diagnostics":[{"code":"schema.syntax","text":"modules"}]}
```

```highlight
{"name":"schema extension blocks","language":"gess","source":"extension :chart.sea {\n  function find(_ at: :Point(m), key: near: :Text | far: :Number integer) -> :List(:Boat) optional\n  predicate max(function: @Dock) // near\n}\nschema :Boat as { id: :Text max 8 key }\n","expect":[{"text":"extension","kind":"keyword"},{"text":":chart.sea","kind":"builtin"},{"text":"function","kind":"keyword","occurrence":0},{"text":"find","kind":"function"},{"text":"at","kind":"identifier"},{"text":"key","kind":"identifier","occurrence":0},{"text":"near","kind":"identifier","occurrence":0},{"text":"far","kind":"identifier"},{"text":"integer","kind":"keyword"},{"text":"optional","kind":"keyword"},{"text":"predicate","kind":"keyword"},{"text":"max","kind":"function","occurrence":0},{"text":"function","kind":"identifier","occurrence":1},{"text":"@Dock","kind":"type"},{"text":"max","kind":"keyword","occurrence":1},{"text":"key","kind":"keyword","occurrence":1}],"diagnostics":[]}
```

```highlight
{"name":"schema extension words as names","language":"gess","source":"schema :A as { extension: :Text, function: :Text, predicate: :Tag }\nmessage B(extension: near: :Text | far: :Tag, function: :Boolean)\n","expect":[{"text":"extension","kind":"identifier","occurrence":0},{"text":"function","kind":"identifier","occurrence":0},{"text":"predicate","kind":"identifier"},{"text":"extension","kind":"identifier","occurrence":1},{"text":"near","kind":"identifier"},{"text":"function","kind":"identifier","occurrence":1}],"diagnostics":[]}
```

```highlight
{"name":"schema extension limits","language":"gess","source":"extension :area { function find() -> :Text max 8 }\n","expect":[{"text":":area","kind":"builtin"},{"text":"find","kind":"function"}],"diagnostics":[{"code":"schema.invalidExtension","text":"max"}]}
```

```highlight
{"name":"schema external types","language":"gess","source":"external :Arc_Line as {\n  start: :Point(unit) // a corner\n  max: :Quantity( unit ) | :Number integer\n  constructor (max, step: near: :Point | :Point(m) optional, key)\n}\nextension :arcs { function longest(unit: :Vector(unit)) -> :Arc_Line }\nexternal :Ship as {}\n","expect":[{"text":"external","occurrence":0,"kind":"keyword"},{"text":":Arc_Line","occurrence":0,"kind":"type"},{"text":"start","kind":"identifier"},{"text":":Point","occurrence":0,"kind":"type"},{"text":"unit","occurrence":0,"kind":"keyword"},{"text":"max","occurrence":0,"kind":"identifier"},{"text":"unit","occurrence":1,"kind":"keyword"},{"text":"integer","kind":"keyword"},{"text":"constructor","kind":"keyword"},{"text":"max","occurrence":1,"kind":"identifier"},{"text":"step","kind":"identifier"},{"text":"near","kind":"identifier"},{"text":"optional","kind":"keyword"},{"text":"key","kind":"identifier"},{"text":"longest","kind":"function"},{"text":"unit","occurrence":2,"kind":"identifier"},{"text":"unit","occurrence":3,"kind":"keyword"},{"text":"external","occurrence":1,"kind":"keyword"},{"text":":Ship","kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema external words as names","language":"gess","source":"schema :A as { external: :Text, constructor: :Tag, unit: :Quantity(m) }\nexternal :B as { constructor: :Text, unit: :Point(unit), constructor (unit) }\nmessage C(unit: :Text)\n","expect":[{"text":"external","occurrence":0,"kind":"identifier"},{"text":"constructor","occurrence":0,"kind":"identifier"},{"text":"unit","occurrence":0,"kind":"identifier"},{"text":"external","occurrence":1,"kind":"keyword"},{"text":"constructor","occurrence":1,"kind":"identifier"},{"text":"unit","occurrence":1,"kind":"identifier"},{"text":"unit","occurrence":2,"kind":"keyword"},{"text":"constructor","occurrence":2,"kind":"keyword"},{"text":"unit","occurrence":3,"kind":"identifier"},{"text":"unit","occurrence":4,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema external type in a schema","language":"gess","source":"external :Arc as { }\nschema :A as { size: :Quantity(unit) }\n","expect":[{"text":"external","kind":"keyword"},{"text":"size","kind":"identifier"},{"text":"unit","kind":"identifier"}],"diagnostics":[{"code":"schema.invalidConstraint","text":"unit"}]}
```

```highlight
{"name":"schema sets of imports","language":"gess","source":"imports Drones {\n  Common, engine.world // all\n  inbound Hit, Gone leading (from, unit) from engine.damage\n  :Size, @Unit, :navigation.core\n  open outbound Ping partial, engine.open\n}\nschema :A as { open: :Text }\n","expect":[{"text":"imports","kind":"keyword"},{"text":"Drones","kind":"message"},{"text":"Common","kind":"message"},{"text":"engine.world","kind":"module"},{"text":"// all","kind":"comment"},{"text":"inbound","kind":"keyword"},{"text":"Hit","kind":"message"},{"text":"Gone","kind":"message"},{"text":"leading","kind":"keyword"},{"text":"from","kind":"identifier","occurrence":0},{"text":"unit","kind":"identifier"},{"text":"from","kind":"keyword","occurrence":1},{"text":"engine.damage","kind":"module"},{"text":":Size","kind":"type"},{"text":"@Unit","kind":"type"},{"text":":navigation.core","kind":"builtin"},{"text":"open","kind":"keyword","occurrence":0},{"text":"outbound","kind":"keyword"},{"text":"Ping","kind":"message"},{"text":"partial","kind":"keyword"},{"text":"engine.open","kind":"module"},{"text":"open","kind":"identifier","occurrence":2}],"diagnostics":[]}
```

```highlight
{"name":"schema import by name","language":"gess","source":"imports A {\n  outbound Log, Hit by name from game\n  outbound Log by \t name\n  open outbound Hit by name\n  by.name, name\n}\nmessage Log(name: :Text)\n","expect":[{"text":"by","kind":"keyword","occurrence":0},{"text":"name","kind":"keyword","occurrence":0},{"text":"from","kind":"keyword"},{"text":"by","kind":"keyword","occurrence":1},{"text":"name","kind":"keyword","occurrence":1},{"text":"by","kind":"keyword","occurrence":2},{"text":"name","kind":"keyword","occurrence":2},{"text":"by.name","kind":"module"},{"text":"name","kind":"module","occurrence":4},{"text":"name","kind":"identifier","occurrence":5}],"diagnostics":[]}
```

```highlight
{"name":"schema words of imports as names","language":"gess","source":"imports A {\n  open\n  open.core\n  open open.core\n}\nschema :B as { imports: :Text, inbound: :Text, leading: :Tag }\nmessage C(imports: :Text)\n","expect":[{"text":"imports","kind":"keyword","occurrence":0},{"text":"open","kind":"module","occurrence":0},{"text":"open.core","kind":"module","occurrence":0},{"text":"open","kind":"keyword","occurrence":2},{"text":"open.core","kind":"module","occurrence":1},{"text":"imports","kind":"identifier","occurrence":1},{"text":"inbound","kind":"identifier"},{"text":"leading","kind":"identifier"},{"text":"imports","kind":"identifier","occurrence":2}],"diagnostics":[]}
```

```highlight
{"name":"schema import error","language":"gess","source":"imports A {\n  :Size frm world\n}\n","expect":[{"text":"imports","kind":"keyword"},{"text":":Size","kind":"type"}],"diagnostics":[{"code":"schema.syntax","text":"frm"}]}
```

```highlight
{"name":"document underscore names","language":"gesd","source":":Schema(:Unit_Weapon)\ndone: :Message(Unit_Fire(v: 1))\non: :Handler(Unit_Fire(v))\n","expect":[{"text":":Unit_Weapon","kind":"type"},{"text":"Unit_Fire","occurrence":0,"kind":"message"},{"text":"Unit_Fire","occurrence":1,"kind":"message"}],"diagnostics":[]}
```

```highlight
{"name":"resolved parameters and handle meta members","language":"ges","source":"on Hit(self as @Drone resolved, target as @Target) {\n  if self.@missing { emit Lost(id: target.@id) }\n  emit Seen(version: self.@version, level: self.level)\n}","expect":[{"text":"resolved","kind":"keyword"},{"text":"@missing","kind":"builtin"},{"text":"@id","kind":"builtin"},{"text":"@version","kind":"builtin"},{"text":"level","occurrence":1,"kind":"identifier"},{"text":"@Drone","kind":"type"}],"diagnostics":[]}
```

```highlight
{"name":"schema added fields","language":"gess","source":"model(data) open schema :Boat as { open: :Boolean, extend: :Text max 8 }\nextend schema :Boat with { to: :Number optional, extend: :Tag(#a) optional }\nschema :Pier as { open: :Boat }\n","expect":[{"text":"open","occurrence":0,"kind":"keyword"},{"text":"schema","occurrence":0,"kind":"keyword"},{"text":"open","occurrence":1,"kind":"identifier"},{"text":"extend","occurrence":0,"kind":"identifier"},{"text":"extend","occurrence":1,"kind":"keyword"},{"text":"schema","occurrence":1,"kind":"keyword"},{"text":":Boat","occurrence":1,"kind":"type"},{"text":"with","occurrence":0,"kind":"keyword"},{"text":"optional","occurrence":0,"kind":"keyword"},{"text":"extend","occurrence":2,"kind":"identifier"},{"text":"open","occurrence":2,"kind":"identifier"}],"diagnostics":[]}
```

```highlight
{"name":"schema extend block without fields","language":"gess","source":"extend schema :Boat with { }\n","expect":[{"text":"extend","occurrence":0,"kind":"keyword"},{"text":"with","occurrence":0,"kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"}"}]}
```

```highlight
{"name":"schema added field without optional","language":"gess","source":"extend schema :Boat with {\n  x: :Number\n}\n","expect":[{"text":"extend","occurrence":0,"kind":"keyword"},{"text":":Number","occurrence":0,"kind":"type"}],"diagnostics":[{"code":"schema.invalidExtend","text":"x","occurrence":1}]}
```

```highlight
{"name":"schema open declaration of another kind","language":"gess","source":"open message Go()\n","expect":[{"text":"open","occurrence":0,"kind":"identifier"},{"text":"message","occurrence":0,"kind":"keyword"}],"diagnostics":[{"code":"schema.syntax","text":"message"}]}
```

```highlight
{"name":"findings of a validation with schemas","language":"ges","source":"on Hit(damage, target) { emit Damaged(amount: damage) }\non Hti(damage) { publish Damaged(amont: :math.twice(damage)) }","validation":{"schemas":["module engine.combat\nmessage Hit(damage: :Number, target: :Text max 20)\nmessage Damaged(amount: :Number)\n"],"imports":["inbound Hit from engine.combat","outbound Damaged from engine.combat"]},"expect":[{"text":"Hti","kind":"message"}],"diagnostics":[{"text":"on Hti(damage) { publish Damaged(amont: :math.twice(damage)) }","code":"validate.unreachableHandler","severity":"warning"},{"text":"Damaged(amont: :math.twice(damage))","code":"validate.undeliverableSend","severity":"warning"},{"text":":math.twice(damage)","code":"validate.undeclaredExtension"}]}
```

```highlight
{"name":"messages judged as errors","language":"ges","source":"on Hti(damage) { let x be damage }","validation":{"schemas":["module engine.combat\nmessage Hit(damage: :Number, target: :Text max 20)\nmessage Damaged(amount: :Number)\n"],"imports":["inbound Hit from engine.combat"],"messages":"error"},"expect":[{"text":"on","kind":"keyword"}],"diagnostics":[{"text":"on Hti(damage) { let x be damage }","code":"validate.unreachableHandler"}]}
```

```highlight
{"name":"findings beside another source","language":"ges","source":"﻿// 😀\r\non Go(value) { emit Out(a: twice(value: value), b: half(value)) }","validation":{"sources":{"other.ges":"function twice(value) be value * 2\non Out(a, b) { let c be d }"},"messages":"off"},"expect":[{"text":"// 😀","kind":"comment"},{"text":"twice","kind":"function"}],"diagnostics":[{"text":"half(value)","code":"validate.missingCallable"}]}
```

```highlight
{"name":"syntax errors of a validation","language":"ges","source":"on Go() { let be 1 }\non Out() { emit Next() }","validation":{"imports":["nothing.known"],"messages":"error"},"expect":[{"text":"Next","kind":"message"}],"diagnostics":[{"text":"be","code":"parse.syntax"},{"text":"Next()","code":"validate.undeliverableSend"}]}
```

```highlight
{"name":"rule errors of a validation of schemas","language":"gess","source":"﻿// 😀\r\nschema :Boat as {\r\n  hull: :Hull, mast: :Mast\r\n  sail: :Number betwen 1 and 2\r\n  crew: :Crew\r\n}\r\nmessage Sink(boat: :Boat, hull: :Hul)\r\n","validation":{"sources":{"hull.gess":"schema :Hull as { length: :Lenght }\n"}},"expect":[{"text":"// 😀","kind":"comment"},{"text":":Hull","kind":"type"}],"diagnostics":[{"text":":Mast","code":"schema.unknownName"},{"text":"betwen","code":"schema.syntax"},{"text":":Crew","code":"schema.unknownName"},{"text":":Hul","occurrence":1,"code":"schema.unknownName"}]}
```

```highlight
{"name":"a name that another schema source declares too","language":"gess","source":"message Hit()\nmessage Gone()\n","validation":{"sources":{"other.gess":"message Gone()\nmessage Hit()\n"}},"expect":[{"text":"Hit","kind":"message"}],"diagnostics":[]}
```

```highlight
{"name":"a validation of schemas without errors","language":"gess","source":"schema :A as { b: :B }\nmessage C(a: :A)\n","validation":{"sources":{"b.gess":"schema :B as { c: :Boolean }\n"}},"expect":[{"text":":B","kind":"type"}],"diagnostics":[]}
```
