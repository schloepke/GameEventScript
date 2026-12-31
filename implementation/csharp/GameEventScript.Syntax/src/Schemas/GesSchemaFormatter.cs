// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

// Prints schema source in the recommended layout. Literals keep their spelling; comments and layout are dropped.
internal static class GesSchemaFormatter
{
    internal static string Print(GesSchemaSourceSyntax source)
    {
        var builder = new StringBuilder();
        GesSchemaDeclarationKind? previous = null;
        if (source.Module.Length > 0) builder.Append("module ").Append(source.Module).Append(source.Declarations.Length > 0 ? "\n\n" : "\n");
        foreach (var declaration in source.Declarations)
        {
            var simple = declaration.Kind is GesSchemaDeclarationKind.Constant or GesSchemaDeclarationKind.Parameter or GesSchemaDeclarationKind.TagSet or GesSchemaDeclarationKind.Union;
            if (previous is { } last && !(simple && last == declaration.Kind)) builder.Append('\n');
            previous = declaration.Kind;
            Role("wire", declaration.WireGroup, builder);
            Role("model", declaration.ModelGroup, builder);
            switch (declaration.Kind)
            {
                case GesSchemaDeclarationKind.Constant:
                    if (declaration.Shared) builder.Append("shared ");
                    builder.Append("constant $").Append(declaration.Name).Append(" be ").Append(declaration.Value!.Text).Append('\n');
                    break;
                case GesSchemaDeclarationKind.Parameter:
                    builder.Append("parameter ").Append(declaration.Name).Append(": ");
                    Type(declaration.Type!, builder, "");
                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.Schema:
                    if (declaration.Open) builder.Append("open ");
                    if (declaration.Abstract) builder.Append("abstract ");
                    if (declaration.Packed) builder.Append(declaration.PackedWidth > 0 ? $"packed({declaration.PackedWidth}) " : "packed ");
                    builder.Append("schema :").Append(declaration.Name).Append(" as {\n");
                    foreach (var let in declaration.Lets) builder.Append("  let ").Append(let.Name).Append(" be ").Append(Value(let.Value)).Append('\n');
                    // Fields, computed fields and withs in their written order.
                    var withIndex = 0;
                    var fieldIndex = 0;
                    var computedIndex = 0;
                    while (true)
                    {
                        var with = withIndex < declaration.Withs.Length ? declaration.Withs[withIndex].Sequence : int.MaxValue;
                        var field = fieldIndex < declaration.Fields.Length ? declaration.Fields[fieldIndex].Sequence : int.MaxValue;
                        var computed = computedIndex < declaration.Computed.Length ? declaration.Computed[computedIndex].Sequence : int.MaxValue;
                        if (with == int.MaxValue && field == int.MaxValue && computed == int.MaxValue) break;
                        if (with < field && with < computed)
                        {
                            With(declaration.Withs[withIndex++], builder);
                            continue;
                        }

                        builder.Append("  ");
                        Field(field < computed ? declaration.Fields[fieldIndex++] : declaration.Computed[computedIndex++], builder, "  ");
                        builder.Append('\n');
                    }

                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.Message:
                    builder.Append("message ").Append(declaration.Name).Append('(');
                    for (var index = 0; index < declaration.Fields.Length; index++)
                    {
                        if (index > 0) builder.Append(", ");
                        Field(declaration.Fields[index], builder, "");
                    }

                    builder.Append(')');
                    if (declaration.Tags.Length > 0)
                    {
                        builder.Append(" tags ");
                        Tags(declaration.Tags, builder);
                    }

                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.TagSet:
                    builder.Append("tags :").Append(declaration.Name).Append(" as ");
                    Tags(declaration.Tags, builder);
                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.Union:
                    Alternatives("type :" + declaration.Name + " as ", declaration.Union, null, builder, "");
                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.Network:
                    builder.Append("network :").Append(declaration.Name).Append(" as {\n");
                    foreach (var party in declaration.Parties)
                    {
                        builder.Append("  party ").Append(party.Name).Append(": ");
                        Type(party.Type, builder, "  ");
                        builder.Append('\n');
                    }

                    for (var index = 0; index <= declaration.Routes.Length; index++)
                    {
                        if (index == declaration.TrimIndex) builder.Append("  trim text from client\n");
                        if (index == declaration.Routes.Length) break;
                        var route = declaration.Routes[index];
                        if (route.Subscribes)
                        {
                            builder.Append("  ").Append(route.Server ? "server" : "client").Append(" subscribes @").Append(route.Root);
                            if (route.Projection.Length > 0) builder.Append("(:").Append(route.Projection).Append(')');
                            builder.Append('\n');
                            continue;
                        }

                        if (route.Owns)
                        {
                            builder.Append("  ").Append(route.Server ? "server" : "client").Append(" owns @").Append(route.Root);
                            if (!route.Block) OwnsLine(route.Lines[0], builder);
                            else
                            {
                                builder.Append(" {\n");
                                foreach (var line in route.Lines)
                                {
                                    builder.Append("   ");
                                    OwnsLine(line, builder);
                                    builder.Append('\n');
                                }

                                builder.Append("  }");
                            }

                            builder.Append('\n');
                            continue;
                        }

                        builder.Append("  ").Append(route.Server ? "server " : "client ").Append(route.Publishes ? "publishes " : "sends ").Append(route.IsMessage ? "" : ":").Append(route.Root).Append(' ');
                        builder.Append(route.Class switch { GesSchemaRouteClass.Reliable => "reliable", GesSchemaRouteClass.Latest => "latest", _ => "bulk" });
                        if (route.Rate is { } rate) builder.Append(" at most every ").Append(Value(rate));
                        builder.Append('\n');
                    }

                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.Projection:
                    builder.Append("projection :").Append(declaration.Name).Append(" of :").Append(declaration.State);
                    if (!declaration.TakesAll)
                    {
                        builder.Append(" as {\n");
                        foreach (var taken in declaration.Taken)
                        {
                            builder.Append("  ").Append(taken.Name);
                            if (taken.Path.Length != 1 || taken.Path[0] != taken.Name) builder.Append(": ").Append(string.Join(".", taken.Path));
                            builder.Append('\n');
                        }

                        builder.Append('}');
                    }

                    if (declaration.Filter is { } filter)
                    {
                        builder.Append(" where ");
                        Expression(filter, 0, builder);
                    }

                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.Handle:
                    builder.Append("handle @").Append(declaration.Name);
                    if (declaration.State.Length > 0) builder.Append(" of :").Append(declaration.State);
                    switch (declaration.Form)
                    {
                        case GesSchemaHandleForm.Attached:
                            builder.Append(" attached to @").Append(declaration.Root);
                            break;
                        case GesSchemaHandleForm.Keyed:
                            builder.Append(" keyed by @").Append(declaration.Root);
                            break;
                        case GesSchemaHandleForm.Lease:
                            builder.Append(" leases @").Append(declaration.Root).Append(" idle ").Append(Value(declaration.Idle!));
                            if (declaration.Grace is { } grace) builder.Append(" grace ").Append(Value(grace));
                            break;
                    }

                    if (declaration.Id is { } key)
                    {
                        builder.Append(declaration.Form == GesSchemaHandleForm.Plain ? " with id " : " with part ");
                        Type(key, builder, "");
                    }

                    switch (declaration.Version)
                    {
                        case GesHandleVersionKind.GesHash: builder.Append(" versioned by hash(#ges)"); break;
                        case GesHandleVersionKind.Sha1: builder.Append(" versioned by hash(#sha1)"); break;
                        case GesHandleVersionKind.Sha256: builder.Append(" versioned by hash(#sha256)"); break;
                        case GesHandleVersionKind.Revision:
                            builder.Append(" versioned by revision");
                            if (declaration.Revision!.Constraints.Upper is { } upper) builder.Append(" max ").Append(Value(upper));
                            break;
                    }

                    if (declaration.Conflicts == GesConflictPolicy.Keep)
                    {
                        builder.Append(" conflicts keep");
                        if (declaration.MaxConflicts > 0) builder.Append(" max ").Append(declaration.MaxConflicts);
                    }
                    else if (declaration.ConflictsOffset > 0)
                    {
                        builder.Append(" conflicts reject");
                    }

                    if (declaration.WithoutOverwrite) builder.Append(" without overwrite");
                    if (declaration.OnRemoveOffset > 0)
                        builder.Append(declaration.OnRemove switch
                        {
                            GesRemovePolicy.Cascade => " on remove cascade",
                            GesRemovePolicy.Restrict => " on remove restrict",
                            _ => " on remove keep"
                        });

                    builder.Append('\n');
                    break;
                case GesSchemaDeclarationKind.Extension:
                    builder.Append("extension :").Append(declaration.Name).Append(" {\n");
                    foreach (var member in declaration.ExtensionMembers) ExtensionMember(member, builder);
                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.External:
                    builder.Append("external :").Append(declaration.Name).Append(" as {\n");
                    foreach (var field in declaration.Fields)
                    {
                        builder.Append("  ");
                        Field(field, builder, "  ");
                        builder.Append('\n');
                    }

                    foreach (var constructor in declaration.Constructors) Constructor(constructor, builder);
                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.Imports:
                    builder.Append("imports ").Append(declaration.Name).Append(" {\n");
                    foreach (var entry in declaration.ImportEntries) builder.Append(entry.IsOpen ? "  open " : "  ").Append(entry.Import).Append('\n');
                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.Extend:
                    builder.Append("extend schema :").Append(declaration.Name).Append(" with {\n");
                    foreach (var added in declaration.Fields)
                    {
                        builder.Append("  ");
                        Field(added, builder, "  ");
                        builder.Append('\n');
                    }

                    builder.Append("}\n");
                    break;
                case GesSchemaDeclarationKind.Messages:
                    builder.Append("messages ").Append(declaration.Name);
                    if (declaration.Fields.Length > 0)
                    {
                        builder.Append('(');
                        for (var index = 0; index < declaration.Fields.Length; index++)
                        {
                            if (index > 0) builder.Append(", ");
                            Field(declaration.Fields[index], builder, "");
                        }

                        builder.Append(')');
                    }

                    builder.Append(" as (").Append(string.Join(", ", declaration.Members)).Append(")\n");
                    break;
            }
        }

        return builder.ToString();
    }

