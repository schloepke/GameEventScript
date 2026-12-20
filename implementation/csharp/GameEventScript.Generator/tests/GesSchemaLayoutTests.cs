// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;

namespace GameEventScript.Tests.Generator;

/// <summary>Checks the layout model that the shared corpus cannot reach: deduplication and dependencies.</summary>
[TestClass]
public sealed class GesSchemaLayoutTests
{
    [TestMethod]
    public void SharedTypesAppearOnceWithTheirDependencies()
    {
        var set = GesSchemaSet.Parse("""
            parameter size: :Quantity(m)

            schema :Cell as {
              x: :Quantity(m) between 0m and size step 1m
            }

            schema :A as {
              cell: :Cell
            }

            schema :B as {
              cells: :List(:Cell) max 2
            }
            """);
        var parameters = new GesSchemaParameters().With("size", "10m");
        var text = GesSchemaGenerator.Layout(set, ["A", "B"], parameters);
        Assert.HasCount(2, text.Split("\"name\": \"Cell\",\n      \"kind\""));
        Assert.Contains("\"maxByteCountDepends\": [\n        \"size\"\n      ]", text);
        Assert.AreEqual("generate.usage", Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.Layout(set, [], parameters)).Code);
    }

    [TestMethod]
    public void OwnersCarryTheirProjectionAndSendingState()
    {
        var set = GesSchemaSet.Parse("""
            schema :Composition as { name: :Text max 8, mass: :Number integer between 0 and 9 }
            projection :UnitPublic of :Composition as { name }
            handle @Unit of :Composition with id :Text max 8 versioned by hash(#ges)
            handle @Drone of :Composition with id :Number integer between 0 and 9 versioned by hash(#ges)
            wire schema :World as { unit: @Unit(:UnitPublic), drone: @Drone }
            network :Game as {
              server publishes :World latest
              server owns @Unit as :UnitPublic sending state
              server owns @Drone
            }
            """);
        var text = GesSchemaGenerator.Layout(set, ["Game"], new GesSchemaParameters());
        Assert.Contains("\"handle\": \"Drone\"\n", text);
        Assert.Contains("\"handle\": \"Unit\",\n          \"projection\": \"UnitPublic\",\n          \"sendingState\": true\n", text);
    }

    [TestMethod]
    public void TrimmingAppearsOnlyWhereItIsDeclared()
    {
        var set = GesSchemaSet.Parse("""
            type :Raw as :Text max 8 untrimmed
            wire schema :World as { name: :Text max 8, raw: :Raw }
            wire message Say(text: :Text max 8)
            network :Plain as { client sends Say reliable, server publishes :World reliable }
            network :Game as { trim text from client, client sends Say reliable, server publishes :World reliable }
            """);
        var parameters = new GesSchemaParameters();
        var plain = GesSchemaGenerator.Layout(set, ["Plain"], parameters);
        var game = GesSchemaGenerator.Layout(set, ["Game"], parameters);
        Assert.HasCount(2, plain.Split("\"untrimmed\": true"));
        Assert.DoesNotContain("trimsText", plain);
        Assert.HasCount(2, game.Split("\"trimsText\": true"));
        // The field and its named type.
        Assert.HasCount(3, GesSchemaGenerator.ModelLayout(set, ["World"]).Split("\"untrimmed\": true"));
        // Neither word changes the generated data types.
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
        {
            var options = new GesSchemaGenerateOptions { Language = language };
            var trimmed = GesSchemaSet.Parse("wire schema :World as { name: :Text max 8 }");
            var untrimmed = GesSchemaSet.Parse("wire schema :World as { name: :Text max 8 untrimmed }");
            var expected = GesSchemaGenerator.Generate(trimmed, ["World"], parameters, options);
            var actual = GesSchemaGenerator.Generate(untrimmed, ["World"], parameters, options);
            Assert.AreEqual(WithoutHashes(expected), WithoutHashes(actual).Replace("\"untrimmed\":true,", "").Replace(",\"untrimmed\":true", ""));
        }
    }

    private static string WithoutHashes(string code) => System.Text.RegularExpressions.Regex.Replace(code, "(?i)(0x)?[0-9a-f_]{16,}", "#");

    [TestMethod]
    public void TypeScriptWarnsAboutStoresTheClientOwns()
    {
        var set = GesSchemaSet.Parse("""
            schema :Contact as { label: :Text max 8 }
            handle @Unit of :Contact with id :Number integer between 0 and 9
            handle @Target of :Contact with id :Number integer between 0 and 9
            handle @Far of :Contact with id :Number integer between 0 and 9
            wire schema :World as { tick: :Number integer between 0 and 9 }
            network :Game as {
              server publishes :World latest
              server owns @Unit
              client owns @Target
              client owns @Far accepting changes from server
            }
            network :Lobby as {
              server publishes :World latest
              server owns @Unit
            }
            """);
        var parameters = new GesSchemaParameters();
        var typescript = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript };
        var warnings = GesSchemaGenerator.Warnings(set, ["Lobby", "Game"], parameters, typescript);
        Assert.HasCount(1, warnings);
        Assert.AreEqual("generate.clientOwnedStore", warnings[0].Code);
        Assert.AreEqual(
            "The TypeScript client of the network 'Game' holds no objects of @Far, @Target, which the client owns; it answers their stores as an owner without objects: an empty index, missing entries on resolve and refused change requests.",
            warnings[0].Message);
        // Generation still succeeds; a network without client-owned stores and the other languages give no warnings.
        Assert.IsFalse(string.IsNullOrEmpty(GesSchemaGenerator.Generate(set, ["Game"], parameters, typescript)));
        Assert.IsEmpty(GesSchemaGenerator.Warnings(set, ["Lobby"], parameters, typescript));
        Assert.IsEmpty(GesSchemaGenerator.Warnings(set, ["Game"], parameters, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp }));
        Assert.IsEmpty(GesSchemaGenerator.Warnings(set, ["Game"], parameters, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift }));
    }

    [TestMethod]
    public void SubscriptionsNameTheSubscribingSide()
    {
        var set = GesSchemaSet.Parse("""
            schema :Composition as { name: :Text max 8 }
            schema :Contact as { label: :Text max 8 }
            handle @Unit of :Composition with id :Text max 8 versioned by hash(#ges)
            handle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 3
            handle @Target of :Contact with id :Number integer between 0 and 9
            wire schema :World as { tick: :Number integer between 0 and 9 }
            network :Game as {
              server publishes :World latest
              server owns @Unit
              client owns @Target
              client subscribes @Slot
              server subscribes @Target
            }
            """);
        var text = GesSchemaGenerator.Layout(set, ["Game"], new GesSchemaParameters());
        Assert.Contains("\"subscriptions\": [\n        {\n          \"side\": \"client\",\n          \"handle\": \"Slot\"\n        },\n        {\n          \"side\": \"server\",\n          \"handle\": \"Target\"\n        }\n      ]", text);
        Assert.Contains("\"name\": \"Slot\"", text);
    }

    [TestMethod]
    public void SeveralViewsListTheStores()
    {
        var set = GesSchemaSet.Parse("""
            schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
            projection :WorkflowPublic of :Workflow as { title }
            projection :Archived of :Workflow where isArchived
            projection :Label of :WorkflowPublic as { title }
            handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
            handle @Note of :Workflow with id :Number integer between 0 and 99
            wire schema :World as { tick: :Number integer between 0 and 9, label: @Workflow(:Label) }
            network :Game as {
              party isAdmin: :Boolean
              server publishes :World latest
              server owns @Workflow {
                as :WorkflowPublic
                as @Workflow visible where party.isAdmin
                as :Archived sending state visible where party.isAdmin
              }
              server owns @Note { as :WorkflowPublic visible where party.isAdmin }
              client subscribes @Workflow
              client subscribes @Workflow(:WorkflowPublic)
              client subscribes @Note
            }
            """);
        var parameters = new GesSchemaParameters();
        var text = GesSchemaGenerator.Layout(set, ["Game"], parameters);
        Assert.Contains("""
                  "stores": [
                    {
                      "handle": "Note",
                      "side": "server",
                      "view": "WorkflowPublic",
                      "subscribed": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "Workflow",
                      "subscribed": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "Archived",
                      "sendingState": true,
                      "withoutVersion": true
                    },
                    {
                      "handle": "Workflow",
                      "side": "server",
                      "view": "WorkflowPublic",
                      "readBy": [
                        "Label"
                      ],
                      "subscribed": true,
                      "withoutVersion": true
                    }
                  ]
            """.ReplaceLineEndings("\n"), text);
        Assert.Contains("\"handle\": \"Workflow\",\n          \"projection\": \"WorkflowPublic\"\n        }\n      ],\n      \"stores\"", text);
        Assert.Contains("\"name\": \"Workflow\",\n            \"projection\": \"Label\"", text);
        // Members of a projection among several views name it; those of the full state and of an only view do not.
        foreach (var (language, names) in new[]
                 {
                     (GesSchemaLanguage.CSharp, new[] { "IsWorkflowVisible(", "IsWorkflowAsArchivedVisible(", "IsNoteVisible(" }),
                     (GesSchemaLanguage.Swift, new[] { "isWorkflowVisible(", "isWorkflowAsArchivedVisible(", "isNoteVisible(" }),
                     (GesSchemaLanguage.TypeScript, new[] { "get workflowStore()", "get workflowAsArchivedStore()", "get workflowAsWorkflowPublicStore()", "get noteStore()" })
                 })
        {
            var code = GesSchemaGenerator.Generate(set, ["Game", "Workflow"], parameters, new GesSchemaGenerateOptions { Language = language });
            foreach (var name in names) Assert.Contains(name, code);
        }
    }

    [TestMethod]
    public void ABlockOfOneViewGeneratesWhatTheRouteDoes()
    {
        const string declarations = """
            schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
            projection :WorkflowPublic of :Workflow as { title }
            projection :Archived of :Workflow where isArchived
            handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
            handle @Note of :Workflow with id :Number integer between 0 and 99
            wire schema :World as { tick: :Number integer between 0 and 9 }
            network :Game as {
              server publishes :World latest

            """;
        var block = GesSchemaSet.Parse(declarations + "  server owns @Workflow { as @Workflow sending state }\n  server owns @Note { as :WorkflowPublic }\n}\n");
        var route = GesSchemaSet.Parse(declarations + "  server owns @Workflow sending state\n  server owns @Note as :WorkflowPublic\n}\n");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(GesSchemaGenerator.Layout(route, ["Game"], parameters), GesSchemaGenerator.Layout(block, ["Game"], parameters));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
        {
            var options = new GesSchemaGenerateOptions { Language = language };
            Assert.AreEqual(GesSchemaGenerator.Generate(route, ["Game"], parameters, options), GesSchemaGenerator.Generate(block, ["Game"], parameters, options));
        }
    }

    [TestMethod]
    public void AnIdOfSeveralValuesWritesItsFormOnTheText()
    {
        var set = GesSchemaSet.Parse("""
            schema :Page as { n: :Number integer between 0 and 9 }
            schema :Query as { tags: :List(:Text max 4) max 2, page: :Number integer between 1 and 9 default 1 }
            handle @Page of :Page with id :Query
            handle @Tags with id :List(:Tag(#a, #b)) max 2
            handle @Note of :Page attached to @Page with part :Number integer between 0 and 9
            wire schema :World as { page: @Page, tags: @Tags, note: @Note }
            network :Game as { server publishes :World latest, server owns @Page sending state }
            """);
        var parameters = new GesSchemaParameters();
        foreach (var root in new[] { "World", "Game" })
        {
            var layout = GesSchemaGenerator.Layout(set, [root], parameters);
            StringAssert.Contains(layout, "\"record\": \"Query\"");
            StringAssert.Contains(layout, "\"set\": {");
            foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
            {
                var code = GesSchemaGenerator.Generate(set, [root], parameters, new GesSchemaGenerateOptions { Language = language });
                StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "IdText" : "idText");
            }
        }

        // The model layout keeps the id as a Text of its longest length.
        var model = GesSchemaGenerator.ModelLayout(set, ["World"]);
        StringAssert.Contains(model, "\"max\": 73");
        Assert.IsFalse(model.Contains("\"record\"", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ALeaseTypeGeneratesWhatItsKeyedTypeDoes()
    {
        const string declarations = """
            schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
            projection :Busy of :WorkflowLease as { since }
            handle @Workflow of :Workflow with id :Text max 8 versioned by revision
            schema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 99 }
            wire schema :World as { lease: @WorkflowLease, held: :List(@WorkflowLease) max 4 }
            model schema :Memory as { lease: @WorkflowLease optional, seen: :Map(@WorkflowLease → :Number) max 4 }
            network :Game as {
              server publishes :World latest
              server owns @Workflow
              server owns @WorkflowLease { as @WorkflowLease accepting changes from client, as :Busy }
            }

            """;
        var lease = GesSchemaSet.Parse(declarations + "handle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n");
        var keyed = GesSchemaSet.Parse(declarations + "handle @WorkflowLease of :WorkflowLease keyed by @Workflow\n");
        Assert.IsTrue(lease.HandleType("WorkflowLease").IsKeyed);
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(GesSchemaGenerator.Layout(keyed, ["Game"], parameters), GesSchemaGenerator.Layout(lease, ["Game"], parameters));
        Assert.AreEqual(GesSchemaGenerator.ModelLayout(keyed, ["Memory"]), GesSchemaGenerator.ModelLayout(lease, ["Memory"]));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
        {
            var options = new GesSchemaGenerateOptions { Language = language };
            Assert.AreEqual(GesSchemaGenerator.Generate(keyed, ["Game"], parameters, options), GesSchemaGenerator.Generate(lease, ["Game"], parameters, options));
            if (language != GesSchemaLanguage.TypeScript)
                Assert.AreEqual(GesSchemaGenerator.GenerateModels(keyed, ["Memory"], options), GesSchemaGenerator.GenerateModels(lease, ["Memory"], options));
        }
    }

    [TestMethod]
    public void TypesKeepTheNamedTypeTheyWereWrittenAs()
    {
        var set = GesSchemaSet.Parse("""
            type :FieldError as :Text max 128
            type :Notice as :FieldError
            type :Status as :Number integer between 0 and 9
            type :Result as :Status | text: :Text max 8
            schema :Form as {
              message: :FieldError
              alias: :Notice
              errors: :List(:FieldError) max 4
              outcome: :Result
              value: count: :Number integer between 0 and 9 | error: :FieldError
              note: :Text max 8
            }
            """);
        // The field, the outermost of two names, a List element, an alternative of a named union and one written in place;
        // a type written in place has no name.
        string[] expected = ["FieldError", "Notice", "FieldError", "Status", "FieldError"];
        var layout = GesSchemaGenerator.Layout(set, ["Form"], new GesSchemaParameters());
        var model = GesSchemaGenerator.ModelLayout(set, ["Form"]);
        CollectionAssert.AreEqual(expected, Named(layout));
        var namedTypes = model.IndexOf("\"namedTypes\"", StringComparison.Ordinal);
        CollectionAssert.AreEqual(expected, Named(model[..namedTypes]));
        Assert.Contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"tagName\": false", layout);
        Assert.Contains("\"kind\": \"text\",\n            \"named\": \"FieldError\",\n            \"max\": 128", model);
        Assert.Contains("\"union\": \"Result\"", model);
        // The model lists the named types of one alternative it names, each as its declaration writes it; a named union stays
        // in place. The generation layout lists none.
        Assert.AreEqual(
            """
              "namedTypes": [
                {
                  "name": "FieldError",
                  "type": {
                    "kind": "text",
                    "max": 128
                  }
                },
                {
                  "name": "Notice",
                  "type": {
                    "kind": "text",
                    "named": "FieldError",
                    "max": 128
                  }
                },
                {
                  "name": "Status",
                  "type": {
                    "kind": "number",
                    "type": "Number",
                    "unit": "none",
                    "integer": true,
                    "wrapping": false,
                    "lower": "0e0",
                    "upper": "9e0",
                    "step": null
                  }
                }
              ]
            }

            """,
            model[(namedTypes - 2)..]);
        Assert.DoesNotContain("namedTypes", layout);
    }

    [TestMethod]
    public void HandleIdsKeepTheNamedTypeTheyWereWrittenAs()
    {
        var set = GesSchemaSet.Parse("""
            type :WorkflowQuery as :Text max 32
            type :Query as :WorkflowQuery
            type :Slot as :Number integer between 0 and 15
            schema :WorkflowList as { title: :Text max 8 }
            handle @WorkflowList of :WorkflowList with id :Query versioned by revision
            handle @Entry of :WorkflowList keyed by @WorkflowList with part :Slot versioned by revision
            handle @Notes of :WorkflowList attached to @WorkflowList
            handle @Plain of :WorkflowList with id :Text max 8
            schema :View as { list: @WorkflowList, entry: @Entry, notes: @Notes, plain: @Plain }
            """);
        var model = GesSchemaGenerator.ModelLayout(set, ["View"]);
        var layout = GesSchemaGenerator.Layout(set, ["View"], new GesSchemaParameters());
        // The part, the part-less type's root id, the id; then the named types: the id's definition names WorkflowQuery,
        // which no value names directly.
        CollectionAssert.AreEqual(new[] { "Slot", "Query", "Query", "WorkflowQuery" }, Named(model));
        CollectionAssert.AreEqual(new[] { "Slot", "Query", "Query" }, Named(layout));
        Assert.Contains("\"id\": {\n        \"kind\": \"text\",\n        \"named\": \"Query\",\n        \"max\": 32\n      }", model);
        Assert.Contains("\"part\": {\n        \"kind\": \"integer\",\n        \"named\": \"Slot\",\n        \"lower\": 0,", model);
        Assert.Contains("\"id\": {\n        \"kind\": \"text\",\n        \"max\": 8\n      }", model);
        Assert.Contains("\"id\": {\n        \"kind\": \"text\",\n        \"named\": \"Query\",\n        \"tagName\": false,", layout);
        Assert.Contains("\"part\": {\n        \"kind\": \"integer\",\n        \"named\": \"Slot\",\n        \"type\": \"Number\",", layout);
        Assert.Contains("\"name\": \"Slot\",\n      \"type\": {\n        \"kind\": \"number\",", model);
        Assert.Contains("\"name\": \"WorkflowQuery\",\n      \"type\": {\n        \"kind\": \"text\",\n        \"max\": 32\n      }", model);

        // A root that is the state of a handle type with a Text id reaches that type and so its id's named types; a root that
        // names none lists none.
        Assert.Contains("\"namedTypes\"", GesSchemaGenerator.ModelLayout(set, ["WorkflowList"]));
        Assert.DoesNotContain("namedTypes", GesSchemaGenerator.ModelLayout(GesSchemaSet.Parse("type :Unused as :Text max 4\nschema :S as { a: :Text max 4 }\n"), ["S"]));
    }

    private static string[] Named(string json)
    {
        var parts = json.Split("\"named\": \"");
        return [.. parts.Skip(1).Select(part => part[..part.IndexOf('"', StringComparison.Ordinal)])];
    }

    [TestMethod]
    public void TheLayoutIsCanonicalJson()
    {
        var set = GesSchemaSet.Parse("schema :S as {\n  on: :Boolean\n}\n");
        var text = GesSchemaGenerator.Layout(set, ["S", "S"], new GesSchemaParameters());
        Assert.StartsWith("{\n  \"layout\": 1,\n  \"roots\": [\n    \"S\"\n  ],\n  \"parameters\": [],\n", text);
        Assert.EndsWith("}\n", text);
        Assert.Contains("\"encoding\": {\n            \"kind\": \"boolean\"\n          }", text);
    }
}
