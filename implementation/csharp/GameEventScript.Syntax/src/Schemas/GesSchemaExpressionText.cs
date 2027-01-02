// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

// The spelling of schema expressions in canonical order, on one line, for error texts and generated code. Literals keep their spelling.
internal static class GesSchemaExpressionText
{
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
}