    // The group `default` is the one a role without a group names.
    private static void Role(string role, string? group, StringBuilder builder)
    {
        if (group is null) return;
        builder.Append(role);
        if (group != "default") builder.Append('(').Append(group).Append(')');
        builder.Append(' ');
    }

    // A member stays on one line while it fits; past that each argument takes a line of its own, one level deeper.
    private static void ExtensionMember(GesSchemaExtensionMemberSyntax member, StringBuilder builder)
    {
        var line = Line("", ", ", "");
        if (Scalars(line) > LineWidth && member.Arguments.Length > 0) line = Line("\n    ", ",\n    ", "\n  ");
        builder.Append(line).Append('\n');

        string Line(string open, string separator, string close)
        {
            var text = new StringBuilder(member.IsPredicate ? "  predicate " : "  function ").Append(member.Name).Append('(').Append(open);
            for (var index = 0; index < member.Arguments.Length; index++)
            {
                if (index > 0) text.Append(separator);
                Field(member.Arguments[index], text, "");
            }

            text.Append(close).Append(')');
            if (member.IsPredicate) return text.ToString();
            text.Append(" → ");
            Union(member.Result, text, "");
            if (member.ResultOptional) text.Append(" optional");
            return text.ToString();
        }
    }

    // A constructor breaks like a member of an extension block.
    private static void Constructor(GesSchemaConstructorSyntax constructor, StringBuilder builder)
    {
        var line = Line("", ", ", "");
        if (Scalars(line) > LineWidth) line = Line("\n    ", ",\n    ", "\n  ");
        builder.Append(line).Append('\n');

        string Line(string open, string separator, string close)
        {
            var text = new StringBuilder("  constructor (").Append(open);
            for (var index = 0; index < constructor.Arguments.Length; index++)
            {
                if (index > 0) text.Append(separator);
                if (constructor.Arguments[index].Alternatives.Length == 0) text.Append(constructor.Arguments[index].Name);
                else Field(constructor.Arguments[index], text, "");
            }

            return text.Append(close).Append(')').ToString();
        }
    }

