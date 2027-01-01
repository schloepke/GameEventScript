// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Syntax;

/// <summary>
/// Reads schema source text (<c>.gess</c>) into its declarations and finds all its syntax errors. The rules across declarations
/// belong to <see cref="GesSchemaSet"/>.
/// </summary>
internal sealed partial class GesSchemaSourceReader
{
    internal const int MaximumInputScalars = 1048576;
    private const int MaximumTypeNesting = 32;
    // A written `max` stays below 10^12, the value of 12 decimal digits.
    private const long MaximumWholeNumber = 1_000_000_000_000;
    internal const int MaximumRoutes = 64;

    private readonly string _text;
    private int _position;
    private int _typeNesting;
    // Whether an `extension` or `external` block is being read, whose types take no limits, anchors or field markers.
    private bool _inInterface;
    // The keyword of the declaration being read and its name, which ends at `_nameEnd`; empty and -1 before them.
    private string _keyword = "";
    private string _name = "";
    private int _nameEnd;
    // Where the last entry of its block or parentheses begins and where the one in front of it does, or -1 without one.
    private int _entry;
    private int _entryBefore;
    // Where the last import began, from which the place of the next is counted.
    private (int Index, int Line, int Column) _importPlace = (0, 1, 1);

    // The first error of the entry or declaration being read. It is no exception, because a source with an error in each of its lines would take
    // many seconds. With it the reader stands at the end of the text, so that what still reads finds nothing; errors after the first are ignored,
    // and the entry and everything read since is dropped.
    private bool _failed;
    private (int Offset, string Code, string Message, int Resume) _failure;

    private GesSchemaSourceReader(string text) => _text = text;

    internal static GesSchemaSourceSyntax Read(string text)
    {
        if (GesText.CountScalars(text) > MaximumInputScalars)
            return new GesSchemaSourceSyntax(text, [], [new Code(Code.TooLarge, 0, 0, (1, 1), (1, 1), "The schema source is too long.")]);
        return new GesSchemaSourceReader(text).ReadSource();
    }

    private GesSchemaSourceSyntax ReadSource()
    {
        var declarations = new List<GesSchemaDeclarationSyntax>();
        // The declaration directly in front of the one being read, which text that is no declaration may belong to.
        GesSchemaDeclarationSyntax? before = null;
        var entry = -1;
        var module = "";
        var moduleEnd = 0;
        _position = GesDocumentLines.Start(_text);
        SkipTrivia();
        var moduleOffset = _position;
        if (AtWord("module"))
        {
            _nameEnd = -1;
            module = ReadModule();
            moduleEnd = _position;
            if (_failed)
            {
                module = "";
                NextDeclaration(moduleOffset);
                declarations.Add(Broken(new GesSchemaDeclarationSyntax(), moduleOffset));
            }

            SkipTrivia();
        }

        while (_position < _text.Length)
        {
            var start = _position;
            (_keyword, _name, _nameEnd, _entry, _entryBefore) = ("", "", -1, -1, -1);
            _ended = false;
            _skipped = null;
            var declaration = ReadDeclaration();
            if (_failed)
            {
                NextDeclaration(start);
                if (before is not null && MayContinue(before, start))
                {
                    // On the same line it may belong to the last entry, which a bracket too many closed, or to a declaration without entries.
                    if (AtLineStart(start)) entry = start;
                    else if (entry < 0) before.IsBroken = true;
                    before.Skip([(entry < 0 ? start : entry, _position)]);
                    before.IsIncomplete = true;
                }

                declarations.Add(Broken(declaration, start));
                before = null;
            }
            else
            {
                declaration.NameEnd = _nameEnd;
                declaration.IsIncomplete = _ended || _skipped is not null;
                if (_skipped is not null) declaration.Skip(_skipped);
                declarations.Add(declaration);
                before = declaration;
                entry = _entry;
            }

            SkipTrivia();
        }

        return new GesSchemaSourceSyntax(_text, declarations.ToArray(), Diagnostics()) { Module = module, ModuleOffset = moduleOffset, ModuleEnd = moduleEnd };
    }

    // `module engine.damage`, which only stands before every other declaration. The name is contiguous and one a script's
    // `module` takes too, so no segment is a GES keyword.
    private string ReadModule()
    {
        ReadWord();
        SkipSpaces();
        var name = ReadSegment();
        while (Consume('.')) name += "." + ReadSegment();
        return name;

        string ReadSegment()
        {
            var start = _position;
            var segment = ReadName(GesText.IsModuleName, "module name of lowercase letters and digits");
            if (!IsPlainName(segment)) return Failed("", start, $"'{segment}' is a GES keyword or constant and no part of a module name.");
            return segment;
        }
    }

    private GesSchemaDeclarationSyntax ReadDeclaration()
    {
        var offset = _position;
        string? wire = null;
        string? model = null;
        var wordOffset = _position;
        var word = ReadWord();
        while (word is "wire" or "model")
        {
            var group = "default";
            if (Consume('('))
            {
                var groupOffset = _position;
                group = ReadWord();
                if (!GesText.IsFieldName(group)) return Failed(new GesSchemaDeclarationSyntax(), groupOffset, "A role group is a lowercase name.", Code.InvalidRole);
                Expect(')');
            }

            if ((word == "wire" ? wire : model) is not null) return Failed(new GesSchemaDeclarationSyntax(), wordOffset, $"The declaration is already a {word} root.", Code.DuplicateRole);
            if (word == "wire") wire = group;
            else model = group;
            SkipSpaces();
            wordOffset = _position;
            word = ReadWord();
        }

        if (word == "module") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "A module declaration stands before all other declarations and only once.");

