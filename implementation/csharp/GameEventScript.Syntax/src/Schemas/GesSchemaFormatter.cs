// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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
                {
                    // Like a schema field's union: on one line while it fits, else each further alternative on a line of its own.
                    var head = "type :" + declaration.Name + " as ";
                    var inline = new StringBuilder(head);
                    Union(declaration.Union, inline, "");
                    var text = inline.ToString();
                    if (text.IndexOf('\n') < 0 && Scalars(text) <= LineWidth) builder.Append(text);
                    else
                    {
                        builder.Append(head);
                        Union(declaration.Union, builder, "", broken: true);
                    }

                    builder.Append('\n');
                    break;
                }
                case GesSchemaDeclarationKind.Network:
                    builder.Append("network :").Append(declaration.Name).Append(" as {\n");
                    foreach (var party in declaration.Parties)
                    {
                        builder.Append("  party ").Append(party.Name).Append(": ");
                        Type(party.Type, builder, "  ");
                        builder.Append('\n');
                    }

                    foreach (var route in declaration.Routes)
                    {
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

    private static void With(GesSchemaWithSyntax with, StringBuilder builder)
    {
        builder.Append("  with :").Append(with.Name);
        if (with.AllOptional) builder.Append(" all optional");
        if (with.Without.Length > 0) builder.Append(" without (").Append(string.Join(", ", with.Without)).Append(')');
        builder.Append('\n');
    }

    // The width up to which a schema field's union stays on one line, as documents print their containers.
    private const int LineWidth = 100;

    // A schema field's union stays on one line while it fits; past that, or with an axis block, each further alternative
    // takes a line of its own with a leading `|`, one level deeper than the field. Message arguments stay on their line.
    private static void Field(GesSchemaFieldSyntax field, StringBuilder builder, string indent)
    {
        if (indent.Length == 0 || field.Alternatives.Length < 2)
        {
            FieldText(field, builder, indent, broken: false);
            return;
        }

        var inline = new StringBuilder();
        FieldText(field, inline, indent, broken: false);
        var text = inline.ToString();
        if (text.IndexOf('\n') < 0 && Scalars(indent) + Scalars(text) <= LineWidth) builder.Append(text);
        else FieldText(field, builder, indent, broken: true);
    }

    private static int Scalars(string text)
    {
        var count = 0;
        foreach (var c in text)
            if (!char.IsLowSurrogate(c)) count++;
        return count;
    }

    private static void FieldText(GesSchemaFieldSyntax field, StringBuilder builder, string indent, bool broken)
    {
        if (field.Unlabeled) builder.Append("_ ");
        builder.Append(field.Name).Append(": ");
        Union(field.Alternatives, builder, indent, broken);
        if (field.Marker == GesSchemaFieldMarker.Optional) builder.Append(" optional");
        else if (field.Marker == GesSchemaFieldMarker.Key) builder.Append(" key");
        if (field.Block != GesSchemaBlockPart.None) builder.Append(" block ").Append(field.Block == GesSchemaBlockPart.Word ? "word" : field.Block == GesSchemaBlockPart.Value ? "value" : "body");
        if (field.Computed is { } computed)
        {
            builder.Append(" computed by ");
            Expression(computed, 0, builder);
            return;
        }

        if (field.Default is not { } fallback) return;
        builder.Append(" default ");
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
            case GesSchemaExpressionKind.Count:
                Expression(children[0], 10, builder);
                builder.Append("[:count]");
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

    private static void Union(GesSchemaTypeSyntax[] alternatives, StringBuilder builder, string indent, bool broken = false)
    {
        var inner = broken ? indent + "  " : indent;
        for (var index = 0; index < alternatives.Length; index++)
        {
            if (index > 0) builder.Append(broken ? "\n" + inner + "| " : " | ");
            if (alternatives[index].Label.Length > 0) builder.Append(alternatives[index].Label).Append(": ");
            Type(alternatives[index], builder, inner);
        }
    }

    private static void Type(GesSchemaTypeSyntax type, StringBuilder builder, string indent)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Quantity:
                builder.Append(":Quantity(").Append(type.Unit.ToSuffix()).Append(')');
                break;
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
            case GesSchemaTypeKind.Box:
            case GesSchemaTypeKind.Poly:
            case GesSchemaTypeKind.Disc:
                builder.Append(':').Append(type.Kind.ToString());
                if (type.Unit != GesQuantityUnit.UnitNone) builder.Append('(').Append(type.Unit.ToSuffix()).Append(')');
                if (type.Max is { } polyMax) builder.Append(" max ").Append(polyMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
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
                if (type.Max is { } tagMax) builder.Append(" max ").Append(tagMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
                Anchor(type, builder);
                return;
            case GesSchemaTypeKind.Flags:
                builder.Append(":Flags");
                Tags(type.Tags!, builder);
                return;
            case GesSchemaTypeKind.Text:
                builder.Append(":Text");
                if (type.Max is { } textMax) builder.Append(" max ").Append(textMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
                Anchor(type, builder);
                return;
            case GesSchemaTypeKind.Bytes:
                builder.Append(":Bytes");
                if (type.Max is { } bytesMax) builder.Append(" max ").Append(bytesMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
                return;
            case GesSchemaTypeKind.List:
                builder.Append(":List");
                if (type.Element is { } element)
                {
                    builder.Append('(');
                    Union(element, builder, indent);
                    builder.Append(')');
                }

                var listWord = type.Exact ? " exactly " : " max ";
                if (type.Max is { } listMax) builder.Append(listWord).Append(listMax);
                else if (type.MaxName.Length > 0) builder.Append(listWord).Append(type.MaxName);
                if (type.Depth > 0) builder.Append(" depth ").Append(type.Depth);
                Anchor(type, builder);
                return;
            case GesSchemaTypeKind.Handler:
                builder.Append(":Handler");
                Anchor(type, builder);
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
                if (type.Max is { } diceMax) builder.Append(" max ").Append(diceMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
                break;
            case GesSchemaTypeKind.Reference:
                builder.Append(':').Append(type.Name);
                return;
            case GesSchemaTypeKind.Handle:
                builder.Append('@').Append(type.Name);
                if (type.Projection.Length > 0) builder.Append("(:").Append(type.Projection).Append(')');
                if (type.Versioned) builder.Append('~');
                return;
            case GesSchemaTypeKind.Map when type.Key.Length > 0:
                builder.Append(":Map(@").Append(type.Key).Append(" → ");
                Union(type.Element!, builder, indent);
                builder.Append(')');
                if (type.Max is { } mapMax) builder.Append(" max ").Append(mapMax);
                else if (type.MaxName.Length > 0) builder.Append(" max ").Append(type.MaxName);
                return;
            default:
                builder.Append(':').Append(type.Kind.ToString());
                break;
        }

        Constraints(type.Constraints, builder);
    }

    // The anchor after a `:Text`, `:Handler` or `:List`, as written.
    private static void Anchor(GesSchemaTypeSyntax type, StringBuilder builder)
    {
        switch (type.Anchor)
        {
            case GesSchemaAnchorKind.Path:
                builder.Append(" path in ").Append(type.AnchorName);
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
            case GesSchemaAnchorKind.Name: builder.Append(" name in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Argument: builder.Append(" argument of ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Handler: builder.Append(" in ").Append(type.AnchorName); break;
            case GesSchemaAnchorKind.Covering: builder.Append(" covering ").Append(type.AnchorName); break;
        }
    }

    private static void Constraints(GesSchemaConstraintsSyntax constraints, StringBuilder builder)
    {
        if (constraints.Integer) builder.Append(" integer");
        if (constraints.Lower is { } lower)
        {
            builder.Append(constraints.Wrapping ? " wrapping between " : " between ");
            builder.Append(Value(lower)).Append(" and ").Append(Value(constraints.Upper!));
        }

        if (constraints.Step is { } step) builder.Append(" step ").Append(Value(step));
        if (constraints.Delta is { } delta) builder.Append(" delta within ").Append(Value(delta));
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