    private static void With(GesSchemaWithSyntax with, StringBuilder builder)
    {
        builder.Append("  with :").Append(with.Name);
        if (with.AllOptional) builder.Append(" all optional");
        if (with.Without.Length > 0) builder.Append(" without (").Append(string.Join(", ", with.Without)).Append(')');
        builder.Append('\n');
    }

    // The width up to which a schema field stays on one line, as documents print their containers.
    private const int LineWidth = 100;

    // A schema field breaks where it is too wide; message arguments stay on their line.
    private static void Field(GesSchemaFieldSyntax field, StringBuilder builder, string indent)
    {
        var head = (field.Unlabeled ? "_ " : "") + field.Name + ": ";
        if (indent.Length > 0)
        {
            Alternatives(head, field.Alternatives, field, builder, indent);
            return;
        }

        builder.Append(head);
        Union(field.Alternatives, builder, indent);
        Clauses(field, builder, " ");
    }

    // The alternatives of a schema field or, without one, of a named type, with the field's clauses. They stay on one line
    // while it fits. Past that, or with an axis block, each further alternative takes a line of its own with a leading `|`,
    // one level deeper. A line that is still too wide ends with its type, and its clauses follow in groups, each on a line of
    // its own, the type's one level deeper than the line and the field's one level deeper than the field.
    private static void Alternatives(string head, GesSchemaTypeSyntax[] alternatives, GesSchemaFieldSyntax? field, StringBuilder builder, string indent)
    {
        var inline = new StringBuilder(head);
        Union(alternatives, inline, indent);
        Clauses(field, inline, " ");
        var text = inline.ToString();
        if (text.IndexOf('\n') < 0 && Scalars(indent) + Scalars(text) <= LineWidth)
        {
            builder.Append(text);
            return;
        }

        var inner = field is null || alternatives.Length > 1 ? indent + "  " : indent;
        for (var index = 0; index < alternatives.Length; index++)
        {
            var start = index == 0 ? indent : inner;
            var prefix = index == 0 ? head : "| ";
            if (index > 0) builder.Append('\n').Append(start);
            text = Line(" ", " ");
            if (!Fits(start + text)) text = Line("\n" + start + "  ", "\n" + indent + "  ");
            builder.Append(text);

            string Line(string typeLead, string fieldLead)
            {
                var line = new StringBuilder(prefix);
                Alternative(alternatives[index], line, inner, typeLead);
                if (index == alternatives.Length - 1) Clauses(field, line, fieldLead);
                return line.ToString();
            }
        }
    }

