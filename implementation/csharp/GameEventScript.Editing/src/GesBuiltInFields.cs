// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Editing;

// The records that only the language declares (specs/Language.md, specs/HostRuntime.md): what a change request handler gets, the entries of
// the built-in handle types and those of a store read. They stand here as a schema, so that a hover shows them like any other field.
internal static class GesBuiltInFields
{
    private const string Text = """
        schema :ChangeRequest as {
          author: :Number
          transaction: :Number
          // Nothing without an idempotency key.
          key: :Text | :Number optional
          changes: :List(:EntryChange)
        }
        schema :EntryChange as {
          entry: :Any
          // Nothing when the request creates the entry.
          current: :Any optional
          // Nothing when the request removes the entry.
          proposed: :Any optional
          // The paths that the request's operations name.
          fields: :List(:Text)
        }
        schema :Transaction as {
          status: :Tag(#applied, #rejected, #pending)
          reason: :Tag optional
          detail: :Tag optional
          failure: :Failure optional
          issues: :List(:ChangeIssue)
          conflicts: :Number
          compensated: :Boolean
          orphanType: :Text optional
        }
        schema :ChangeIssue as {
          detail: :Tag optional
          entry: :Any optional
          path: :Text
        }
        schema :Conflict as {
          author: :Number
          transaction: :Number
          entry: :Text
          path: :Text
          base: :Text optional
          current: :Text optional
          proposed: :Text optional
        }
        schema :StoreEntry as {
          key: :Any
          value: :Any optional
        }
        """;

    // The name of the source, which no place outside this module may have.
    internal const string SourceName = "";

    private static readonly GesSchemaIndex Index = new([new GesSchemaText(SourceName, Text)]);

    private static GesShape Make(string name, IReadOnlyList<GesShape> element) => new(GesShapeKind.Type, "\0" + name) { Element = element };

    // The record of a request to a handler of a handle type.
    internal static GesShape Request(GesShape? handle) => Make("ChangeRequest", handle is null ? [] : [handle]);

    // An entry of a store read, whose state has a type.
    internal static GesShape Entry(GesShape handle, string state) => Make("StoreEntry", state.Length == 0 ? [handle] : [handle, new GesShape(GesShapeKind.Type, state)]);

    // The fields of a built-in record, or null when the shape is another one.
    internal static IReadOnlyList<GesFieldInfo>? Of(GesShape shape)
    {
        var name = shape.Kind switch
        {
            GesShapeKind.Type when shape.Name is ['\0', ..] => shape.Name.Substring(1),
            GesShapeKind.Handle when shape.Name is "Transaction" or "Conflict" => shape.Name,
            _ => null
        };
        if (name is null) return null;
        var result = new List<GesFieldInfo>();
        foreach (var field in Index.FieldsOfType(name))
            result.Add(field.As("b-" + field.Key, field.Name switch
            {
                "changes" => [new GesShape(GesShapeKind.List) { Element = [Make("EntryChange", shape.Element)] }],
                "issues" => [new GesShape(GesShapeKind.List) { Element = [Make("ChangeIssue", [])] }],
                "entry" when name == "EntryChange" => shape.Element,
                "current" or "proposed" when name == "EntryChange" => shape.Element.Count == 0 ? [] : [shape.Element[0] with { Element = [] }],
                "key" when name == "StoreEntry" => shape.Element.Count == 0 ? [] : [shape.Element[0]],
                "value" when name == "StoreEntry" => shape.Element.Count < 2 ? [] : [shape.Element[1]],
                _ => Index.ShapesOf(field)
            }));
        return result;
    }

    // The symbol of a key that `Of` gave.
    internal static GesEditSymbol? Symbol(string key) => Index.Symbol(key.Substring(2)) is { } found ? found with { Key = key, Place = null } : null;
}