        // `shared constant` makes a constant visible in every source of the schema set.
        var shared = false;
        if (word == "shared" && _position < _text.Length && _text[_position] is ' ' or '\t')
        {
            if (wire is not null || model is not null) return Failed(new GesSchemaDeclarationSyntax(), offset, "Only a schema, message or message set can be a root.", Code.InvalidRole);
            shared = true;
            SkipSpaces();
            wordOffset = _position;
            word = ReadWord();
            if (word != "constant") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "Expected 'constant' after 'shared'.");
        }

        // `open` lets `extend schema` blocks add fields to a schema (specs/Schemas.md#added-fields).
        var open = false;
        if (word == "open" && _position < _text.Length && _text[_position] is ' ' or '\t')
        {
            open = true;
            var openOffset = wordOffset;
            SkipSpaces();
            wordOffset = _position;
            word = ReadWord();
            if (word is "abstract" or "packed" or "projection") return Failed(new GesSchemaDeclarationSyntax(), openOffset, word == "projection" ? "A projection is not open; its source can be." : $"No schema is open and {word}.", Code.InvalidExtend);
            if (word != "schema") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "Expected 'schema' after 'open'.");
        }

        var isAbstract = false;
        if (word == "abstract" && _position < _text.Length && _text[_position] is ' ' or '\t')
        {
            if (wire is not null || model is not null) return Failed(new GesSchemaDeclarationSyntax(), offset, "An abstract schema only lends its fields and takes no role.", Code.InvalidRole);
            isAbstract = true;
            SkipSpaces();
            wordOffset = _position;
            word = ReadWord();
            if (word == "open") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "No schema is open and abstract.", Code.InvalidExtend);
            if (word != "schema") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "Expected 'schema' after 'abstract'.");
        }

        // `packed` or `packed(width)` makes a schema one machine word of 8, 16, 32 or 64 bits.
        var packed = false;
        var packedWidth = 0;
        var packedOffset = 0;
        if (word == "packed" && _position < _text.Length && _text[_position] is ' ' or '\t' or '(')
        {
            if (isAbstract) return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "An abstract schema is not packed.");
            packed = true;
            packedOffset = wordOffset;
            if (Consume('('))
            {
                SkipSpaces();
                var widthOffset = _position;
                var width = ReadWord();
                packedWidth = width switch { "8" => 8, "16" => 16, "32" => 32, "64" => 64, _ => Failed(0, widthOffset, "A packed width is 8, 16, 32 or 64.") };
                SkipSpaces();
                Expect(')');
            }

            SkipSpaces();
            wordOffset = _position;
            word = ReadWord();
            if (word == "open") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "No schema is open and packed.", Code.InvalidExtend);
            if (word != "schema") return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "Expected 'schema' after 'packed'.");
        }

        if (wire is not null || model is not null)
        {
            if (word == "handle") return Failed(new GesSchemaDeclarationSyntax(), offset, "A handle type takes no role; the schemas that name it reach it.", Code.InvalidHandle);
            if (word is "constant" or "parameter" or "tags" or "type" or "network" or "extension" or "external" or "extend" or "imports") return Failed(new GesSchemaDeclarationSyntax(), offset, "Only a schema, message or message set can be a root.", Code.InvalidRole);
            if (model is not null && word is "message") return Failed(new GesSchemaDeclarationSyntax(), offset, "A model root is a schema or message set.", Code.InvalidRole);
        }
        else if (word.Length > 0 && word is not ("constant" or "parameter" or "schema" or "message" or "messages" or "tags" or "type" or "network" or "handle" or "projection" or "extension" or "external" or "extend" or "imports") && AtRoleEnd())
            return Failed(new GesSchemaDeclarationSyntax(), offset, $"'{word}' is no role; a root is marked wire or model.", Code.InvalidRole);

        var declaration = ReadDeclaration(offset, wordOffset, word);
        declaration.Abstract = isAbstract;
        declaration.Open = open;
        declaration.Shared = shared;
        declaration.Packed = packed;
        declaration.PackedWidth = packedWidth;
        declaration.PackedOffset = packedOffset;
        declaration.WireGroup = wire;
        declaration.ModelGroup = model;
        return declaration;
    }

    // Whether an unknown word stands where a role does: before a group or a declaration keyword.
    private bool AtRoleEnd()
    {
        if (_position < _text.Length && _text[_position] == '(') return true;
        var start = _position;
        SkipSpaces();
        var role = _position > start && (AtWord("schema") || AtWord("message") || AtWord("messages") || AtWord("abstract") || AtWord("open") || AtWord("packed") || AtWord("shared") || AtWord("projection"));
        _position = start;
        return role;
    }

    private GesSchemaDeclarationSyntax ReadDeclaration(int offset, int wordOffset, string word)
    {
        _keyword = word;
        switch (word)
        {
            case "constant":
            {
                SkipSpaces();
                if (!Consume('$')) return FailedHere(new GesSchemaDeclarationSyntax(), "Expected a constant name.");
                var name = ReadName(GesText.IsConstantName, "constant name");
                SkipSpaces();
                ExpectWord("be");
                SkipSpaces();
                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Constant, Name = name, Offset = offset, Value = ReadLiteral() };
            }
            case "parameter":
            {
                SkipSpaces();
                var name = ReadName(GesText.IsFieldName, "parameter name");
                SkipSpaces();
                Expect(':');
                SkipSpaces();
                var start = _position;
                var type = ReadType();
                if (type.Kind is not (GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity))
                    return Failed(new GesSchemaDeclarationSyntax(), start, "A parameter is a Number, Percentage or Quantity.");
                var constraints = type.Constraints;
                if (constraints.Integer || constraints.Lower is not null || constraints.Step is not null || constraints.Delta is not null)
                    return Failed(new GesSchemaDeclarationSyntax(), start, "A parameter has only a kind and a unit; its value comes with the binding.");
                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Parameter, Name = name, Offset = offset, Type = type };
            }
            case "schema":
            {
                var name = ReadTypeName();
                SkipSpaces();
                ExpectWord("as");
                SkipTrivia();
                Expect('{');
                var fields = new List<GesSchemaFieldSyntax>();
                var computed = new List<GesSchemaFieldSyntax>();
                var lets = new List<GesSchemaLetSyntax>();
                var withs = new List<GesSchemaWithSyntax>();
                SkipSeparators();
                for (var sequence = 0; !_failed && !Consume('}'); sequence++)
                {
                    var start = NextStart();
                    var let = ReadLet();
                    var with = let is null ? ReadWith(fields.Count, sequence) : null;
                    var field = let is null && with is null ? ReadField(message: false) : null;
                    EndEntry('}');
                    if (_failed)
                    {
                        if (!NextEntry(start, '}', EntryKind.Field)) break;
                        continue;
                    }

                    if (let is not null) lets.Add(let);
                    else if (with is not null) withs.Add(with);
                    else
                    {
                        field!.Sequence = sequence;
                        (field.Computed is null ? fields : computed).Add(field);
                    }

                    SkipSeparators();
                }

                return new GesSchemaDeclarationSyntax
                {
                    Kind = GesSchemaDeclarationKind.Schema,
                    Name = name,
                    Offset = offset,
                    Fields = fields.ToArray(),
                    Computed = computed.ToArray(),
                    Lets = lets.ToArray(),
                    Withs = withs.ToArray()
                };
            }
            case "message":
            {
                SkipSpaces();
                var name = ReadName(GesText.IsMessageName, "message name");
                SkipSpaces();
                Expect('(');
                var fields = ReadArguments();
                SkipSpaces();
                string[] tags = [];
                if (!_ended && AtWord("tags"))
                {
                    ReadWord();
                    SkipSpaces();
                    tags = ReadTagSet();
                }

                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Message, Name = name, Offset = offset, Fields = fields.ToArray(), Tags = tags };
            }
            case "messages":
            {
                SkipSpaces();
                if (_position < _text.Length && _text[_position] == ':')
                    return Failed(new GesSchemaDeclarationSyntax(), _position, "A message set is named without ':', as a message is: messages Name as (...).");
                var name = ReadName(GesText.IsMessageName, "message set name");
                SkipSpaces();
                var parameters = Consume('(') ? ReadArguments() : [];
                var members = new List<string>();
                var offsets = new List<int>();
                if (!_ended)
                {
                    SkipSpaces();
                    ExpectWord("as");
                    SkipTrivia();
                    Expect('(');
                    ReadMembers(members, offsets);
                }

                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Messages, Name = name, Offset = offset, Fields = parameters.ToArray(), Members = members.ToArray(), MemberOffsets = offsets.ToArray() };
            }
            case "tags":
            {
                var name = ReadTypeName();
                SkipSpaces();
                ExpectWord("as");
                SkipSpaces();
                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.TagSet, Name = name, Offset = offset, Tags = ReadTagSet() };
            }
            case "type":
            {
                var name = ReadTypeName();
                SkipSpaces();
                ExpectWord("as");
                SkipSpaces();
                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Union, Name = name, Offset = offset, Union = ReadUnion() };
            }
            case "network":
            {
                var name = ReadTypeName();
                SkipSpaces();
                ExpectWord("as");
                SkipTrivia();
                Expect('{');
                var routes = new List<GesSchemaRouteSyntax>();
                var parties = new List<GesSchemaPartySyntax>();
                int? trimIndex = null;
                SkipSeparators();
                if (_position < _text.Length && _text[_position] == '}') return FailedHere(new GesSchemaDeclarationSyntax(), "A network has at least one route.");
                // Owns and subscribes routes carry no payload and do not count towards the route limit.
                var carrying = 0;
                var broken = false;
                while (!_failed && !Consume('}'))
                {
                    var routeOffset = NextStart();
                    // A route starts with its side, so `party` declares a party value.
                    var party = AtWord("party") ? ReadParty() : null;
                    var trims = party is null && AtWord("trim");
                    var route = party is null && !trims ? ReadRoute() : null;
                    if (_ended) break;
                    if (trims)
                    {
                        ReadTrim();
                        if (trimIndex is not null) Fail(routeOffset, "A network says 'trim text from client' once.", Code.DuplicateRoute);
                    }
                    // One route too many says it for all behind it.
                    else if (!_failed && route is { Owns: false, Subscribes: false } && ++carrying == MaximumRoutes + 1) Fail(routeOffset, "A network has at most 64 routes.", Code.TooLarge);

                    EndEntry('}');
                    if (_failed)
                    {
                        broken = true;
                        if (!NextEntry(routeOffset, '}', EntryKind.Route)) break;
                        continue;
                    }

                    if (party is not null) parties.Add(party);
                    else if (trims) trimIndex = routes.Count;
                    else routes.Add(route!);
                    SkipSeparators();
                }

                if (carrying == 0 && !broken && !_ended) return Failed(new GesSchemaDeclarationSyntax(), offset, "A network has at least one route that sends or publishes.");

                return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Network, Name = name, Offset = offset, Routes = routes.ToArray(), Parties = parties.ToArray(), TrimIndex = trimIndex };
            }
            case "handle":
                return ReadHandle(offset);
            case "projection":
                return ReadProjection(offset);
            case "extension":
                return ReadExtension(offset);
            case "external":
                return ReadExternal(offset);
            case "extend":
                return ReadExtend(offset);
            case "imports":
                return ReadImports(offset);
            default:
                return Failed(new GesSchemaDeclarationSyntax(), wordOffset, "Expected constant, parameter, tags, type, schema, message, messages, network, handle, projection, extension, external, extend or imports.");
        }
    }

    // The arguments of a message or the parameters of a message set after `(`, through `)`.
    private List<GesSchemaFieldSyntax> ReadArguments()
    {
        var fields = new List<GesSchemaFieldSyntax>();
        SkipTrivia();
        // Whether a comma or the parenthesis stands in front of the next argument.
        var separated = true;
        while (!_failed && !Consume(')'))
        {
            var start = NextStart();
            if (!separated)
            {
                // Only a comma is missing where another argument begins, which is read all the same.
                if (!Consume(',') && IsEntry(start, EntryKind.Argument) && !(AtLineStart(start) && IsDeclaration(start))) Report(start, Code.Syntax, "Expected ','.");
                else if (_position == start) FailHere("Expected ','.");
                // Whatever stands there may belong to the argument in front.
                if (_failed || _text[start] != ',') (_skipped ??= []).Add((fields[^1].Offset, start));

                SkipTrivia();
                if (!_failed) start = _position;
            }

            var field = ReadField(message: true);
            separated = _failed;
            if (_failed)
            {
                if (!NextEntry(start, ')', EntryKind.Argument)) break;
                continue;
            }

            fields.Add(field);
            SkipTrivia();
        }

        return fields;
    }

    // The names of a message set after `(`, through `)`; at least one.
    private void ReadMembers(List<string> members, List<int> offsets)
    {
        while (!_failed)
        {
            SkipTrivia();
            var start = NextStart();
            var name = ReadName(GesText.IsMessageName, "message name");
            SkipTrivia();
            var more = Consume(',');
            if (!more) Expect(')');
            if (_failed)
            {
                if (!NextEntry(start, ')', EntryKind.Member) || Consume(')')) return;
                continue;
            }

            members.Add(name);
            offsets.Add(start);
            if (!more) return;
        }
    }

    // `extend schema :Name with { field ... }` with at least one field. An added field says that it may be absent and nothing else
    // about its record: whatever a value or document without it would have to hold is refused (specs/Schemas.md#added-fields).
    private GesSchemaDeclarationSyntax ReadExtend(int offset)
    {
        SkipSpaces();
        ExpectWord("schema");
        SkipSpaces();
        var target = _position;
        var name = ReadTypeName();
        SkipSpaces();
        ExpectWord("with");
        SkipTrivia();
        Expect('{');
        var fields = new List<GesSchemaFieldSyntax>();
        SkipSeparators();
        if (_position < _text.Length && _text[_position] == '}') return FailedHere(new GesSchemaDeclarationSyntax(), "An extend block adds at least one field.");
        while (!_failed && !Consume('}'))
        {
            var start = NextStart();
            GesSchemaFieldSyntax? field = null;
            if (ReadLet() is not null) Fail(start, "An extend block holds no let; a constant of the file names a value.", Code.InvalidExtend, _position);
            else if (ReadWith(0, 0) is not null) Fail(start, "An extend block takes no fields with 'with'; it writes the fields it adds.", Code.InvalidExtend, _position);
            else
            {
                field = ReadField(message: false);
                var refused = field.Computed is not null ? "is computed" : field.Default is not null ? "has a default"
                    : field.Block != GesSchemaBlockPart.None ? "fills a part of a block" : field.Marker == GesSchemaFieldMarker.Key ? "is a key" : null;
                if (refused is not null) Fail(start, $"An added field is only optional, so none {refused}.", Code.InvalidExtend, _position);
                else if (field.Marker != GesSchemaFieldMarker.Optional) Fail(start, "An added field is optional, since values and documents without it stay valid.", Code.InvalidExtend, _position);
            }

            EndEntry('}');
            if (_failed)
            {
                if (!NextEntry(start, '}', EntryKind.Field)) break;
                continue;
            }

            fields.Add(field!);
            SkipSeparators();
        }

        return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Extend, Name = name, Offset = offset, TargetOffset = target, Fields = fields.ToArray() };
    }

    // `extension :namespace { function name(...) -> result [optional], predicate name(...) }` with at least one member. The
    // namespace is contiguous, as in a call; its first segment cannot be a word after which a script reads no call.
    private GesSchemaDeclarationSyntax ReadExtension(int offset)
    {
        SkipSpaces();
        var start = _position;
        Expect(':');
        var name = ReadName(GesText.IsCallableName, "namespace");
        if (name is "integer" or "degree") return Failed(new GesSchemaDeclarationSyntax(), start, $"A script cannot call a namespace that begins with '{name}'.", Code.InvalidExtension);
        while (Consume('.')) name += "." + ReadName(GesText.IsCallableName, "namespace segment");
        if (!_failed) (_name, _nameEnd) = (name, _position);
        SkipTrivia();
        Expect('{');
        _inInterface = true;
        var members = new List<GesSchemaExtensionMemberSyntax>();
        SkipSeparators();
        if (_position < _text.Length && _text[_position] == '}') return FailedHere(new GesSchemaDeclarationSyntax(), "An extension declares at least one function or predicate.");
        while (!_failed && !Consume('}'))
        {
            var entry = NextStart();
            var member = ReadExtensionMember();
            EndEntry('}');
            if (_failed)
            {
                if (!NextEntry(entry, '}', EntryKind.Function)) break;
                continue;
            }

            members.Add(member);
            SkipSeparators();
        }

        _inInterface = false;
        return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Extension, Name = name, Offset = offset, ExtensionMembers = members.ToArray() };
    }

    // `external :Name as { field, constructor (a, b: :Type) }` with any number of fields and constructors, also none.
    private GesSchemaDeclarationSyntax ReadExternal(int offset)
    {
        var name = ReadTypeName();
        SkipSpaces();
        ExpectWord("as");
        SkipTrivia();
        Expect('{');
        _inInterface = true;
        var fields = new List<GesSchemaFieldSyntax>();
        var constructors = new List<GesSchemaConstructorSyntax>();
        SkipSeparators();
        while (!_failed && !Consume('}'))
        {
            var start = NextStart();
            var constructor = AtConstructor() ? ReadConstructor() : null;
            var field = constructor is null ? ReadField(message: false) : null;
            EndEntry('}');
            if (_failed)
            {
                if (!NextEntry(start, '}', EntryKind.External)) break;
                continue;
            }

            if (constructor is not null) constructors.Add(constructor);
            else fields.Add(field!);
            SkipSeparators();
        }

        _inInterface = false;
        return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.External, Name = name, Offset = offset, Fields = fields.ToArray(), Constructors = constructors.ToArray() };
    }

    // `imports Name { import, open import }` with any number of entries. An entry is the text of an import of the host and goes on over a
    // comma as an import does. `open` holds for the entries after it up to the end of its line.
    private GesSchemaDeclarationSyntax ReadImports(int offset)
    {
        SkipSpaces();
        var name = ReadName(GesText.IsTypeName, "name of a set of imports");
        SkipTrivia();
        Expect('{');
        var entries = new List<GesSchemaImportEntrySyntax>();
        if (_importPlace.Index == 0) _importPlace.Index = GesDocumentLines.Start(_text);
        var open = false;
        var start = _position;
        SkipSeparators();
        while (!_failed && !Consume('}'))
        {
            open &= _text.IndexOfAny(['\r', '\n'], start, _position - start) < 0;
            start = NextStart();
            if (AtOpen())
            {
                open = true;
                ReadWord();
                SkipSpaces();
            }

            var first = _position;
            GesDocumentLines.Walk(_text, first, ref _importPlace.Index, ref _importPlace.Line, ref _importPlace.Column);
            var end = ImportEnd();
            _position = end;
            var import = GesImportSyntax.Parse(_text.Substring(first, end - first), out var error, _importPlace.Line, _importPlace.Column);
            if (import is null)
            {
                var (index, line, column) = _importPlace;
                while (index < end && (line < error!.Line || line == error.Line && column < error.Column)) GesDocumentLines.Walk(_text, index + 1, ref index, ref line, ref column);
                Fail(index, "Expected an import such as 'game.maps', 'inbound Ping from game.maps' or ':Tile'.", resume: end);
            }

            EndEntry('}');
            if (_failed)
            {
                if (!NextEntry(start, '}', EntryKind.Import)) break;
                continue;
            }

            entries.Add(new GesSchemaImportEntrySyntax(import!, open, start));
            SkipSeparators();
        }

        return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Imports, Name = name, Offset = offset, ImportEntries = entries.ToArray() };
    }

    // `open` is a word only before an import on its line; otherwise it is the module of that name.
    private bool AtOpen()
    {
        if (!AtWord("open")) return false;
        var at = _position + "open".Length;
        while (at < _text.Length && _text[at] is ' ' or '\t') at++;
        return at > _position + "open".Length && at < _text.Length && (GesText.IsAsciiLetter(_text[at]) || _text[at] is ':' or '@');
    }

    // Where the import that starts here ends: with its line, unless parentheses are open, or before a comma or brace. A comma goes on with
    // a list of names, whatever the line, where another name follows and the list has neither `from` nor a form yet.
    private int ImportEnd()
    {
        var start = _position;
        var end = start;
        var depth = 0;
        var isList = false;
        var isFirst = true;
        try
        {
            while (_position < _text.Length)
            {
                var c = _text[_position];
                if (c is ' ' or '\t' || AtComment)
                {
                    SkipSpacesAndComments();
                    continue;
                }

                if (c is '\r' or '\n')
                {
                    if (depth == 0) break;
                    _position++;
                    continue;
                }

                // No import holds a brace, so an open parenthesis does not reach over one.
                if (c == '}' || c == '{' && depth > 0) break;
                if (c == ',' && depth == 0)
                {
                    if (!isList) break;
                    _position++;
                    SkipTrivia();
                    if (_position == _text.Length || !(GesText.IsAsciiUpper(_text[_position]) || _text[_position] is ':' or '@')) break;
                    continue;
                }

                if (IsNameCharacter(c))
                {
                    var word = ReadWord();
                    // A list starts with a name, or with a direction before one.
                    if (isFirst) isList = GesText.IsAsciiUpper(c) || word is "inbound" or "outbound" && ItemFollows();
                    else if (word is "from" or "partial" or "leading" or "by" && _text[_position - word.Length - 1] is not (':' or '.')) isList = false;
                }
                else
                {
                    if (isFirst) isList = c is ':' or '@';
                    depth += c switch { '(' => 1, ')' when depth > 0 => -1, _ => 0 };
                    _position++;
                }

                isFirst = false;
                end = _position;
            }

            return end;
        }
        finally
        {
            _position = start;
        }

        bool ItemFollows()
        {
            var at = _position;
            while (at < _text.Length && _text[at] is ' ' or '\t') at++;
            return at < _text.Length && (GesText.IsAsciiUpper(_text[at]) || _text[at] is ':' or '@');
        }
    }

    // `constructor` is a word only before `(`; before `:` it names a field.
    private bool AtConstructor()
    {
        if (!AtWord("constructor")) return false;
        var at = _position + "constructor".Length;
        while (at < _text.Length && _text[at] is ' ' or '\t') at++;
        return at < _text.Length && _text[at] == '(';
    }

    private GesSchemaConstructorSyntax ReadConstructor()
    {
        var offset = _position;
        ReadWord();
        SkipSpaces();
        Expect('(');
        var arguments = new List<GesSchemaFieldSyntax>();
        SkipTrivia();
        while (!_failed && !Consume(')'))
        {
            if (arguments.Count > 0)
            {
                Expect(',');
                SkipTrivia();
            }

            var start = _position;
            var name = ReadName(GesText.IsFieldName, "field name");
            if (ColonFollows(0))
            {
                _position = start;
                arguments.Add(ReadField(message: false));
            }
            else arguments.Add(new GesSchemaFieldSyntax { Name = name, Offset = start });

            SkipTrivia();
        }

        return new GesSchemaConstructorSyntax { Arguments = arguments.ToArray(), Offset = offset };
    }

    private GesSchemaExtensionMemberSyntax ReadExtensionMember()
    {
        var offset = _position;
        if (!AtWord("function") && !AtWord("predicate")) return FailedHere(new GesSchemaExtensionMemberSyntax(), "Expected 'function' or 'predicate'.");
        var predicate = ReadWord() == "predicate";
        SkipSpaces();
        var name = ReadName(GesText.IsCallableName, predicate ? "predicate name" : "function name");
        SkipSpaces();
        Expect('(');
        var arguments = new List<GesSchemaFieldSyntax>();
        SkipTrivia();
        while (!_failed && !Consume(')'))
        {
            if (arguments.Count > 0)
            {
                Expect(',');
                SkipTrivia();
            }

            arguments.Add(ReadField(message: true));
            SkipTrivia();
        }

        SkipSpaces();
        var arrow = _position;
        var hasArrow = Consume('→') || Consume('-') && Consume('>');
        if (predicate)
        {
            if (hasArrow) return Failed(new GesSchemaExtensionMemberSyntax(), arrow, "A predicate names no result: it gives a Boolean or nothing.");
            _position = arrow;
            return new GesSchemaExtensionMemberSyntax { Name = name, IsPredicate = true, Arguments = arguments.ToArray(), Offset = offset };
        }

        if (!hasArrow) return Failed(new GesSchemaExtensionMemberSyntax(), arrow, "Expected '->' and the result, ':Nothing' for a function called for its effect.");
        SkipSpaces();
        var resultOffset = _position;
        var result = ReadUnion();
        var optional = AtFieldClause("optional");
        if (optional) ReadWord();
        RefuseClauses();
        return new GesSchemaExtensionMemberSyntax
        {
            Name = name,
            Arguments = arguments.ToArray(),
            Result = result,
            ResultOptional = optional,
            ResultOffset = resultOffset,
            Offset = offset
        };
    }

    // The clauses and markers of a field that say how it is encoded, written or related to its record, which nothing around
    // the value of an extension or external type could keep (specs/Schemas.md#extensions). `integer`, `exact`, `calendar` and `optional` stay.
    private static readonly string[] RefusedClauses = ["max", "exactly", "depth", "untrimmed", "covering", "between", "wrapping", "step", "delta", "key", "block", "default", "computed"];

    private T RefuseClause<T>(T result, string clause)
        => Failed(result, _position, $"An extension or external type names the kinds and units of its values; '{clause}' belongs to a field or a named type.", Code.InvalidExtension);

    // Refuses a clause after a complete type or `optional` in an extension or external type; AtFieldClause fails on each.
    private void RefuseClauses()
    {
        if (!_inInterface) return;
        foreach (var word in RefusedClauses) AtFieldClause(word);
        AtFieldClause("path", "in");
        AtFieldClause("name", "in");
        AtFieldClause("argument", "of");
        if (AtWord("in")) RefuseClause(false, "in");
    }

    // `handle @Name [of :State] (with id <type> | attached to @Root | keyed by @Root) [with part <type>] [versioned by <kind>]
    // [conflicts reject | conflicts keep [max n]] [without overwrite] [on remove keep | cascade | restrict]` or
    // `handle @Name of :State leases @Root idle <time> [grace <time>]`; a clause may follow a line break. The removed block, `composite`, `:Store(@Type)` and the old version types name the new form.
    private GesSchemaDeclarationSyntax ReadHandle(int offset)
    {
        SkipSpaces();
        var name = ReadHandleName();
        SkipSpaces();
        var state = "";
        var stateOffset = 0;
        if (AtWord("of"))
        {
            ReadWord();
            SkipSpaces();
            stateOffset = _position;
            if (AtWord("nothing")) return Failed(new GesSchemaDeclarationSyntax(), stateOffset, "A handle type without state omits 'of'.");
            state = ReadTypeName();
            if (state == "Nothing") return Failed(new GesSchemaDeclarationSyntax(), stateOffset, "A handle type without state omits 'of'.");
            if (_position < _text.Length && _text[_position] == '(')
            {
                if (state == "Store")
                    return Failed(new GesSchemaDeclarationSyntax(), stateOffset, "Store file types are removed: a store is read from root handles and the path of each root file.");
                return Failed(new GesSchemaDeclarationSyntax(), stateOffset, $"Type ':{state}(...)' is not declared.", Code.UnknownName);
            }

            SkipSpaces();
        }

        if (AtWord("as"))
            return Failed(new GesSchemaDeclarationSyntax(), _position, "A handle type is declared with clauses, such as 'with id :Text max 64 versioned by revision'.");
        if (AtWord("composite")) return Failed(new GesSchemaDeclarationSyntax(), _position, "'composite @Root' is written 'attached to @Root'.");
        var form = GesSchemaHandleForm.Plain;
        var root = "";
        var rootOffset = 0;
        GesSchemaTypeSyntax? id = null;
        var clauseOffset = _position;
        if (AtClause("with"))
        {
            clauseOffset = _position;
            ReadWord();
            SkipSpaces();
            if (AtWord("part")) return Failed(new GesSchemaDeclarationSyntax(), clauseOffset, "Only a type attached to or keyed by a root has 'with part'; any other has 'with id'.");
            ExpectWord("id");
            SkipSpaces();
            id = ReadHandleKey("id");
            if (AtClause("attached") || AtClause("keyed") || AtClause("leases"))
                return Failed(new GesSchemaDeclarationSyntax(), _position, "A type with a root has no 'with id'; its identity is the root's id and its part.");
        }
        else if (AtClause("attached") || AtClause("keyed"))
        {
            clauseOffset = _position;
            form = AtWord("attached") ? GesSchemaHandleForm.Attached : GesSchemaHandleForm.Keyed;
            ReadWord();
            SkipSpaces();
            ExpectWord(form == GesSchemaHandleForm.Attached ? "to" : "by");
            SkipSpaces();
            rootOffset = _position;
            root = ReadHandleName();
            SkipSpaces();
            if (AtClause("with"))
            {
                var withOffset = _position;
                ReadWord();
                SkipSpaces();
                if (AtWord("id")) return Failed(new GesSchemaDeclarationSyntax(), withOffset, "A type attached to or keyed by a root has no 'with id'; its identity is the root's id and its part.");
                ExpectWord("part");
                SkipSpaces();
                id = ReadHandleKey("part");
            }
        }
        else if (AtClause("leases"))
        {
            ReadWord();
            SkipSpaces();
            rootOffset = _position;
            root = ReadHandleName();
            SkipSpaces();
            if (!AtClause("idle")) return Failed(new GesSchemaDeclarationSyntax(), _position, LeaseRule);
            var idle = ReadLeaseTime();
            var grace = AtClause("grace") ? ReadLeaseTime() : null;
            if (AtClause("with") || AtClause("versioned") || AtClause("conflicts") || AtClause("without") || AtClause("on")) return Failed(new GesSchemaDeclarationSyntax(), _position, LeaseRule);
            return new GesSchemaDeclarationSyntax
            {
                Kind = GesSchemaDeclarationKind.Handle,
                Name = name,
                Offset = offset,
                State = state,
                StateOffset = stateOffset,
                Form = GesSchemaHandleForm.Lease,
                Root = root,
                RootOffset = rootOffset,
                Idle = idle,
                Grace = grace
            };
        }
        else
        {
            return Failed(new GesSchemaDeclarationSyntax(), _position, "A handle type has 'with id <type>', 'attached to @Root', 'keyed by @Root' or 'leases @Root'.");
        }

        var version = GesHandleVersionKind.None;
        GesSchemaTypeSyntax? revision = null;
        var versionOffset = 0;
        if (AtClause("versioned"))
        {
            if (form == GesSchemaHandleForm.Attached)
                return Failed(new GesSchemaDeclarationSyntax(), _position, "A type attached to a root has its root's version and no 'versioned by'.");
            ReadWord();
            SkipSpaces();
            ExpectWord("by");
            SkipSpaces();
            versionOffset = _position;
            (version, revision) = ReadVersionKind(versionOffset);
        }

        var conflicts = GesConflictPolicy.Reject;
        var maxConflicts = 0;
        var conflictsOffset = 0;
        if (AtClause("conflicts"))
        {
            conflictsOffset = _position;
            ReadWord();
            SkipSpaces();
            var policyOffset = _position;
            var policy = AtWord("keep") || AtWord("reject") ? ReadWord() : "";
            if (policy.Length == 0) return Failed(new GesSchemaDeclarationSyntax(), policyOffset, "A conflict policy is 'conflicts reject' or 'conflicts keep [max n]'.");
            SkipSpaces();
            if (policy == "keep")
            {
                conflicts = GesConflictPolicy.Keep;
                if (AtWord("max"))
                {
                    ReadWord();
                    SkipSpaces();
                    maxConflicts = ReadMaxConflicts();
                }
            }
        }

        var withoutOverwrite = false;
        if (AtClause("without"))
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("overwrite");
            SkipSpaces();
            withoutOverwrite = true;
        }

        var onRemove = GesRemovePolicy.Keep;
        var onRemoveOffset = 0;
        if (AtClause("on"))
        {
            onRemoveOffset = _position;
            ReadWord();
            SkipSpaces();
            ExpectWord("remove");
            SkipSpaces();
            var policyOffset = _position;
            onRemove = (AtWord("keep") || AtWord("cascade") || AtWord("restrict") ? ReadWord() : "") switch
            {
                "keep" => GesRemovePolicy.Keep,
                "cascade" => GesRemovePolicy.Cascade,
                "restrict" => GesRemovePolicy.Restrict,
                _ => Failed(GesRemovePolicy.Keep, policyOffset, "A removal policy is 'on remove keep', 'on remove cascade' or 'on remove restrict'.")
            };
            SkipSpaces();
        }

        return new GesSchemaDeclarationSyntax
        {
            Kind = GesSchemaDeclarationKind.Handle,
            Name = name,
            Offset = offset,
            State = state,
            StateOffset = stateOffset,
            Form = form,
            Root = root,
            RootOffset = rootOffset,
            Id = id,
            Version = version,
            Revision = revision,
            VersionOffset = versionOffset,
            Conflicts = conflicts,
            MaxConflicts = maxConflicts,
            WithoutOverwrite = withoutOverwrite,
            ConflictsOffset = conflictsOffset,
            OnRemove = onRemove,
            OnRemoveOffset = onRemoveOffset
        };
    }

    private const string LeaseRule = "A lease type has 'leases @Root idle <time> [grace <time>]' and no other clause.";

    // The word `idle` or `grace` and its time, a literal or a constant, whose unit and bounds the set checks.
    private GesSchemaValueSyntax ReadLeaseTime()
    {
        ReadWord();
        SkipSpaces();
        if (_position < _text.Length && GesText.IsAsciiLower(_text[_position])) return FailedHere(new GesSchemaValueSyntax(), "The time of a lease is a literal or a constant.");
        var time = ReadValue();
        SkipSpaces();
        return time;
    }

    // The n of `conflicts keep max n`: a decimal integer literal from 1 to 2147483647.
    private int ReadMaxConflicts()
    {
        var start = _position;
        long value = 0;
        while (_position < _text.Length && _text[_position] is >= '0' and <= '9' && value <= int.MaxValue)
            value = value * 10 + (_text[_position++] - '0');
        if (_position == start || value is < 1 or > int.MaxValue || _position < _text.Length && (GesText.IsAsciiLetter(_text[_position]) || _text[_position] is '.' or '_' or (>= '0' and <= '9')))
            return Failed(0, start, "The most conflicts are an integer literal from 1 to 2147483647.", Code.InvalidHandle);
        SkipSpaces();
        return (int)value;
    }

    // `revision`, `revision max n`, `hash(#ges)`, `hash(#sha1)` or `hash(#sha256)`; the old version types name their new spelling.
    private (GesHandleVersionKind Kind, GesSchemaTypeSyntax? Revision) ReadVersionKind(int offset)
    {
        if (_position < _text.Length && _text[_position] == ':')
        {
            var type = ReadTypeName();
            var spelling = type switch
            {
                "ContentHash" => "'hash(#ges)'",
                "Hash" => "'hash(#sha256)' or 'hash(#sha1)'",
                "Number" => "'revision' or 'revision max n'",
                "Nothing" => "no 'versioned by' clause",
                _ => "'revision', 'revision max n', 'hash(#ges)', 'hash(#sha256)' or 'hash(#sha1)'"
            };
            return Failed((GesHandleVersionKind.Revision, (GesSchemaTypeSyntax?)null), offset, $"A version kind ':{type}' is written {spelling}.");
        }

        var word = ReadWord();
        switch (word)
        {
            case "revision":
            {
                SkipSpaces();
                var constraints = new GesSchemaConstraintsSyntax { Integer = true };
                if (AtWord("max"))
                {
                    ReadWord();
                    SkipSpaces();
                    var upper = ReadValue();
                    if (upper.Name.Length > 0) return Failed((GesHandleVersionKind.Revision, (GesSchemaTypeSyntax?)null), upper.Offset, "A revision's maximum is a literal or a constant.", Code.InvalidHandle);
                    SkipSpaces();
                    var zero = new GesSchemaValueSyntax { Value = new GesSchemaDecimal(0, 0), Text = "0", Offset = offset };
                    constraints = new GesSchemaConstraintsSyntax { Integer = true, Lower = zero, Upper = upper };
                }

                return (GesHandleVersionKind.Revision, new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Number, Offset = offset, Constraints = constraints });
            }
            case "hash":
            {
                var algorithmOffset = _position;
                var algorithms = _position < _text.Length && _text[_position] == '(' ? ReadTagSet() : [];
                SkipSpaces();
                return algorithms switch
                {
                    ["ges"] => (GesHandleVersionKind.GesHash, null),
                    ["sha256"] => (GesHandleVersionKind.Sha256, null),
                    ["sha1"] => (GesHandleVersionKind.Sha1, null),
                    _ => Failed((GesHandleVersionKind.Revision, (GesSchemaTypeSyntax?)null), algorithmOffset, "A hash version is hash(#ges), hash(#sha256) or hash(#sha1).", Code.InvalidHandle)
                };
            }
            default:
                return Failed((GesHandleVersionKind.Revision, (GesSchemaTypeSyntax?)null), offset, "A version kind is 'revision', 'revision max n', 'hash(#ges)', 'hash(#sha256)' or 'hash(#sha1)'.");
        }
    }

    // Whether a clause keyword follows, on this line or after line breaks and comments; the reader stays before it when it does.
    private bool AtClause(string word)
    {
        var start = _position;
        SkipTrivia();
        if (AtWord(word)) return true;
        _position = start;
        return false;
    }

    // Whether a clause of a field or its type follows, on this line or after line breaks and comments; the reader stays before
    // it when it does. The clauses are `max`, `exactly`, `depth`, `covering`, `untrimmed`, `path in`, `name in`, `argument of`,
    // `with roots`, `relative`, `or t (...)`, `or first`, `unless`, `when`, `integer`, `wrapping`, `between`, `step`, `delta`, `optional`,
    // `key`, `block`, `default` and `computed`.
    // On a later line a word before ':' names the next field: no clause is followed by ':', every field name is.
    private bool AtFieldClause(string word, string? second = null)
    {
        var start = _position;
        if (!AtClause(word)) return false;
        if ((_position == start || !ColonFollows(word.Length)) && (second is null || AtWords(word, second)))
        {
            if (_inInterface && word is not ("integer" or "exact" or "calendar" or "optional")) return RefuseClause(false, second is null ? word : word + " " + second);
            return true;
        }

        _position = start;
        return false;
    }

    // Whether ':' follows, after spaces, the word of this length at the reader.
    private bool ColonFollows(int length)
    {
        var end = _position + length;
        while (end < _text.Length && _text[end] is ' ' or '\t') end++;
        return end < _text.Length && _text[end] == ':';
    }

    // The rule an id or part breaks, which the set repeats for a named type.
    internal static string HandleKeyRule(string role)
        => role == "id"
            ? "An id is :Number integer between two literals or constants, :Text max with a number, a :List of scalars with max, a schema of scalars, or a named type of one such alternative."
            : "A part is :Number integer between two literals or constants, :Text max with a number, or a named type of one such alternative.";

    // An id or part: `:Number integer between a and b`, `:Text max n` or a named type, whose single alternative the set checks
    // like these, for an id also a List or a schema; the bounds' values and the List's element are checked on loading.
    private GesSchemaTypeSyntax ReadHandleKey(string role)
    {
        var start = _position;
        if (_position >= _text.Length || _text[_position] != ':') return FailedHere(new GesSchemaTypeSyntax(), "Expected ':'.");
        var type = ReadType();
        var valid = type.Kind switch
        {
            GesSchemaTypeKind.Number => type.Constraints is { Integer: true, Wrapping: false, Lower: not null, Step: null, Delta: null }
                && type.Constraints.Lower.Name.Length == 0 && type.Constraints.Upper!.Name.Length == 0,
            GesSchemaTypeKind.Text => type.Max is not null && !type.Untrimmed,
            GesSchemaTypeKind.Reference => true,
            GesSchemaTypeKind.List => role == "id",
            _ => false
        };
        if (!valid) return Failed(new GesSchemaTypeSyntax(), start, HandleKeyRule(role), Code.InvalidHandle);
        SkipSpaces();
        return type;
    }

    // `projection :Name of :Source [as { name, alias: path.to.field }] [where rule]`: the fields a projection takes, separated
    // like fields, and the rule an entry of a filtered projection meets; at least one of them.
    private GesSchemaDeclarationSyntax ReadProjection(int offset)
    {
        var name = ReadTypeName();
        SkipSpaces();
        ExpectWord("of");
        SkipSpaces();
        var sourceOffset = _position;
        var source = ReadTypeName();
        SkipSpaces();
        var taken = AtWord("as") ? ReadTaken() : null;
        if (taken is not null) SkipSpaces();
        if (_ended || !AtClause("where"))
        {
            if (taken is null) return FailedHere(new GesSchemaDeclarationSyntax(), "Expected 'as' or 'where'.");
            return new GesSchemaDeclarationSyntax { Kind = GesSchemaDeclarationKind.Projection, Name = name, Offset = offset, State = source, StateOffset = sourceOffset, Taken = taken };
        }

        var filterOffset = NextStart();
        ReadWord();
        SkipContinuation();
        _expressionNesting = 0;
        var filter = ReadExpression();
        return new GesSchemaDeclarationSyntax
        {
            Kind = GesSchemaDeclarationKind.Projection,
            Name = name,
            Offset = offset,
            State = source,
            StateOffset = sourceOffset,
            Taken = taken ?? [],
            TakesAll = taken is null,
            Filter = filter,
            FilterOffset = filterOffset
        };
    }

    // `as { name, alias: path.to.field }` of a projection.
    private GesSchemaTakenSyntax[] ReadTaken()
    {
        ExpectWord("as");
        SkipTrivia();
        Expect('{');
        var taken = new List<GesSchemaTakenSyntax>();
        SkipSeparators();
        while (!_failed && !Consume('}'))
        {
            var fieldOffset = NextStart();
            var field = ReadName(GesText.IsFieldName, "field name");
            SkipSpaces();
            var path = new List<string> { field };
            var offsets = new List<int> { fieldOffset };
            if (Consume(':'))
            {
                SkipSpaces();
                path.Clear();
                offsets.Clear();
                do
                {
                    offsets.Add(_position);
                    path.Add(ReadName(GesText.IsFieldName, "field name"));
                }
                while (Consume('.'));
                SkipSpaces();
            }

            EndEntry('}');
            if (_failed)
            {
                if (!NextEntry(fieldOffset, '}', EntryKind.Taken)) break;
                continue;
            }

            taken.Add(new GesSchemaTakenSyntax { Name = field, Path = path.ToArray(), PathOffsets = offsets.ToArray(), Offset = fieldOffset });
            SkipSeparators();
        }

        return taken.ToArray();
    }

    // `@Name` of a handle type, returned without `@`.
    private string ReadHandleName()
    {
        if (!Consume('@')) return FailedHere("", "Expected '@' and a handle type name.");
        return ReadName(GesText.IsTypeName, "handle type name");
    }

    // The `(:P)` of `@Name(:P)`: a handle read through the projection `:P`.
    private string ReadHandleProjection(out int offset)
    {
        Expect('(');
        SkipSpaces();
        offset = _position;
        var projection = ReadTypeName();
        SkipSpaces();
        Expect(')');
        return projection;
    }

    // `party name: type`, a party value of a network: one type without a union, marker or default.
    private GesSchemaPartySyntax ReadParty()
    {
        ReadWord();
        SkipSpaces();
        var offset = _position;
        var name = ReadName(GesText.IsFieldName, "party value name");
        SkipSpaces();
        Expect(':');
        SkipSpaces();
        var type = ReadType();
        SkipSpaces();
        return new GesSchemaPartySyntax { Name = name, Type = type, Offset = offset };
    }

    // `trim text from client`: what the client sends is input, whose white space at the ends of a Text does not count (specs/Network.md#trimmed-text).
    private void ReadTrim()
    {
        ReadWord();
        SkipSpaces();
        ExpectWord("text");
        SkipSpaces();
        ExpectWord("from");
        SkipSpaces();
        if (AtWord("server"))
        {
            FailHere("Only the Texts a client sends are trimmed, 'trim text from client'.");
            return;
        }
        ExpectWord("client");
        SkipSpaces();
    }

    // `visible where rule` after a route that is no owns route, which has no rule.
    private void RejectVisibility()
    {
        if (AtWord("visible")) Fail(_position, "Only an owns route has a visibility rule.", Code.InvalidRoute);
    }

    // `client|server sends|publishes :Root|Message reliable|latest|bulk [at most every value]`,
    // `client|server owns @Handle [as :Projection] clauses`, `client|server owns @Handle { lines }` or
    // `client|server subscribes @Handle[(:Projection)]`; each route and each line of a block stays on one line, only a rule may
    // continue on later lines.
    private GesSchemaRouteSyntax ReadRoute()
    {
        var offset = _position;
        var side = ReadWord();
        if (side is not ("client" or "server")) return Failed(new GesSchemaRouteSyntax(), offset, "A route starts with client or server.");
        SkipSpaces();
        var verbOffset = _position;
        var verb = ReadWord();
        if (verb is "subscribes" or "owns")
        {
            SkipSpaces();
            var handleOffset = _position;
            var handle = ReadHandleName();
            if (verb == "subscribes")
            {
                var projectionOffset = 0;
                var projection = _position < _text.Length && _text[_position] == '(' ? ReadHandleProjection(out projectionOffset) : "";
                SkipSpaces();
                RejectVisibility();
                return new GesSchemaRouteSyntax
                {
                    Server = side == "server",
                    Subscribes = true,
                    Root = handle,
                    RootOffset = handleOffset,
                    Projection = projection,
                    ProjectionOffset = projectionOffset,
                    Offset = offset
                };
            }

            SkipSpaces();
            var block = Consume('{');
            return new GesSchemaRouteSyntax
            {
                Server = side == "server",
                Owns = true,
                Root = handle,
                RootOffset = handleOffset,
                Block = block,
                Lines = block ? ReadOwnsBlock(handle) : [ReadOwnsLine(false)],
                Offset = offset
            };
        }

        if (verb is not ("sends" or "publishes")) return Failed(new GesSchemaRouteSyntax(), verbOffset, "Expected 'sends', 'publishes', 'owns' or 'subscribes'.");
        SkipSpaces();
        var rootOffset = _position;
        var isMessage = _position < _text.Length && _text[_position] != ':';
        var root = isMessage ? ReadName(GesText.IsMessageName, "type name or message name") : ReadTypeName();
        SkipSpaces();
        var classOffset = _position;
        var routeClass = ReadWord() switch
        {
            "reliable" => GesSchemaRouteClass.Reliable,
            "latest" => GesSchemaRouteClass.Latest,
            "bulk" => GesSchemaRouteClass.Bulk,
            _ => Failed(GesSchemaRouteClass.Reliable, classOffset, "Expected 'reliable', 'latest' or 'bulk'.")
        };
        SkipSpaces();
        GesSchemaValueSyntax? rate = null;
        if (AtWord("at"))
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("most");
            SkipSpaces();
            ExpectWord("every");
            SkipSpaces();
            if (_position < _text.Length && GesText.IsAsciiLower(_text[_position])) return FailedHere(new GesSchemaRouteSyntax(), "A rate is a literal or a constant.");
            rate = ReadValue();
            SkipSpaces();
        }

        RejectVisibility();
        return new GesSchemaRouteSyntax { Server = side == "server", Publishes = verb == "publishes", Root = root, IsMessage = isMessage, RootOffset = rootOffset, Class = routeClass, ClassOffset = classOffset, Rate = rate, Offset = offset };
    }

    // The lines of an `owns` block after its `{`, through its `}`; at least one is a view.
    private GesSchemaOwnsLineSyntax[] ReadOwnsBlock(string handle)
    {
        var lines = new List<GesSchemaOwnsLineSyntax>();
        var open = _position - 1;
        var broken = false;
        SkipSeparators();
        while (!_failed && !Consume('}'))
        {
            var start = _position;
            var line = ReadOwnsLine(true);
            EndEntry('}');
            if (_failed)
            {
                broken = true;
                if (!NextEntry(start, '}', EntryKind.OwnsLine)) return lines.ToArray();
                continue;
            }

            lines.Add(line);
            SkipSeparators();
        }

        SkipSpaces();
        if (!broken && !lines.Exists(line => !line.Attached)) return Failed(Array.Empty<GesSchemaOwnsLineSyntax>(), open, $"The block of '@{handle}' has at least one view, 'as @{handle}' or 'as :Projection'.");
        return lines.ToArray();
    }

    // A view or attached type with its clauses, the same in a block and after `owns @Handle`:
    // `as @Handle|:Projection` or `attached @Handle`, then `[sending state] [accepting changes from client|server [where rule]]
    // [visible where rule]`. Without a block the name is optional, `as` names a projection only, and `attached` is no line.
    private GesSchemaOwnsLineSyntax ReadOwnsLine(bool block)
    {
        var offset = _position;
        var attached = block && AtWord("attached");
        var handle = "";
        var projection = "";
        var nameOffset = 0;
        if (attached || AtWord("as"))
        {
            ReadWord();
            SkipSpaces();
            nameOffset = _position;
            if (attached || block && _position < _text.Length && _text[_position] == '@') handle = ReadHandleName();
            else projection = ReadTypeName();
            SkipSpaces();
        }
        else if (block) return FailedHere(new GesSchemaOwnsLineSyntax(), "Expected 'as' or 'attached'.");

        var sending = AtWord("sending");
        if (sending)
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("state");
            SkipSpaces();
        }

        var changesFrom = "";
        var changesOffset = 0;
        GesSchemaExpressionSyntax? changeRule = null;
        var changeRuleOffset = 0;
        if (AtWord("accepting"))
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("changes");
            SkipSpaces();
            ExpectWord("from");
            SkipSpaces();
            changesOffset = _position;
            changesFrom = ReadWord();
            if (changesFrom is not ("client" or "server")) return Failed(new GesSchemaOwnsLineSyntax(), changesOffset, "Expected 'client' or 'server'.");
            SkipSpaces();
            if (AtWord("where"))
            {
                changeRuleOffset = _position;
                changeRule = ReadRule();
            }
        }

        GesSchemaExpressionSyntax? visibility = null;
        var visibilityOffset = 0;
        if (AtWord("visible"))
        {
            visibilityOffset = _position;
            ReadWord();
            SkipSpaces();
            visibility = ReadRule();
        }

        return new GesSchemaOwnsLineSyntax
        {
            Attached = attached,
            Handle = handle,
            Projection = projection,
            NameOffset = nameOffset,
            SendingState = sending,
            ChangesFrom = changesFrom,
            ChangesOffset = changesOffset,
            ChangeRule = changeRule,
            ChangeRuleOffset = changeRuleOffset,
            Visibility = visibility,
            VisibilityOffset = visibilityOffset,
            Offset = offset
        };
    }

    // `where rule` of a network route.
    private GesSchemaExpressionSyntax ReadRule()
    {
        ExpectWord("where");
        SkipContinuation();
        _expressionNesting = 0;
        var rule = ReadExpression();
        SkipSpaces();
        return rule;
    }

    // `let name be value`; a field named let is followed by its colon instead of a name.
    private GesSchemaLetSyntax? ReadLet()
    {
        var offset = _position;
        if (!AtWord("let")) return null;
        ReadWord();
        SkipSpaces();
        if (_position >= _text.Length || !GesText.IsAsciiLower(_text[_position]))
        {
            _position = offset;
            return null;
        }

        var name = ReadName(GesText.IsFieldName, "let name");
        SkipSpaces();
        ExpectWord("be");
        SkipSpaces();
        if (_position < _text.Length && GesText.IsAsciiLower(_text[_position])) return FailedHere((GesSchemaLetSyntax?)null, "A let is a literal or a constant.");
        return new GesSchemaLetSyntax { Name = name, Value = ReadValue(), Offset = offset };
    }

    // `with :Name [all optional] [without (a, b)]`; a field named with is followed by its colon instead of a type name.
    private GesSchemaWithSyntax? ReadWith(int position, int sequence)
    {
        var offset = _position;
        if (!AtWord("with")) return null;
        ReadWord();
        SkipSpaces();
        if (_position == offset + 4 || _position + 1 >= _text.Length || _text[_position] != ':' || !GesText.IsAsciiUpper(_text[_position + 1]))
        {
            _position = offset;
            return null;
        }

        var name = ReadTypeName();
        SkipSpaces();
        var allOptional = false;
        if (AtWord("all"))
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("optional");
            allOptional = true;
            SkipSpaces();
        }

        var without = new List<string>();
        var offsets = new List<int>();
        if (AtWord("without"))
        {
            ReadWord();
            SkipSpaces();
            Expect('(');
            do
            {
                SkipTrivia();
                offsets.Add(_position);
                without.Add(ReadName(GesText.IsFieldName, "field name"));
                SkipTrivia();
            }
            while (Consume(','));
            Expect(')');
        }

        return new GesSchemaWithSyntax { Name = name, AllOptional = allOptional, Without = without.ToArray(), WithoutOffsets = offsets.ToArray(), Position = position, Sequence = sequence, Offset = offset };
    }

    private GesSchemaFieldSyntax ReadField(bool message)
    {
        var offset = _position;
        var unlabeled = false;
        if (message && Consume('_'))
        {
            unlabeled = true;
            SkipSpaces();
        }

        var name = ReadName(GesText.IsFieldName, "field name");
        SkipSpaces();
        Expect(':');
        SkipSpaces();
        var alternatives = ReadUnion();
        SkipSpaces();
        var marker = GesSchemaFieldMarker.None;
        if (AtFieldClause("optional"))
        {
            ReadWord();
            marker = GesSchemaFieldMarker.Optional;
        }
        else if (AtFieldClause("key"))
        {
            ReadWord();
            marker = GesSchemaFieldMarker.Key;
        }

        // `block word`, `block value` or `block body`, only in this slot and never on a message argument or set parameter.
        var block = GesSchemaBlockPart.None;
        var blockOffset = 0;
        SkipSpaces();
        if (!message && AtFieldClause("block"))
        {
            blockOffset = _position;
            ReadWord();
            SkipSpaces();
            block = AtWord("word") ? GesSchemaBlockPart.Word : AtWord("value") ? GesSchemaBlockPart.Value : AtWord("body") ? GesSchemaBlockPart.Body : FailedHere(GesSchemaBlockPart.None, "A block marker is 'block word', 'block value' or 'block body'.");
            ReadWord();
        }

        GesSchemaDefaultSyntax? fallback = null;
        SkipSpaces();
        if (AtFieldClause("computed"))
        {
            if (message) return FailedHere(new GesSchemaFieldSyntax(), "A message argument is not computed.");
            if (block != GesSchemaBlockPart.None) return Failed(new GesSchemaFieldSyntax(), blockOffset, "A computed field is never written in a document, so it takes no block marker.", Code.InvalidBlock);
            ReadWord();
            SkipSpaces();
            ExpectWord("by");
            SkipContinuation();
            _expressionNesting = 0;
            var expression = ReadExpression();
            return new GesSchemaFieldSyntax { Name = name, Alternatives = alternatives, Marker = marker, Computed = expression, Offset = offset };
        }

        if (AtFieldClause("default"))
        {
            var start = _position;
            ReadWord();
            SkipSpaces();
            fallback = ReadDefault(start);
        }

        RefuseClauses();
        return new GesSchemaFieldSyntax { Name = name, Unlabeled = unlabeled, Alternatives = alternatives, Marker = marker, Block = block, BlockOffset = blockOffset, Default = fallback, Offset = offset };
    }

    // A tag, `true`, `false`, a text, a record literal, or a value: a number, a constant, or the name of a let or a sibling field.
    private GesSchemaDefaultSyntax ReadDefault(int offset)
    {
        return _position < _text.Length && _text[_position] == '[' ? ReadRecordDefault(offset, 1) : ReadEntryValue(offset);
    }

    // `[:]`, `[]`, or `[name: value, ...]` with comma-separated entries; comments and line breaks may stand between the tokens.
    private GesSchemaDefaultSyntax ReadRecordDefault(int offset, int depth)
    {
        if (depth > MaximumTypeNesting) return FailedHere(new GesSchemaDefaultSyntax(), $"Record defaults nest at most {MaximumTypeNesting} levels.");
        Expect('[');
        SkipTrivia();
        var entries = new List<GesSchemaRecordEntrySyntax>();
        if (Consume(':'))
        {
            SkipTrivia();
            Expect(']');
            return new GesSchemaDefaultSyntax { Record = [], Offset = offset };
        }

        if (Consume(']')) return new GesSchemaDefaultSyntax { EmptyList = true, Offset = offset };

        do
        {
            SkipTrivia();
            var start = _position;
            var name = ReadName(GesText.IsFieldName, "field name");
            SkipTrivia();
            Expect(':');
            SkipTrivia();
            var value = _position < _text.Length && _text[_position] == '[' ? ReadRecordDefault(_position, depth + 1) : ReadEntryValue(_position);
            entries.Add(new GesSchemaRecordEntrySyntax { Name = name, Value = value, Offset = start });
            SkipTrivia();
        }
        while (Consume(','));
        Expect(']');
        return new GesSchemaDefaultSyntax { Record = entries.ToArray(), Offset = offset };
    }

    private GesSchemaDefaultSyntax ReadEntryValue(int offset)
    {
        if (Consume('#')) return new GesSchemaDefaultSyntax { Tag = ReadName(GesText.IsTagName, "tag name"), Offset = offset };
        if (_position < _text.Length && _text[_position] is '"' or '\'') return new GesSchemaDefaultSyntax { Text = ReadTextLiteral(), Offset = offset };
        foreach (var word in new[] { "true", "false" })
            if (AtWord(word))
            {
                ReadWord();
                return new GesSchemaDefaultSyntax { Boolean = word == "true", Offset = offset };
            }

        return new GesSchemaDefaultSyntax { Value = ReadValue(), Offset = offset };
    }

    // A text literal as GES writes one: single or double quotes, the quote doubled inside, no other escape. A clause stays
    // on one line, so the literal ends on the line where it starts.
    private string ReadTextLiteral()
    {
        var start = _position;
        var text = GesTextLiteralReader.Read(_text, ref _position);
        if (text is null || text.IndexOfAny(['\r', '\n']) >= 0) return Failed("", start, "A text literal ends with its quote on the line where it starts.");
        return text;
    }

    // Alternatives separated by `|`, which may end a line or start the next one; comments and blank lines may stand between.
    private GesSchemaTypeSyntax[] ReadUnion()
    {
        var alternatives = new List<GesSchemaTypeSyntax> { ReadAlternative() };
        SkipSpaces();
        while (ConsumeBar())
        {
            SkipTrivia();
            alternatives.Add(ReadAlternative());
            SkipSpaces();
        }

        return alternatives.ToArray();
    }

    // A `|` on this line, or as the first token of a later line, which continues the union; a field never starts with it.
    private bool ConsumeBar()
    {
        var start = _position;
        SkipTrivia();
        if (Consume('|')) return true;
        _position = start;
        return false;
    }

    // A type with an optional label in front, as in `bind: :Loadout_UnitBind`; a type itself starts with ':'.
    private GesSchemaTypeSyntax ReadAlternative()
    {
        if (_position >= _text.Length || !GesText.IsAsciiLower(_text[_position]) || AtWords("type", "at") || AtWords("value", "of")) return ReadType();
        var offset = _position;
        var label = ReadName(GesText.IsFieldName, "alternative label");
        SkipSpaces();
        Expect(':');
        SkipSpaces();
        var type = ReadType();
        type.Label = label;
        type.LabelOffset = offset;
        return type;
    }

    private GesSchemaTypeSyntax ReadType()
    {
        var type = ReadTypeAndClauses();
        if (AtFieldClause("untrimmed"))
            return FailedHere(new GesSchemaTypeSyntax(), type.Kind == GesSchemaTypeKind.Text ? "'untrimmed' stands once, after 'max' and before 'path in', 'name in' and 'argument of'." : "Only a Text type is untrimmed.");
        if (AtFieldClause("exact") || AtFieldClause("calendar"))
            return Failed(new GesSchemaTypeSyntax(), _position, type.Kind == GesSchemaTypeKind.Duration ? "'exact' or 'calendar' follows ':Duration' directly, once." : "Only a Duration is exact or calendar.", Code.InvalidConstraint);
        RefuseClauses();
        return type;
    }

    private GesSchemaTypeSyntax ReadTypeAndClauses()
    {
        var offset = _position;
        // `type at f` and `value of f`: a value whose type the anchor decides (specs/Schemas.md#dependent-fields).
        foreach (var (first, second, anchor) in new[] { ("type", "at", GesSchemaAnchorKind.TypeAt), ("value", "of", GesSchemaAnchorKind.ValueOf) })
        {
            if (!AtWords(first, second)) continue;
            if (_inInterface) return RefuseClause(new GesSchemaTypeSyntax(), first + " " + second);
            var (anchorName, anchorOffset) = ReadAnchor(first, second);
            return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Dependent, Anchor = anchor, AnchorName = anchorName, AnchorOffset = anchorOffset, Offset = offset };
        }

        if (Consume('@'))
        {
            var handle = ReadName(GesText.IsTypeName, "handle type name");
            var projectionOffset = 0;
            var projection = _position < _text.Length && _text[_position] == '(' ? ReadHandleProjection(out projectionOffset) : "";
            var versioned = Consume('~');
            SkipSpaces();
            RefuseClauses();
            // `in :P [when t (#a, ...)]`: the entry the handle names passes the rule of a filtered projection; `in :P` belongs to
            // the type and stays on its line.
            var within = "";
            var withinOffset = 0;
            if (AtWord("in"))
            {
                ReadWord();
                SkipSpaces();
                withinOffset = _position;
                within = ReadTypeName();
                SkipSpaces();
            }

            var (withinWhen, withinWhenOffset, withinWhenTags) = within.Length > 0 ? ReadWhen() : ("", 0, []);
            return new GesSchemaTypeSyntax
            {
                Kind = GesSchemaTypeKind.Handle,
                Name = handle,
                Versioned = versioned,
                Projection = projection,
                ProjectionOffset = projectionOffset,
                Within = within,
                WithinOffset = withinOffset,
                When = withinWhen,
                WhenOffset = withinWhenOffset,
                WhenTags = withinWhenTags,
                Offset = offset
            };
        }

        Expect(':');
        var name = ReadName(GesText.IsTypeName, "type name");
        SkipSpaces();
        switch (GesSchemaTypeNames.Kind(name))
        {
            case GesSchemaTypeKind.Boolean: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Boolean, Offset = offset };
            case GesSchemaTypeKind.Number: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Number, Offset = offset, Constraints = ReadConstraints() };
            case GesSchemaTypeKind.Percentage: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Percentage, Offset = offset, Constraints = ReadConstraints() };
            case GesSchemaTypeKind.Quantity:
            {
                var unit = ReadUnit(out var free) ?? FailedHere(GesQuantityUnit.UnitNone, "Expected a unit in parentheses.");
                SkipSpaces();
                var kind = unit == GesQuantityUnit.UnitNone && !free ? GesSchemaTypeKind.Number : GesSchemaTypeKind.Quantity;
                return new GesSchemaTypeSyntax { Kind = kind, Unit = unit, FreeUnit = free, Offset = offset, Constraints = ReadConstraints() };
            }
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
            case GesSchemaTypeKind.Box:
            case GesSchemaTypeKind.Poly:
            case GesSchemaTypeKind.Disc:
                return ReadSpatial(GesSchemaTypeNames.Kind(name)!.Value, offset);
            case GesSchemaTypeKind.Tag:
            {
                var tags = _position < _text.Length && _text[_position] == '(' ? ReadTagSet() : null;
                var tagMax = tags is null ? ReadMax() : (null, "", 0);
                // An open Tag may name an entry of a keyed List: `:Tag max 32 name in f` or `name in h.l`.
                var (tagAnchor, tagAnchorOffset) = tags is null && AtFieldClause("name", "in") ? ReadAnchor("name", "in") : ("", 0);
                var tagList = tagAnchor.Length > 0 && ReadEntryList() is var (tagEntry, tagEntryOffset) ? new GesSchemaEntryListSyntax { List = tagEntry, ListOffset = tagEntryOffset } : null;
                var tagFirst = tagAnchor.Length > 0 && ReadOrFirst();
                var (tagWhen, tagWhenOffset, tagWhenTags) = tagAnchor.Length > 0 ? ReadWhen() : ("", 0, []);
                return new GesSchemaTypeSyntax
                {
                    Kind = GesSchemaTypeKind.Tag,
                    Tags = tags,
                    Max = tagMax.Value,
                    MaxName = tagMax.Name,
                    MaxOffset = tagMax.Offset,
                    Anchor = tagAnchor.Length > 0 ? GesSchemaAnchorKind.Name : GesSchemaAnchorKind.None,
                    AnchorName = tagAnchor,
                    AnchorOffset = tagAnchorOffset,
                    OrFirst = tagFirst,
                    When = tagWhen,
                    WhenOffset = tagWhenOffset,
                    WhenTags = tagWhenTags,
                    EntryList = tagList,
                    Offset = offset
                };
            }
            case GesSchemaTypeKind.Flags:
                return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Flags, Tags = ReadTagSet(), Offset = offset };
            case GesSchemaTypeKind.Text:
                return ReadText(offset);
            case GesSchemaTypeKind.Bytes:
            {
                var max = ReadMax();
                return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Bytes, Max = max.Value, MaxName = max.Name, MaxOffset = max.Offset, Offset = offset };
            }
            case GesSchemaTypeKind.List:
            {
                GesSchemaTypeSyntax[]? element = null;
                (long? Value, string Name, int Offset) max = (null, "", 0);
                var exact = false;
                if (Consume('('))
                {
                    // Every pass over a type recurses, so its nesting has a limit below any stack.
                    if (++_typeNesting > MaximumTypeNesting) return Failed(new GesSchemaTypeSyntax(), offset, $"List types nest at most {MaximumTypeNesting} levels.", Code.Cycle);
                    SkipTrivia();
                    element = ReadUnion();
                    SkipTrivia();
                    Expect(')');
                    _typeNesting--;
                    SkipSpaces();
                    // `exactly n` fixes the length where `max n` bounds it (specs/Schemas.md#fixed-lists).
                    exact = AtFieldClause("exactly");
                    max = ReadMax(exact ? "exactly" : "max");
                }

                var depth = 0;
                var depthOffset = 0;
                if (element is not null && AtFieldClause("depth"))
                {
                    depthOffset = _position;
                    ReadWord();
                    SkipSpaces();
                    var start = _position;
                    var written = ReadInteger();
                    if (written is not (>= 1 and <= 999)) return Failed(new GesSchemaTypeSyntax(), start, "Expected a depth from 1 to 999.");
                    depth = (int)written.Value;
                    SkipSpaces();
                }

                var (covering, coveringOffset) = element is not null && AtFieldClause("covering") ? ReadAnchor("covering", null) : ("", 0);
                var (list, listFirst) = covering.Length > 0 ? ReadCoveredList() : (null, false);
                var (listWhen, listWhenOffset, listWhenTags) = list is not null ? ReadWhen() : ("", 0, []);
                return new GesSchemaTypeSyntax
                {
                    Kind = GesSchemaTypeKind.List,
                    Element = element,
                    Max = max.Value,
                    MaxName = max.Name,
                    MaxOffset = max.Offset,
                    Exact = exact,
                    Depth = depth,
                    DepthOffset = depthOffset,
                    Anchor = covering.Length > 0 ? GesSchemaAnchorKind.Covering : GesSchemaAnchorKind.None,
                    AnchorName = covering,
                    AnchorOffset = coveringOffset,
                    EntryList = list,
                    OrFirst = listFirst,
                    When = listWhen,
                    WhenOffset = listWhenOffset,
                    WhenTags = listWhenTags,
                    Offset = offset
                };
            }
            case GesSchemaTypeKind.Map:
            {
                if (!Consume('(')) return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Map, Offset = offset };
                // `:Map(@Name → T) max n`: a Map from handles of one type to values of the union T.
                if (++_typeNesting > MaximumTypeNesting) return Failed(new GesSchemaTypeSyntax(), offset, $"Map types nest at most {MaximumTypeNesting} levels.", Code.Cycle);
                SkipTrivia();
                var keyOffset = _position;
                if (_position >= _text.Length || _text[_position] != '@') return Failed(new GesSchemaTypeSyntax(), keyOffset, "A Map key is one handle type.", Code.InvalidHandle);
                var key = ReadType();
                if (key.Versioned) return Failed(new GesSchemaTypeSyntax(), keyOffset, "A Map key is a handle type without '~'.", Code.InvalidHandle);
                if (key.Projection.Length > 0) return Failed(new GesSchemaTypeSyntax(), key.ProjectionOffset, "A Map key is a handle type without a projection.", Code.InvalidProjection);
                if (key.Within.Length > 0) return Failed(new GesSchemaTypeSyntax(), key.WithinOffset, "A Map key is a handle type without 'in'.", Code.InvalidProjection);
                SkipTrivia();
                if (!Consume('→'))
                {
                    if (!(Consume('-') && Consume('>'))) return FailedHere(new GesSchemaTypeSyntax(), "Expected '→' or '->'.");
                }

                SkipTrivia();
                var values = ReadUnion();
                SkipTrivia();
                Expect(')');
                _typeNesting--;
                SkipSpaces();
                var max = ReadMax();
                return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Map, Key = key.Name, KeyOffset = keyOffset, Element = values, Max = max.Value, MaxName = max.Name, MaxOffset = max.Offset, Offset = offset };
            }
            case GesSchemaTypeKind.Range: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Range, Offset = offset };
            case GesSchemaTypeKind.Series: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Series, Offset = offset };
            case GesSchemaTypeKind.Dice:
            {
                var max = ReadMax();
                return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Dice, Max = max.Value, MaxName = max.Name, MaxOffset = max.Offset, Constraints = ReadConstraints(), Offset = offset };
            }
            case GesSchemaTypeKind.Message: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Message, Offset = offset };
            case GesSchemaTypeKind.Handler:
            {
                RefuseClauses();
                var (set, setOffset) = AtWord("in") ? ReadAnchor("in", null) : ("", 0);
                return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Handler, Anchor = set.Length > 0 ? GesSchemaAnchorKind.Handler : GesSchemaAnchorKind.None, AnchorName = set, AnchorOffset = setOffset, Offset = offset };
            }
            case GesSchemaTypeKind.HandlerSet: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.HandlerSet, Offset = offset };
            case GesSchemaTypeKind.Type: return ReadTypeBound(offset);
            case GesSchemaTypeKind.Nothing: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Nothing, Offset = offset };
            case GesSchemaTypeKind.Failure: return ReadFailure(offset);
            case { } temporal when GesSchemaTypeNames.IsTemporal(temporal): return ReadTemporal(temporal, offset);
            default: return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Reference, Name = name, Offset = offset };
        }
    }

    // `:Failure`, `:Failure(#a, #b)` and each with `with :Details`, which belongs to the type and stays on its line, since a line that
    // starts with `with :Name` takes fields (specs/Schemas.md#failures).
    private GesSchemaTypeSyntax ReadFailure(int offset)
    {
        var tags = _position < _text.Length && _text[_position] == '(' ? ReadTagSet() : null;
        SkipSpaces();
        if (!AtWord("with")) return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Failure, Tags = tags, Offset = offset };
        ReadWord();
        SkipSpaces();
        var detailsOffset = _position;
        var details = ReadTypeName();
        SkipSpaces();
        return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Failure, Tags = tags, Details = details, DetailsOffset = detailsOffset, Offset = offset };
    }

    // A date and time type: `:Duration exact` or `:Duration calendar`, then only `between 'from' and 'to'` with ISO text bounds
    // (specs/Schemas.md#date-and-time); a bound that is no text is the set's error.
    private GesSchemaTypeSyntax ReadTemporal(GesSchemaTypeKind kind, int offset)
    {
        var form = GesSchemaDurationForm.Full;
        if (kind == GesSchemaTypeKind.Duration && (AtFieldClause("exact") || AtFieldClause("calendar")))
        {
            form = ReadWord() == "exact" ? GesSchemaDurationForm.Exact : GesSchemaDurationForm.Calendar;
            SkipSpaces();
        }

        RefuseNumberClauses();
        GesSchemaValueSyntax? lower = null;
        GesSchemaValueSyntax? upper = null;
        if (AtFieldClause("between"))
        {
            ReadWord();
            SkipSpaces();
            lower = ReadTemporalBound();
            SkipSpaces();
            ExpectWord("and");
            SkipSpaces();
            upper = ReadTemporalBound();
            SkipSpaces();
            RefuseNumberClauses();
        }

        return new GesSchemaTypeSyntax { Kind = kind, DurationForm = form, Constraints = new GesSchemaConstraintsSyntax { Lower = lower, Upper = upper }, Offset = offset };
    }

    private void RefuseNumberClauses()
    {
        foreach (var word in new[] { "integer", "wrapping", "step", "delta" })
            if (AtFieldClause(word)) Fail(_position, "A date and time type takes only a range: between 'from' and 'to'.", Code.InvalidConstraint);
    }

    // A quoted ISO text, or any other value, which the set refuses as a bound of a date and time type.
    private GesSchemaValueSyntax ReadTemporalBound()
    {
        var offset = _position;
        if (_position >= _text.Length || _text[_position] is not ('"' or '\'')) return ReadValue();
        var text = ReadTextLiteral();
        return new GesSchemaValueSyntax { Quoted = text, Text = _text.Substring(offset, _position - offset), Offset = offset };
    }

    // `:Type`, `:Type handle`, `:Type schema`, `:Type named`, `:Type of @Name` or `:Type of :Name`; the set decides whether
    // `:Name` is a schema or a named type.
    private GesSchemaTypeSyntax ReadTypeBound(int offset)
    {
        if (AtWord("handle") || AtWord("schema") || AtWord("named"))
        {
            var bound = ReadWord() switch { "handle" => GesSchemaTypeBound.Handle, "schema" => GesSchemaTypeBound.Schema, _ => GesSchemaTypeBound.Named };
            SkipSpaces();
            return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Type, Bound = bound, Offset = offset };
        }

        if (!AtWord("of")) return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Type, Offset = offset };
        ReadWord();
        SkipSpaces();
        var nameOffset = _position;
        var handle = Consume('@');
        if (!handle && !Consume(':')) return FailedHere(new GesSchemaTypeSyntax(), "Expected '@Name' or ':Name'.");
        var name = ReadName(GesText.IsTypeName, handle ? "handle type name" : "type name");
        SkipSpaces();
        return new GesSchemaTypeSyntax
        {
            Kind = GesSchemaTypeKind.Type,
            Bound = handle ? GesSchemaTypeBound.Handle : GesSchemaTypeBound.Schema,
            BoundName = name,
            BoundOffset = nameOffset,
            Offset = offset
        };
    }

    // `:Text max n [untrimmed]` with at most one anchor: `path in f [with roots r, s] [relative [to [enclosing] g]]`,
    // `name in f [or first] [when t (#a, ...)]`, with `f` or `h.l`, or `argument of f`.
    private GesSchemaTypeSyntax ReadText(int offset)
    {
        var max = ReadMax();
        var untrimmed = AtFieldClause("untrimmed");
        if (untrimmed)
        {
            ReadWord();
            SkipSpaces();
        }

        var anchor = AtFieldClause("path", "in") ? GesSchemaAnchorKind.Path
            : AtFieldClause("name", "in") ? GesSchemaAnchorKind.Name
            : AtFieldClause("argument", "of") ? GesSchemaAnchorKind.Argument
            : GesSchemaAnchorKind.None;
        if (anchor == GesSchemaAnchorKind.None)
            return new GesSchemaTypeSyntax { Kind = GesSchemaTypeKind.Text, Max = max.Value, MaxName = max.Name, MaxOffset = max.Offset, Untrimmed = untrimmed, Offset = offset };
        var first = ReadWord();
        var (name, nameOffset) = ReadAnchor(first, first == "argument" ? "of" : "in");
        var roots = new List<string>();
        var rootOffsets = new List<int>();
        var relative = false;
        var (relativeTo, relativeToOffset) = ("", 0);
        var (enclosing, enclosingOffset) = ("", 0);
        var (enclosingTag, enclosingTagOffset) = ("", 0);
        GesSchemaTagStartSyntax[] tagStarts = [];
        if (anchor == GesSchemaAnchorKind.Path)
        {
            if (AtFieldClause("with", "roots"))
            {
                ReadWord();
                SkipSpaces();
                ExpectWord("roots");
                do
                {
                    SkipSpaces();
                    rootOffsets.Add(_position);
                    roots.Add(ReadName(GesText.IsFieldName, "root field name"));
                    SkipSpaces();
                }
                while (Consume(','));
            }

            if (AtFieldClause("relative"))
            {
                ReadWord();
                SkipSpaces();
                relative = true;
                if (AtWord("to"))
                {
                    ReadWord();
                    SkipSpaces();
                    // `enclosing` after `to` always starts the enclosing form.
                    if (AtWord("enclosing")) (enclosing, enclosingOffset) = ReadAnchor("enclosing", null);
                    else (relativeTo, relativeToOffset) = ReadAnchor("to", null);
                }
            }

            // `or t (#a: :A, ...)` after `relative to enclosing g`: an enclosing record whose Tag t holds a listed tag starts
            // the path at the listed type.
            if (enclosing.Length > 0 && AtFieldClause("or")) (enclosingTag, enclosingTagOffset, tagStarts) = ReadTagStarts();
        }

        var list = anchor == GesSchemaAnchorKind.Name && ReadEntryList() is var (entryList, entryListOffset) ? new GesSchemaEntryListSyntax { List = entryList, ListOffset = entryListOffset } : null;
        var orFirst = anchor == GesSchemaAnchorKind.Name && ReadOrFirst();
        var (when, whenOffset, whenTags) = anchor == GesSchemaAnchorKind.Name ? ReadWhen() : ("", 0, []);
        return new GesSchemaTypeSyntax
        {
            Kind = GesSchemaTypeKind.Text,
            Max = max.Value,
            MaxName = max.Name,
            MaxOffset = max.Offset,
            Untrimmed = untrimmed,
            Anchor = anchor,
            AnchorName = name,
            AnchorOffset = nameOffset,
            Roots = roots.ToArray(),
            RootOffsets = rootOffsets.ToArray(),
            Relative = relative,
            RelativeTo = relativeTo,
            RelativeToOffset = relativeToOffset,
            Enclosing = enclosing,
            EnclosingOffset = enclosingOffset,
            EnclosingTag = enclosingTag,
            EnclosingTagOffset = enclosingTagOffset,
            TagStarts = tagStarts,
            OrFirst = orFirst,
            When = when,
            WhenOffset = whenOffset,
            WhenTags = whenTags,
            EntryList = list,
            Offset = offset
        };
    }

    // `.l` directly after the anchor `h`: a List in the entry that the handle field h names; null without it.
    private (string List, int Offset)? ReadEntryList()
    {
        if (_position >= _text.Length || _text[_position] != '.' || _position == 0 || _text[_position - 1] is ' ' or '\t') return null;
        _position++;
        var offset = _position;
        var list = ReadName(GesText.IsFieldName, "field name");
        SkipSpaces();
        return (list, offset);
    }

    // `.l by n` or `.l by t (#a: n, ...)`, `[or first] [unless b]` after `covering h`; null after `covering f`, which takes no
    // further clause.
    private (GesSchemaEntryListSyntax? List, bool OrFirst) ReadCoveredList()
    {
        if (ReadEntryList() is not var (list, listOffset)) return (null, false);
        if (!AtWord("by")) return FailedHere(((GesSchemaEntryListSyntax?)null, false), "Expected 'by'.");
        var (by, byOffset) = ReadAnchor("by", null);
        var tags = new List<GesSchemaByTagSyntax>();
        if (Consume('('))
        {
            do
            {
                SkipTrivia();
                var offset = _position;
                Expect('#');
                var tag = ReadName(GesText.IsTagName, "tag name");
                SkipSpaces();
                Expect(':');
                SkipSpaces();
                var fieldOffset = _position;
                tags.Add(new GesSchemaByTagSyntax(tag, offset, ReadName(GesText.IsFieldName, "field name"), fieldOffset));
                SkipTrivia();
            }
            while (Consume(','));
            Expect(')');
            SkipSpaces();
        }

        var orFirst = ReadOrFirst();
        var (unless, unlessOffset) = AtFieldClause("unless") ? ReadAnchor("unless", null) : ("", 0);
        return (new GesSchemaEntryListSyntax
        {
            List = list,
            ListOffset = listOffset,
            By = by,
            ByOffset = byOffset,
            ByTags = tags.ToArray(),
            Unless = unless,
            UnlessOffset = unlessOffset
        }, orFirst);
    }

    // `or first` after an anchor: a value left out stands for the first name.
    private bool ReadOrFirst()
    {
        if (!AtFieldClause("or", "first")) return false;
        ReadWord();
        SkipSpaces();
        ReadWord();
        SkipSpaces();
        return true;
    }

    // `when t (#a, #b)` after an anchor: the Tag field t of the own record and the tags that make the anchor apply.
    private (string Tag, int Offset, GesSchemaWhenTagSyntax[] Tags) ReadWhen()
    {
        if (!AtFieldClause("when")) return ("", 0, []);
        var (tag, tagOffset) = ReadAnchor("when", null);
        Expect('(');
        var tags = new List<GesSchemaWhenTagSyntax>();
        do
        {
            SkipTrivia();
            var offset = _position;
            Expect('#');
            tags.Add(new GesSchemaWhenTagSyntax(ReadName(GesText.IsTagName, "tag name"), offset));
            SkipTrivia();
        }
        while (Consume(','));
        Expect(')');
        SkipSpaces();
        return (tag, tagOffset, tags.ToArray());
    }

    // `or t (#a: :A, #b: :B)`: the Tag field t and one or more pairs of a tag and the type it starts a path at.
    private (string Tag, int Offset, GesSchemaTagStartSyntax[] Starts) ReadTagStarts()
    {
        var (tag, tagOffset) = ReadAnchor("or", null);
        Expect('(');
        var starts = new List<GesSchemaTagStartSyntax>();
        do
        {
            SkipTrivia();
            var offset = _position;
            Expect('#');
            var name = ReadName(GesText.IsTagName, "tag name");
            SkipSpaces();
            Expect(':');
            SkipSpaces();
            if (++_typeNesting > MaximumTypeNesting) return Failed((tag, tagOffset, Array.Empty<GesSchemaTagStartSyntax>()), offset, $"Types nest at most {MaximumTypeNesting} levels.", Code.Cycle);
            var type = ReadType();
            _typeNesting--;
            starts.Add(new GesSchemaTagStartSyntax { Tag = name, Offset = offset, Type = type });
            SkipTrivia();
        }
        while (Consume(','));
        Expect(')');
        SkipSpaces();
        return (tag, tagOffset, starts.ToArray());
    }

    // Reads `first [second] name`, where the reader stands at `first` or just after it, and returns the field name it ends with.
    private (string Name, int Offset) ReadAnchor(string first, string? second)
    {
        if (AtWord(first)) ReadWord();
        SkipSpaces();
        if (second is not null)
        {
            ExpectWord(second);
            SkipSpaces();
        }

        var offset = _position;
        var name = ReadName(GesText.IsFieldName, "field name");
        SkipSpaces();
        return (name, offset);
    }

    // Whether the reader stands at the word `first`, followed by spaces and the word `second`.
    private bool AtWords(string first, string second)
    {
        if (!AtWord(first)) return false;
        var position = _position + first.Length;
        if (position >= _text.Length || _text[position] is not (' ' or '\t')) return false;
        while (position < _text.Length && _text[position] is ' ' or '\t') position++;
        var start = _position;
        _position = position;
        var at = AtWord(second);
        _position = start;
        return at;
    }

    private GesSchemaTypeSyntax ReadSpatial(GesSchemaTypeKind kind, int offset)
    {
        var free = false;
        var unit = _position < _text.Length && _text[_position] == '(' ? ReadUnit(out free) : GesQuantityUnit.UnitNone;
        SkipSpaces();
        // A polygon lies in the plane z = 0, so it has a count and only the axes x and y; a disc lies there too and has a radius.
        var max = kind == GesSchemaTypeKind.Poly ? ReadMax() : (null, "", 0);
        GesSchemaAxisSyntax[]? axes = null;
        if (_inInterface && _position < _text.Length && _text[_position] == '{') return RefuseClause(new GesSchemaTypeSyntax(), "{");
        if (Consume('{'))
        {
            var list = new List<GesSchemaAxisSyntax>();
            SkipSeparators();
            while (!_failed && !Consume('}'))
            {
                var axisOffset = _position;
                var axis = ReadWord();
                if (kind switch { GesSchemaTypeKind.Poly => axis is not ("x" or "y"), GesSchemaTypeKind.Disc => axis is not ("x" or "y" or "radius"), _ => axis is not ("x" or "y" or "z") })
                    return Failed(new GesSchemaTypeSyntax(), axisOffset, kind switch
                    {
                        GesSchemaTypeKind.Poly => "Expected the axis x or y of a Poly.",
                        GesSchemaTypeKind.Disc => "Expected the axis x or y or the radius of a Disc.",
                        _ => "Expected the axis x, y or z."
                    });
                SkipSpaces();
                list.Add(new GesSchemaAxisSyntax { Axis = axis, Offset = axisOffset, Constraints = ReadConstraints() });
                EndEntry('}');
                SkipSeparators();
            }

            if (list.Count == 0) return Failed(new GesSchemaTypeSyntax(), offset, "An axis block names at least one axis.");
            axes = list.ToArray();
        }

        return new GesSchemaTypeSyntax { Kind = kind, Unit = unit ?? GesQuantityUnit.UnitNone, FreeUnit = free, Axes = axes, Max = max.Value, MaxName = max.Name, MaxOffset = max.Offset, Offset = offset };
    }

    // A unit in parentheses, or the word `unit` for any one unit, which only an extension or external type writes.
    private GesQuantityUnit? ReadUnit(out bool free)
    {
        free = false;
        if (!Consume('(')) return null;
        var start = _position;
        // A unit such as `J/(kg·K)` nests parentheses; the closing one at depth zero ends it.
        var end = start;
        for (var depth = 0; end < _text.Length && _text[end] is not ('\r' or '\n') && (_text[end] != ')' || depth > 0); end++)
            depth += _text[end] == '(' ? 1 : _text[end] == ')' ? -1 : 0;
        if (end == _text.Length || _text[end] != ')') return Failed((GesQuantityUnit?)null, start, "Expected ')'.");
        var builder = new System.Text.StringBuilder();
        for (var index = start; index < end; index++)
            if (_text[index] is not (' ' or '\t')) builder.Append(_text[index] switch { '÷' => '/', '×' or '⋅' => '*', var other => other });
        _position = end + 1;
        var name = builder.ToString();
        if (name == "unit")
        {
            if (!_inInterface) return Failed((GesQuantityUnit?)null, start, "'unit' stands for any one unit only in an extension or external type; a field names its unit.", Code.InvalidConstraint);
            free = true;
            return GesQuantityUnit.UnitNone;
        }

        return GesQuantityUnits.ParseQuantityName(name) ?? Failed((GesQuantityUnit?)null, start, "A type names a base unit; a prefixed spelling such as kN is only for literals.");
    }

    // A whole number, or the name of a let that holds one.
    private (long? Value, string Name, int Offset) ReadMax(string keyword = "max")
    {
        if (!AtFieldClause(keyword)) return (null, "", 0);
        ReadWord();
        SkipSpaces();
        if (_position < _text.Length && GesText.IsAsciiLower(_text[_position]))
        {
            var nameOffset = _position;
            var name = ReadName(GesText.IsFieldName, "let name");
            SkipSpaces();
            return (null, name, nameOffset);
        }

        // A whole number below 10^12, decimal without a leading zero or hexadecimal, as in `max 10_000` or `max 0x400`.
        var start = _position;
        var value = ReadInteger();
        if (value is not (>= 0 and < MaximumWholeNumber)) return Failed(((long?)null, "", start), start, "Expected a whole number.");
        SkipSpaces();
        return (value, "", start);
    }

    // An unsigned integer token of the number grammar: decimal digits, or `0x` and hexadecimal digits, a single `_` between
    // two digits. The number reader gives its value; a decimal integer has no leading zero. Null without such a token.
    private long? ReadInteger()
    {
        var start = _position;
        var hexadecimal = start + 1 < _text.Length && _text[start] == '0' && _text[start + 1] == 'x';
        var end = hexadecimal ? start + 2 : start;
        while (end < _text.Length && (IsIntegerDigit(_text[end], hexadecimal) || (_text[end] == '_' && end > start && end + 1 < _text.Length && IsIntegerDigit(_text[end + 1], hexadecimal)))) end++;
        if (end == start) return null;
        var number = GesNumberLiteral.Read(_text, start, end - start, allowGrouping: false);
        if (number.Kind != GesNumberLiteralKind.Integer || (!hexadecimal && _text[start] == '0' && end - start > 1)) return null;
        _position = end;
        return number.IntegerValue;
    }

    private static bool IsIntegerDigit(char c, bool hexadecimal) => hexadecimal ? GesNumberLiteral.HexDigit(c) >= 0 : c is >= '0' and <= '9';

    private string[] ReadTagSet()
    {
        Expect('(');
        var tags = new List<string>();
        do
        {
            SkipTrivia();
            Expect('#');
            tags.Add(ReadName(GesText.IsTagName, "tag name"));
            SkipTrivia();
        }
        while (Consume(','));
        Expect(')');
        return tags.ToArray();
    }

    private GesSchemaConstraintsSyntax ReadConstraints()
    {
        var integer = false;
        var wrapping = false;
        GesSchemaValueSyntax? lower = null;
        GesSchemaValueSyntax? upper = null;
        GesSchemaValueSyntax? step = null;
        GesSchemaValueSyntax? delta = null;
        if (AtFieldClause("integer"))
        {
            ReadWord();
            integer = true;
            SkipSpaces();
        }

        if (AtFieldClause("wrapping") || AtFieldClause("between"))
        {
            if (AtWord("wrapping"))
            {
                ReadWord();
                wrapping = true;
                SkipSpaces();
            }

            ExpectWord("between");
            SkipSpaces();
            lower = ReadValue();
            SkipSpaces();
            ExpectWord("and");
            SkipSpaces();
            upper = ReadValue();
            SkipSpaces();
        }

        if (AtFieldClause("step"))
        {
            ReadWord();
            SkipSpaces();
            step = ReadValue();
            SkipSpaces();
        }

        if (AtFieldClause("delta"))
        {
            ReadWord();
            SkipSpaces();
            ExpectWord("within");
            SkipSpaces();
            delta = ReadValue();
            SkipSpaces();
        }

        return new GesSchemaConstraintsSyntax { Integer = integer, Wrapping = wrapping, Lower = lower, Upper = upper, Step = step, Delta = delta };
    }

    // A literal, a constant, or the name of a let or parameter.
    private GesSchemaValueSyntax ReadValue()
    {
        var offset = _position;
        if (Consume('$')) return new GesSchemaValueSyntax { Constant = ReadName(GesText.IsConstantName, "constant name"), Offset = offset };
        if (_position < _text.Length && GesText.IsAsciiLower(_text[_position])) return new GesSchemaValueSyntax { Name = ReadName(GesText.IsFieldName, "name"), Offset = offset };
        return ReadLiteral();
    }

    // A number with its suffix. The value stays an exact decimal, since quantization and the hash depend on it.
    private GesSchemaValueSyntax ReadLiteral()
    {
        var offset = _position;
        var end = LiteralEnd(offset, expression: false);
        if (end == offset) return FailedHere(new GesSchemaValueSyntax(), "Expected a number.");
        if (GesSchemaLiterals.Read(_text, offset, end) is not { } value) return Failed(new GesSchemaValueSyntax(), offset, "Expected an exact finite number with a unit known to literals.");
        _position = end;
        return new GesSchemaValueSyntax { Value = value.Value, Unit = value.Unit, IsPercent = value.IsPercent, Text = _text.Substring(offset, end - offset), Offset = offset };
    }

    // The end of a literal from `start`. A parenthesized unit part after `/`, as in `3J/(kg·K)`, belongs to the literal; in an
    // expression a `*` between letters also continues it, as in `5N*m`, and reading falls back to a shorter literal before it.
    private int LiteralEnd(int start, bool expression)
    {
        var end = start;
        while (end < _text.Length)
        {
            var c = _text[end];
            if (c == '(' && end > start && _text[end - 1] == '/')
            {
                var close = end + 1;
                var depth = 1;
                for (; close < _text.Length && depth > 0 && _text[close] is not (' ' or '\t' or '\r' or '\n'); close++)
                    depth += _text[close] switch { '(' => 1, ')' => -1, _ => 0 };
                if (depth != 0) break;
                end = close;
                continue;
            }

            if (expression ? IsExpressionLiteralEnd(start, end) && !(c == '*' && end > start && _text[end - 1] is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')) : IsLiteralEnd(end)) break;
            end++;
        }

        return end;
    }

    private bool IsLiteralEnd(int index)
    {
        var c = _text[index];
        return c is ' ' or '\t' or '\r' or '\n' or ',' or '(' or ')' or '{' or '}' or '[' or ']' or '|' or '#' || (c == '/' && index + 1 < _text.Length && _text[index + 1] == '/');
    }

    private void EndEntry(char closing)
    {
        SkipSpacesAndComments();
        if (_position == _text.Length)
        {
            FailHere("Expected '" + closing + "'.");
            return;
        }
        if (_text[_position] is ',' or '\r' or '\n' || _text[_position] == closing) return;
        FailHere("Expected a comma, a line break or '" + closing + "'.");
    }

    private void SkipSeparators()
    {
        SkipTrivia();
        while (Consume(',')) SkipTrivia();
    }

    private void SkipSpaces()
    {
        while (_position < _text.Length && _text[_position] is ' ' or '\t') _position++;
    }

    private void SkipSpacesAndComments()
    {
        SkipSpaces();
        if (AtComment) while (_position < _text.Length && _text[_position] is not ('\r' or '\n')) _position++;
    }

    private void SkipTrivia()
    {
        while (_position < _text.Length)
        {
            if (_text[_position] is ' ' or '\t' or '\r' or '\n') _position++;
            else if (AtComment) while (_position < _text.Length && _text[_position] is not ('\r' or '\n')) _position++;
            else return;
        }
    }

    private bool AtComment => _position + 1 < _text.Length && _text[_position] == '/' && _text[_position + 1] == '/';

    private bool Consume(char c)
    {
        if (_position >= _text.Length || _text[_position] != c) return false;
        _position++;
        return true;
    }

    private void Expect(char c)
    {
        if (!Consume(c)) FailHere("Expected '" + c + "'.");
    }

    private bool AtWord(string word)
    {
        if (string.CompareOrdinal(_text, _position, word, 0, word.Length) != 0) return false;
        var end = _position + word.Length;
        return end == _text.Length || !IsNameCharacter(_text[end]);
    }

    private void ExpectWord(string word)
    {
        if (!AtWord(word))
        {
            FailHere("Expected '" + word + "'.");
            return;
        }
        _position += word.Length;
    }

    private string ReadWord()
    {
        var start = _position;
        while (_position < _text.Length && IsNameCharacter(_text[_position])) _position++;
        return _text.Substring(start, _position - start);
    }

    private string ReadTypeName()
    {
        SkipSpaces();
        Expect(':');
        return ReadName(GesText.IsTypeName, "type name");
    }

    private string ReadName(Func<string, bool> valid, string description)
    {
        var start = _position;
        var name = ReadWord();
        if (name.Length > 0 && GesText.IsAsciiUpper(name[0]))
        {
            var end = GesText.UpperNameEnd(_text, _position);
            if (end != _position)
            {
                _position = end;
                name = _text.Substring(start, end - start);
            }
        }
        if (!valid(name)) return Failed("", start, "Expected a " + description + ".");
        if (_nameEnd < 0) (_name, _nameEnd) = (name, _position);
        return name;
    }

    private static bool IsNameCharacter(char c) => GesText.IsAsciiLetter(c) || c is >= '0' and <= '9';

    private void FailHere(string message) => Fail(_position, message);

    private T FailedHere<T>(T result, string message) => Failed(result, _position, message);

    // Notes the error and gives `result` for the value that could not be read.
    private T Failed<T>(T result, int offset, string message, string code = Code.Syntax, int? resume = null)
    {
        Fail(offset, message, code, resume);
        return result;
    }

    // Notes the error and leaves the rest of the text unread, until NextEntry or NextDeclaration goes on. `resume` is where the next entry may
    // begin: behind an entry that was read whole and then refused, else at the error.
    private void Fail(int offset, string message, string code = Code.Syntax, int? resume = null)
    {
        if (!_failed) _failure = (offset, code, message, resume ?? offset);
        _failed = true;
        _position = _text.Length;
    }
}

/// <summary>Reads schema literals exactly, with the number grammar and spelling table of GES literals.</summary>
internal static class GesSchemaLiterals
{
    private const long MaximumExponent = 9999;

    internal readonly struct Literal(GesSchemaDecimal value, GesQuantityUnit unit, bool isPercent)
    {
        internal GesSchemaDecimal Value { get; } = value;

        internal GesQuantityUnit Unit { get; } = unit;

        internal bool IsPercent { get; } = isPercent;
    }

    // A literal has no surrounding spaces and no digit grouping. NaN, Infinity, an exponent beyond four digits and digits
    // too exact for Int64 are no exact schema value; a hexadecimal literal is an integer.
    internal static Literal? Read(string text, int start, int end)
    {
        if (start == end || text[start] is ' ' or '\t' || text[end - 1] is ' ' or '\t') return null;
        GesNumberLiteral.Scan(text, start, end - start, allowGrouping: false, out var token);
        if (token.Exponent is > MaximumExponent or < -MaximumExponent || !GesNumberLiteral.TryExact(text, in token, out var significand, out var exponent)) return null;
        return new Literal(new GesSchemaDecimal(significand, exponent), token.Unit, token.Percent);
    }
}