    // Whether the first and the last line fit the width; the lines between them are those of an axis block.
    private static bool Fits(string text)
    {
        var first = text.IndexOf('\n');
        return first < 0 ? Scalars(text) <= LineWidth : Scalars(text[..first]) <= LineWidth && Scalars(text[(text.LastIndexOf('\n') + 1)..]) <= LineWidth;
    }

    private static int Scalars(string text)
    {
        var count = 0;
        foreach (var c in text)
            if (!char.IsLowSurrogate(c)) count++;
        return count;
    }

    // The clauses after a field's type, each behind the lead: a space or a line break with its indentation.
    private static void Clauses(GesSchemaFieldSyntax? field, StringBuilder builder, string lead)
    {
        if (field is null) return;
        if (field.Marker == GesSchemaFieldMarker.Optional) builder.Append(lead).Append("optional");
        else if (field.Marker == GesSchemaFieldMarker.Key) builder.Append(lead).Append("key");
        if (field.Block != GesSchemaBlockPart.None) builder.Append(lead).Append("block ").Append(field.Block == GesSchemaBlockPart.Word ? "word" : field.Block == GesSchemaBlockPart.Value ? "value" : "body");
        if (field.Computed is { } computed)
        {
            builder.Append(lead).Append("computed by ");
            Expression(computed, 0, builder);
            return;
        }

        if (field.Default is not { } fallback) return;
        builder.Append(lead).Append("default ");
        DefaultText(fallback, builder);
    }

    // A record literal prints on one line, `[:]` when it names no field; the empty List prints `[]`.
    private static void DefaultText(GesSchemaDefaultSyntax fallback, StringBuilder builder)
    {
        if (fallback.Record is { } record)
        {
            if (record.Length == 0)
            {
                builder.Append("[:]");
                return;
            }

            builder.Append('[');
            for (var index = 0; index < record.Length; index++)
            {
                if (index > 0) builder.Append(", ");
                builder.Append(record[index].Name).Append(": ");
                DefaultText(record[index].Value, builder);
            }

            builder.Append(']');
        }
        else if (fallback.EmptyList) builder.Append("[]");
        else if (fallback.Tag is { } tag) builder.Append('#').Append(tag);
        else if (fallback.Text is { } text) GesTextLiteralReader.AppendQuoted(builder, text);
        else if (fallback.Boolean is { } boolean) builder.Append(boolean ? "true" : "false");
        else builder.Append(Value(fallback.Value!));
    }

    internal static string Expression(GesSchemaExpressionSyntax expression)
    {
        var builder = new StringBuilder();
        Expression(expression, 0, builder);
        return builder.ToString();
    }

    // The operand of a unary function or abs: one that needs no parentheses of its own but starts with `(` would read as the
    // function's parenthesized operand and leave the rest outside it, so it takes parentheses.
    private static void Operand(GesSchemaExpressionSyntax operand, StringBuilder builder)
    {
        var text = new StringBuilder();
        Expression(operand, 8, text);
        if (Level(operand) >= 8 && text.Length > 0 && text[0] == '(') builder.Append('(').Append(text).Append(')');
        else builder.Append(text);
    }

    // A view or attached type of an `owns` route with its clauses, each part after a space.
    private static void OwnsLine(GesSchemaOwnsLineSyntax line, StringBuilder builder)
    {
        if (line.Attached) builder.Append(" attached");
        else if (line.Handle.Length > 0 || line.Projection.Length > 0) builder.Append(" as");
        if (line.Handle.Length > 0) builder.Append(" @").Append(line.Handle);
        if (line.Projection.Length > 0) builder.Append(" :").Append(line.Projection);
        if (line.SendingState) builder.Append(" sending state");
        if (line.ChangesFrom.Length > 0) builder.Append(" accepting changes from ").Append(line.ChangesFrom);
        if (line.ChangeRule is { } changes)
        {
            builder.Append(" where ");
            Expression(changes, 0, builder);
        }

        if (line.Visibility is not { } rule) return;
        builder.Append(" visible where ");
        Expression(rule, 0, builder);
    }

    // Prints an expression on one line with the parentheses its precedence needs: 0 choice, 1 default, 2 or, 3 and,
    // 4 equality, 5 relation, 6 addition, 7 multiplication, 8 unary, 9 power, 10 postfix and primary. A name that GES reserves
    // is written in backticks.
    private static void Expression(GesSchemaExpressionSyntax expression, int minimum, StringBuilder builder)
    {
        var level = Level(expression);
        if (level < minimum) builder.Append('(');
        var children = expression.Children;
        switch (expression.Kind)
        {
            case GesSchemaExpressionKind.Literal:
                builder.Append(expression.Literal!.Text);
                break;
            case GesSchemaExpressionKind.Boolean:
                builder.Append(expression.Boolean ? "true" : "false");
                break;
            case GesSchemaExpressionKind.Constant:
                builder.Append('$').Append(expression.Name);
                break;
            case GesSchemaExpressionKind.Tag:
                builder.Append('#').Append(expression.Name);
                break;
            case GesSchemaExpressionKind.Name:
                // A field named self or party is quoted where the bare word reads the entry or the party.
                if (expression.Name is "self" or "party") builder.Append('`').Append(expression.Name).Append('`');
                else Name(expression.Name, builder);
                break;
            case GesSchemaExpressionKind.Self:
                builder.Append("self");
                break;
            case GesSchemaExpressionKind.Party:
                builder.Append("party.");
                Name(expression.Name, builder);
                break;
            case GesSchemaExpressionKind.Member:
                Expression(children[0], 10, builder);
                builder.Append('.');
                Name(expression.Name, builder);
                break;
            case GesSchemaExpressionKind.Meta:
                Expression(children[0], 10, builder);
                builder.Append(".@").Append(expression.Name);
                break;
            case GesSchemaExpressionKind.Function when expression.Name is "atan2" or "hypot":
                builder.Append(expression.Name).Append('(');
                for (var index = 0; index < children.Length; index++)
                {
                    if (index > 0) builder.Append(", ");
                    Expression(children[index], 0, builder);
                }

                builder.Append(')');
                break;
            case GesSchemaExpressionKind.Function:
                builder.Append(expression.Name).Append(' ');
                Operand(children[0], builder);
                break;
            case GesSchemaExpressionKind.Binary when expression.Operator == GesSchemaBinaryOperator.Power:
                // The base takes no power of its own and the exponent is unary, so powers associate to the right.
                Expression(children[0], 10, builder);
                builder.Append(" ^ ");
                Expression(children[1], 8, builder);
                break;
            case GesSchemaExpressionKind.Negate:
                builder.Append('-');
                Expression(children[0], 8, builder);
                break;
            case GesSchemaExpressionKind.Not:
                builder.Append("not ");
                Expression(children[0], 8, builder);
                break;
            case GesSchemaExpressionKind.Abs:
                builder.Append("abs ");
                Operand(children[0], builder);
                break;
            case GesSchemaExpressionKind.Binary:
                Expression(children[0], level, builder);
                builder.Append(' ').Append(Symbol(expression.Operator)).Append(' ');
                Expression(children[1], level + 1, builder);
                break;
            case GesSchemaExpressionKind.Choice:
                for (var index = 0; index + 1 < children.Length; index += 2)
                {
                    Expression(children[index], 1, builder);
                    builder.Append(" when ");
                    Expression(children[index + 1], 1, builder);
                    builder.Append(", ");
                }

                builder.Append("otherwise ");
                Expression(children[^1], 1, builder);
                break;
            case GesSchemaExpressionKind.Min or GesSchemaExpressionKind.Max:
                builder.Append(expression.Kind == GesSchemaExpressionKind.Min ? "min of " : "max of ");
                for (var index = 0; index < children.Length; index++)
                {
                    if (index > 0) builder.Append(" and ");
                    Expression(children[index], 6, builder);
                }

                break;
            case GesSchemaExpressionKind.Clamp:
                builder.Append("clamp ");
                Expression(children[0], 6, builder);
                builder.Append(" between ");
                Expression(children[1], 6, builder);
                builder.Append(" and ");
                Expression(children[2], 6, builder);
                break;
            case GesSchemaExpressionKind.Default:
                Expression(children[0], 1, builder);
                builder.Append(" default ");
                Expression(children[1], 2, builder);
                break;
            case GesSchemaExpressionKind.HasValue:
                Expression(children[0], 6, builder);
                builder.Append(" has value");
                break;
            case GesSchemaExpressionKind.Count or GesSchemaExpressionKind.Any or GesSchemaExpressionKind.All:
                Expression(children[0], 10, builder);
                builder.Append(expression.Kind switch { GesSchemaExpressionKind.Count => "[:count", GesSchemaExpressionKind.Any => "[:any", _ => "[:all" });
                if (children.Length > 1)
                {
                    builder.Append(' ').Append(expression.Name).Append(" where ");
                    Expression(children[1], 0, builder);
                }

                builder.Append(']');
                break;
            case GesSchemaExpressionKind.Construct:
                builder.Append(':').Append(expression.Name).Append('(');
                for (var index = 0; index < children.Length; index++)
                {
                    if (index > 0) builder.Append(", ");
                    if (expression.Labels[index].Length > 0) builder.Append(expression.Labels[index]).Append(": ");
                    Expression(children[index], 0, builder);
                }

                builder.Append(')');
                break;
            case GesSchemaExpressionKind.List:
                builder.Append('[');
                for (var index = 0; index < children.Length; index++)
                {
                    if (index > 0) builder.Append(", ");
                    Expression(children[index], 0, builder);
                }

                builder.Append(']');
                break;
            default:
                Expression(children[0], 10, builder);
                builder.Append(expression.Kind == GesSchemaExpressionKind.Select ? "[:select" : "[:sum");
                if (children.Length > 1)
                {
                    builder.Append(' ').Append(expression.Name).Append(" => ");
                    Expression(children[1], 0, builder);
                }

                builder.Append(']');
                break;
        }

        if (level < minimum) builder.Append(')');
    }

    private static int Level(GesSchemaExpressionSyntax expression) => expression.Kind switch
    {
        GesSchemaExpressionKind.Choice => 0,
        GesSchemaExpressionKind.Default => 1,
        GesSchemaExpressionKind.HasValue => 5,
        GesSchemaExpressionKind.Negate or GesSchemaExpressionKind.Not or GesSchemaExpressionKind.Abs => 8,
        GesSchemaExpressionKind.Function => expression.Name is "atan2" or "hypot" ? 10 : 8,
        GesSchemaExpressionKind.Binary => expression.Operator switch
        {
            GesSchemaBinaryOperator.Or => 2,
            GesSchemaBinaryOperator.And => 3,
            GesSchemaBinaryOperator.Equal or GesSchemaBinaryOperator.NotEqual => 4,
            GesSchemaBinaryOperator.Add or GesSchemaBinaryOperator.Subtract => 6,
            GesSchemaBinaryOperator.Multiply or GesSchemaBinaryOperator.Divide => 7,
            GesSchemaBinaryOperator.Power => 9,
            _ => 5
        },
        _ => 10
    };

    private static void Name(string name, StringBuilder builder)
    {
        if (GesSchemaSourceReader.IsPlainName(name)) builder.Append(name);
        else builder.Append('`').Append(name).Append('`');
    }

    internal static string Symbol(GesSchemaBinaryOperator binary) => binary switch
    {
        GesSchemaBinaryOperator.Add => "+",
        GesSchemaBinaryOperator.Subtract => "-",
        GesSchemaBinaryOperator.Multiply => "*",
        GesSchemaBinaryOperator.Divide => "/",
        GesSchemaBinaryOperator.Less => "<",
        GesSchemaBinaryOperator.LessOrEqual => "<=",
        GesSchemaBinaryOperator.Greater => ">",
        GesSchemaBinaryOperator.GreaterOrEqual => ">=",
        GesSchemaBinaryOperator.Equal => "=",
        GesSchemaBinaryOperator.NotEqual => "<>",
        GesSchemaBinaryOperator.And => "and",
        GesSchemaBinaryOperator.Power => "^",
        _ => "or"
    };

    private static void Union(GesSchemaTypeSyntax[] alternatives, StringBuilder builder, string indent)
    {
        for (var index = 0; index < alternatives.Length; index++)
        {
            if (index > 0) builder.Append(" | ");
            Alternative(alternatives[index], builder, indent, " ");
        }
    }

    private static void Alternative(GesSchemaTypeSyntax alternative, StringBuilder builder, string indent, string lead)
    {
        if (alternative.Label.Length > 0) builder.Append(alternative.Label).Append(": ");
        Type(alternative, builder, indent, lead);
    }

    // A type with its clauses in two groups, each behind the lead: its size and number constraints, and its anchor. A
    // polygon keeps its size on its line, before its axis block.
    private static void Type(GesSchemaTypeSyntax type, StringBuilder builder, string indent, string lead = " ")
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Quantity:
                builder.Append(":Quantity(").Append(type.FreeUnit ? "unit" : type.Unit.ToSuffix()).Append(')');
                break;
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
            case GesSchemaTypeKind.Box:
            case GesSchemaTypeKind.Poly:
            case GesSchemaTypeKind.Disc:
                builder.Append(':').Append(type.Kind.ToString());
                if (type.FreeUnit || type.Unit != GesQuantityUnit.UnitNone) builder.Append('(').Append(type.FreeUnit ? "unit" : type.Unit.ToSuffix()).Append(')');
                Size(type, builder, " ");
                if (type.Axes is { } axes)
                {
                    builder.Append(" {\n");
                    foreach (var axis in axes)
                    {
                        builder.Append(indent).Append("  ").Append(axis.Axis);
                        Constraints(axis.Constraints, builder);
                        builder.Append('\n');
                    }

                    builder.Append(indent).Append('}');
                }

                return;
            case GesSchemaTypeKind.Tag:
                builder.Append(":Tag");
                if (type.Tags is { } tags) Tags(tags, builder);
                Size(type, builder, lead);
                Anchor(type, builder, lead);
                return;
            case GesSchemaTypeKind.Flags:
                builder.Append(":Flags");
                Tags(type.Tags!, builder);
                return;
            case GesSchemaTypeKind.Failure:
                builder.Append(":Failure");
                if (type.Tags is { } reasons) Tags(reasons, builder);
                if (type.Details.Length > 0) builder.Append(" with :").Append(type.Details);
                return;
            case GesSchemaTypeKind.Text:
                builder.Append(":Text");
                Size(type, builder, lead);
                Anchor(type, builder, lead);
                return;
            case GesSchemaTypeKind.Bytes:
                builder.Append(":Bytes");
                Size(type, builder, lead);
                return;
            case GesSchemaTypeKind.List:
                builder.Append(":List");
                if (type.Element is { } element)
                {
                    builder.Append('(');
                    Union(element, builder, indent);
                    builder.Append(')');
                }

                Size(type, builder, lead);
                Anchor(type, builder, lead);
                return;
            case GesSchemaTypeKind.Handler:
                builder.Append(":Handler");
                Anchor(type, builder, lead);
                return;
            case GesSchemaTypeKind.Type:
                builder.Append(":Type");
                if (type.BoundName.Length > 0) builder.Append(" of ").Append(type.Bound == GesSchemaTypeBound.Handle ? '@' : ':').Append(type.BoundName);
                else if (type.Bound != GesSchemaTypeBound.Any) builder.Append(type.Bound switch { GesSchemaTypeBound.Handle => " handle", GesSchemaTypeBound.Schema => " schema", _ => " named" });
                return;
            case GesSchemaTypeKind.Dependent:
                builder.Append(type.Anchor == GesSchemaAnchorKind.TypeAt ? "type at " : "value of ").Append(type.AnchorName);
                return;
            case GesSchemaTypeKind.Dice:
                builder.Append(":Dice");
                if (Size(type, builder, lead)) lead = " ";
                break;
            case GesSchemaTypeKind.Reference:
                builder.Append(':').Append(type.Name);
                return;
            case GesSchemaTypeKind.Handle:
                builder.Append('@').Append(type.Name);
                if (type.Projection.Length > 0) builder.Append("(:").Append(type.Projection).Append(')');
                if (type.Versioned) builder.Append('~');
                if (type.Within.Length > 0) builder.Append(" in :").Append(type.Within);
                When(type, builder, lead);
                return;
            case GesSchemaTypeKind.Map when type.Key.Length > 0:
                builder.Append(":Map(@").Append(type.Key).Append(" → ");
                Union(type.Element!, builder, indent);
                builder.Append(')');
                Size(type, builder, lead);
                return;
            default:
                builder.Append(':').Append(type.Kind.ToString());
                if (type.DurationForm != GesSchemaDurationForm.Full) builder.Append(type.DurationForm == GesSchemaDurationForm.Exact ? " exact" : " calendar");
                break;
        }

        Constraints(type.Constraints, builder, lead);
    }

    // `max n` or `exactly n`, then `depth n` or `untrimmed`, as one group behind the lead; returns whether the type has one.
    private static bool Size(GesSchemaTypeSyntax type, StringBuilder builder, string lead)
    {
        var start = builder.Length;
        if (type.Max is not null || type.MaxName.Length > 0)
        {
            builder.Append(lead).Append(type.Exact ? "exactly " : "max ");
            if (type.Max is { } max) builder.Append(max);
            else builder.Append(type.MaxName);
            lead = " ";
        }

        if (type.Depth > 0) builder.Append(lead).Append("depth ").Append(type.Depth);
        if (type.Untrimmed) builder.Append(lead).Append("untrimmed");
        return builder.Length > start;
    }

    // The anchor after a `:Text`, `:Tag`, `:Handler` or `:List` behind the lead, as written; `in f` stays with its `:Handler`.
    private static void Anchor(GesSchemaTypeSyntax type, StringBuilder builder, string lead)
    {
        switch (type.Anchor)
        {
            case GesSchemaAnchorKind.Path:
                builder.Append(lead).Append("path in ").Append(type.AnchorName);
                if (type.Roots.Length > 0) builder.Append(" with roots ").Append(string.Join(", ", type.Roots));
                if (type.Relative) builder.Append(" relative");
                if (type.RelativeTo.Length > 0) builder.Append(" to ").Append(type.RelativeTo);
                if (type.Enclosing.Length > 0) builder.Append(" to enclosing ").Append(type.Enclosing);
                if (type.EnclosingTag.Length > 0)
                {
                    builder.Append(" or ").Append(type.EnclosingTag).Append(" (");
                    for (var index = 0; index < type.TagStarts.Length; index++)
                    {
                        if (index > 0) builder.Append(", ");
                        builder.Append('#').Append(type.TagStarts[index].Tag).Append(": ");
                        Type(type.TagStarts[index].Type, builder, "");
                    }

                    builder.Append(')');
                }

                break;
            case GesSchemaAnchorKind.Name: builder.Append(lead).Append("name in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Argument: builder.Append(lead).Append("argument of ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Handler: builder.Append(" in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Covering: builder.Append(lead).Append("covering ").Append(type.AnchorName); break;
        }

        if (type.EntryList is { } list)
        {
            builder.Append('.').Append(list.List);
            list.WriteBy(builder, type.OrFirst, ": ", ", ");
        }
        else if (type.OrFirst) builder.Append(" or first");

        When(type, builder, " ");
    }

    // `when t (#a, ...)` behind the lead, when written.
    private static void When(GesSchemaTypeSyntax type, StringBuilder builder, string lead)
    {
        if (type.When.Length > 0)
            builder.Append(lead).Append("when ").Append(type.When).Append(" (").Append(string.Join(", ", Array.ConvertAll(type.WhenTags, tag => "#" + tag.Tag))).Append(')');
    }

    // The number constraints as one group behind the lead.
    private static void Constraints(GesSchemaConstraintsSyntax constraints, StringBuilder builder, string lead = " ")
    {
        if (constraints.Integer)
        {
            builder.Append(lead).Append("integer");
            lead = " ";
        }

        if (constraints.Lower is { } lower)
        {
            builder.Append(lead).Append(constraints.Wrapping ? "wrapping between " : "between ");
            builder.Append(Value(lower)).Append(" and ").Append(Value(constraints.Upper!));
            lead = " ";
        }

        // A step or delta without a range is an error the set reports, so each may be the first.
        if (constraints.Step is { } step)
        {
            builder.Append(lead).Append("step ").Append(Value(step));
            lead = " ";
        }

        if (constraints.Delta is { } delta) builder.Append(lead).Append("delta within ").Append(Value(delta));
    }

    private static string Value(GesSchemaValueSyntax value)
        => value.Name.Length > 0 ? value.Name : value.Constant.Length > 0 ? "$" + value.Constant : value.Text;

    private static void Tags(string[] tags, StringBuilder builder)
    {
        builder.Append('(');
        for (var index = 0; index < tags.Length; index++)
        {
            if (index > 0) builder.Append(", ");
            builder.Append('#').Append(tags[index]);
        }

        builder.Append(')');
    }
}
