// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using GameEventScript.Api;
using GameEventScript.Generator;

namespace GameEventScript.Tests.Generator;

/// <summary>Checks the options and the shape of generated schema sets.</summary>
[TestClass]
public sealed class GesSchemaSetGenerateTests
{
    private const string Source = "parameter size: :Quantity(m)\nwire schema :S as { x: :Quantity(m) between 0m and size step 1m }\n";

    private static readonly GesSchemaLanguage[] Languages = [GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift];

    private static string Generate(GesSchemaGenerateOptions options, string size = "64m", string source = Source)
        => GesSchemaGenerator.Generate(GesSchemaSet.Parse(source), ["S"], new GesSchemaParameters().With("size", size), options);

    private static string Code(Action action) => Assert.ThrowsExactly<GesGeneratorException>(action).Code;

    private static string Hash(string code) => Regex.Match(code, "(?:Hash => |hash: UInt64 = )(0x[0-9A-Fa-f]{16})").Groups[1].Value;

    [TestMethod]
    public void OptionsMustNameTypesAndModules()
    {
        foreach (var language in Languages)
        {
            Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = language, SchemaSet = "Set", UseSchemaSet = "Game.Set" })));
            Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = language, SchemaSet = "1Set" })));
            Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = language, SchemaSet = "Game.Set" })));
            Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = language, SchemaSet = "class" })));
            Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = language, UseSchemaSet = "Game..Set" })));
            Assert.AreEqual("generate.nameCollision", Code(() => Generate(new() { Language = language, SchemaSet = "S" })));
        }

        // A C# member cannot share its class's name; a Swift member can.
        foreach (var name in new[] { "Set", "Hash", "Parameters", "Bind", "BindNetwork", "ReadDocument" })
            Assert.AreEqual("generate.nameCollision", Code(() => Generate(new() { Language = GesSchemaLanguage.CSharp, SchemaSet = name })));
        StringAssert.Contains(Generate(new() { Language = GesSchemaLanguage.Swift, SchemaSet = "Set" }), "enum Set");

        // Only Swift files import modules.
        Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = GesSchemaLanguage.CSharp, Imports = ["Shared"] })));
        Assert.AreEqual("generate.usage", Code(() => Generate(new() { Language = GesSchemaLanguage.Swift, Imports = ["Shared.Net"] })));
        StringAssert.Contains(Generate(new() { Language = GesSchemaLanguage.Swift, Imports = ["Shared"] }), "\nimport Shared\n");
    }

    [TestMethod]
    public void TheSetHashCoversSourcesAndParameters()
    {
        var csharp = Generate(new() { SchemaSet = "GameSchemas" });
        var swift = Generate(new() { Language = GesSchemaLanguage.Swift, SchemaSet = "GameSchemas" });
        StringAssert.Contains(csharp, "public static class GameSchemas");
        StringAssert.Contains(csharp, "public static GesBoundSchema Bind(string root, ulong bindingHash)");
        StringAssert.Contains(swift, "public enum GameSchemas");
        Assert.AreNotEqual("", Hash(csharp));
        Assert.AreEqual(Hash(csharp), Hash(swift));
        Assert.AreNotEqual(Hash(csharp), Hash(Generate(new() { SchemaSet = "GameSchemas" }, "65m")));
        Assert.AreNotEqual(Hash(csharp), Hash(Generate(new() { SchemaSet = "GameSchemas" }, source: Source + "\n")));
        Assert.AreEqual(Hash(csharp), Hash(Generate(new() { SchemaSet = "GameSchemas" })));
    }

    [TestMethod]
    public void AModuleShowsOnlyInTheEmbeddedSources()
    {
        const string source = "module engine.damage\n" + Source;
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
            Assert.AreEqual(Generate(new() { Language = language }), Generate(new() { Language = language }, source: source));
        foreach (var language in Languages)
        {
            var plain = Generate(new() { Language = language, SchemaSet = "GameSchemas" });
            var named = Generate(new() { Language = language, SchemaSet = "GameSchemas" }, source: source);
            Assert.AreNotEqual(Hash(plain), Hash(named));
            Assert.AreEqual(plain, Regex.Replace(named.Replace(Hash(named), Hash(plain)), " *\"module engine\\.damage\",\n", ""));
        }

        var parameters = new GesSchemaParameters().With("size", "64m");
        Assert.AreEqual(GesSchemaGenerator.Layout(GesSchemaSet.Parse(Source), ["S"], parameters), GesSchemaGenerator.Layout(GesSchemaSet.Parse(source), ["S"], parameters));
    }

    [TestMethod]
    public void AnExternalTypeShowsOnlyInTheEmbeddedSources()
    {
        const string source = Source + "external :Arc as { from: :Point(unit) }\n";
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
            Assert.AreEqual(Generate(new() { Language = language }), Generate(new() { Language = language }, source: source));
        foreach (var language in Languages)
        {
            var plain = Generate(new() { Language = language, SchemaSet = "GameSchemas" });
            var declared = Generate(new() { Language = language, SchemaSet = "GameSchemas" }, source: source);
            Assert.AreNotEqual(Hash(plain), Hash(declared));
            StringAssert.Contains(declared, "external :Arc as { from: :Point(unit) }");
        }

        var parameters = new GesSchemaParameters().With("size", "64m");
        Assert.AreEqual(GesSchemaGenerator.Layout(GesSchemaSet.Parse(Source), ["S"], parameters), GesSchemaGenerator.Layout(GesSchemaSet.Parse(source), ["S"], parameters));
    }

    [TestMethod]
    public void UsingASetDeclaresNone()
    {
        foreach (var language in Languages)
        {
            var code = Generate(new() { Language = language, UseSchemaSet = "Shared.GameSchemas" });
            Assert.DoesNotContain("GameSchemas\n", code);
        }
    }

    [TestMethod]
    public void AMessageSuffixNamesOnlyMessageTypes()
    {
        const string messages = "wire schema :Shield as { strength: :Number integer between 0 and 100 }\nwire schema :ShieldMessage as { x: :Boolean }\n"
            + "wire messages Actions as (Shield, Move)\nwire message Shield(level: :Number integer between 0 and 10)\nwire message Move(x: :Number integer between 0 and 255)\n";
        var set = GesSchemaSet.Parse(messages);
        string Messages(string[] roots, string suffix, GesSchemaLanguage language = GesSchemaLanguage.CSharp)
            => GesSchemaGenerator.Generate(set, roots, new GesSchemaParameters(), new() { Language = language, MessageSuffix = suffix });
        foreach (var language in Languages)
        {
            // Without a suffix the message and the schema both claim Shield; with one, ShieldMessage meets the schema of that name.
            Assert.AreEqual("generate.nameCollision", Code(() => Messages([":Shield", "Shield()"], "", language)));
            Assert.AreEqual("generate.nameCollision", Code(() => Messages([":ShieldMessage", "Shield()"], "Message", language)));
            StringAssert.Contains(Messages([":Shield", "Shield()"], "Message", language), "ShieldMessage");
            foreach (var suffix in new[] { "a-b", "Ä", " " })
                Assert.AreEqual("generate.usage", Code(() => Messages(["Shield()"], suffix, language)));
            StringAssert.Contains(Messages(["Move"], "1x", language), "Move1x");
            Assert.AreEqual("generate.usage", Code(() => GesSchemaGenerator.GenerateModels(set, [":Shield"], new() { Language = language, MessageSuffix = "a-b" })));
        }

        // Set members keep the declared names; only the message types they hold take the suffix.
        var actions = Messages(["Actions"], "Message");
        StringAssert.Contains(actions, "public MoveMessage Move");
        StringAssert.Contains(actions, "case Member.Move:");
        Assert.DoesNotContain("Member.MoveMessage", actions);

        // The suffix exists only in code: hashes and paths keep the declared name.
        string SchemaHash(string code) => Regex.Match(code, "SchemaHash = (0x[0-9a-f]{16})").Groups[1].Value;
        var plain = Messages(["Shield()"], "");
        var suffixed = Messages(["Shield()"], "Message");
        Assert.AreNotEqual("", SchemaHash(plain));
        Assert.AreEqual(SchemaHash(plain), SchemaHash(suffixed));
        Assert.AreEqual(plain, suffixed.Replace("ShieldMessage", "Shield"));
    }

    [TestMethod]
    public void ANetworkAndAMessageOfOneNameNeedAQualifiedRoot()
    {
        var set = GesSchemaSet.Parse("wire message Lobby(level: :Number integer between 0 and 10)\nnetwork :Lobby as {\n  client sends Lobby reliable\n}\n");
        foreach (var language in Languages)
        {
            string Lobby(string root) => GesSchemaGenerator.Generate(set, [root], new GesSchemaParameters(), new() { Language = language, MessageSuffix = "Message" });
            Assert.AreEqual("schema.ambiguousName", Assert.ThrowsExactly<GesSchemaException>(() => Lobby("Lobby")).Code);
            StringAssert.Contains(Lobby(":Lobby"), "LobbyMessage");
            Assert.AreNotEqual(Lobby(":Lobby"), Lobby("Lobby()"));
        }

        Assert.AreEqual("schema.ambiguousName", Assert.ThrowsExactly<GesSchemaException>(() => set.Schema("Lobby")).Code);
        Assert.AreEqual(GesSchemaKind.Message, set.Schema("Lobby()").Kind);
    }

    [TestMethod]
    public void EveryEndOfANetworkWithPartyValuesSetsThem()
    {
        // No store has a rule, but resolvers read the party values too, so both typed ends set them; a client that sends
        // nothing still generates.
        var set = GesSchemaSet.Parse("schema :Secret as { name: :Text max 16 }\nhandle @Secret of :Secret with id :Text max 32\nwire schema :Note as { value: :Boolean }\n"
            + "network :Vault as {\n  party admin: :Boolean\n  server publishes :Note reliable\n  server owns @Secret\n}\n");
        var csharp = GesSchemaGenerator.Generate(set, ["Vault"], new GesSchemaParameters(), new() { Language = GesSchemaLanguage.CSharp });
        StringAssert.Contains(csharp, "public void SetParty(in Party party) => End.Connection.SetParty(party.ToGesValue());");
        StringAssert.Contains(csharp, "public void SetParty(int client, in Party party) => End.SetParty(client, party.ToGesValue());");
        var swift = GesSchemaGenerator.Generate(set, ["Vault"], new GesSchemaParameters(), new() { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(swift, "func setParty(_ party: Party) throws { try end.connection.setParty(party.toGesValue()) }");
        StringAssert.Contains(swift, "func setParty(_ party: Party, client: Int) throws { try end.setParty(party.toGesValue(), client: client) }");
        var typescript = GesSchemaGenerator.Generate(set, ["Vault"], new GesSchemaParameters(), new() { Language = GesSchemaLanguage.TypeScript });
        Assert.IsFalse(typescript.Contains("setParty", StringComparison.Ordinal), "The TypeScript client sets no party values.");
        Assert.IsFalse(typescript.Contains("__buffer", StringComparison.Ordinal), "A client that sends nothing has no buffer.");
    }

    [TestMethod]
    public void AMessageSuffixNamesModelMessages()
    {
        // A component and the command of its system share a name in one model group.
        const string source = "model schema :Components as { shield: :Shield optional }\nschema :Shield as { strength: :Number integer between 0 and 100 }\n"
            + "message Shield(level: :Number integer between 0 and 10)\nmessage Move(x: :Number integer between 0 and 255)\nmodel messages Actions as (Shield, Move)\n";
        var set = GesSchemaSet.Parse(source);
        var roots = GesSchemaGenerator.ModelRoots(set, "default");
        foreach (var language in Languages)
        {
            string Models(string suffix) => GesSchemaGenerator.GenerateModels(set, roots, new() { Language = language, Namespace = "Game", MessageSuffix = suffix });
            var collision = Assert.ThrowsExactly<GesGeneratorException>(() => Models(""));
            Assert.AreEqual("generate.nameCollision", collision.Code);
            StringAssert.Contains(collision.Message, "--message-suffix");

            // The message types take the suffix; the set, its members and cases, the GES message names and hashes do not.
            var code = Models("Message");
            StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "public sealed class ShieldMessage" : "struct ShieldMessage");
            StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "public sealed class Shield " : "struct Shield:");
            StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "public sealed class Shield : Case" : "case shield(ShieldMessage)");
            StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "public Shield(global::Game.ShieldMessage value)" : "case move(MoveMessage)");
            StringAssert.Contains(code, language == GesSchemaLanguage.CSharp ? "GesMessageSignature.Create(\"Shield\"" : "GesMessageSignature(name: \"Shield\"");
            Assert.DoesNotContain("\"ShieldMessage\"", code);
            Assert.DoesNotContain(language == GesSchemaLanguage.CSharp ? "class ActionsMessage" : "struct ActionsMessage", code);

            // Split output names a declaration's file after its generated type and finds the source of a message by its declared name.
            var files = GesSchemaGenerator.GenerateModelFiles(set, roots, new() { Language = language, Namespace = "Game", MessageSuffix = "Message", Split = GesSchemaSplit.Schema });
            var extension = language == GesSchemaLanguage.CSharp ? ".g.cs" : ".swift";
            Assert.IsTrue(files.Any(file => file.Path == "Game.ShieldMessage" + extension), string.Join(", ", files.Select(file => file.Path)));
            Assert.IsTrue(files.Any(file => file.Path == "Game.Shield" + extension));
            Assert.IsNotEmpty(GesSchemaGenerator.GenerateModelFiles(set, roots, new() { Language = language, Namespace = "Game", MessageSuffix = "Message", Split = GesSchemaSplit.File }));
            Assert.AreEqual("generate.usage", Code(() => Models("Ä")));
        }

        // The language-neutral layout lists both under their declared names.
        var layout = GesSchemaGenerator.ModelLayout(set, roots);
        StringAssert.Contains(layout, "\"name\": \"Shield\",\n      \"kind\": \"schema\"");
        StringAssert.Contains(layout, "\"name\": \"Shield\",\n      \"kind\": \"message\"");
    }

    [TestMethod]
    public void WireCodeCountsOnlyTheModelGroupsItConvertsTo()
    {
        const string shield = "schema :Shield as { maxShield: :Number between 0 and 100_000 }\n"
            + "schema :Components as { shield: :Shield optional }\n"
            + "message Shield(range: :Quantity(m) between 0m and 1000m step 1cm)\n"
            + "model(commands) messages ShieldCommands as (Shield)\n"
            + "wire model(commands) messages DroneCommands as (Shield)\n"
            + "model(data) schema :Composition as { components: :Components }\n";
        foreach (var language in Languages)
        {
            // The models of data hold a type Shield too, but the wire code converts only to those of commands.
            var set = GesSchemaSet.Parse(shield);
            var roots = GesSchemaGenerator.WireRoots(set, "default");
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Wire", Models = "Commands", SchemaSet = "Schemas" };
            var wire = GesSchemaGenerator.Generate(set, roots, new GesSchemaParameters(), options);
            StringAssert.Contains(wire, language == GesSchemaLanguage.CSharp ? "ToModel()" : "toModel()");

            // A suffixed wire message converts to its model, which the model generation names with the same suffix.
            var suffixed = GesSchemaGenerator.Generate(set, roots, new GesSchemaParameters(), new GesSchemaGenerateOptions
            {
                Language = language,
                Namespace = "Wire",
                Models = "Commands",
                SchemaSet = "Schemas",
                MessageSuffix = "Message",
            });
            var conversions = Regex.Count(wire, language == GesSchemaLanguage.CSharp ? @"\bToModel\(\)" : @"\btoModel\(\)");
            Assert.IsGreaterThan(0, conversions);
            Assert.AreEqual(conversions, Regex.Count(suffixed, language == GesSchemaLanguage.CSharp ? @"\bToModel\(\)" : @"\btoModel\(\)"));
            StringAssert.Contains(suffixed, "Commands.ShieldMessage");

            // A wire root that reaches data as well puts both groups into the models' namespace, where Shield collides
            // unless the message types take a suffix.
            var both = GesSchemaSet.Parse(shield.Replace("schema :Components", "wire schema :Components"));
            var bothRoots = GesSchemaGenerator.WireRoots(both, "default");
            var collision = Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.Generate(
                both, bothRoots, new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = language, Namespace = "Wire", Models = "Commands" }));
            Assert.AreEqual("generate.nameCollision", collision.Code);
            StringAssert.Contains(collision.Message, "--message-suffix");
            var apart = GesSchemaGenerator.Generate(both, bothRoots, new GesSchemaParameters(), new GesSchemaGenerateOptions
            {
                Language = language,
                Namespace = "Wire",
                Models = "Commands",
                MessageSuffix = "Message",
            });
            StringAssert.Contains(apart, "Commands.ShieldMessage");
            StringAssert.Contains(apart, "Commands.Shield ");
        }
    }

    [TestMethod]
    public void RoutesWriteMessageSetsWithoutAColon()
    {
        var set = GesSchemaSet.Parse("wire schema :World as { tick: :Number integer between 0 and 255 }\nwire messages Commands as (Fire)\n"
            + "wire message Fire()\nnetwork :Game as {\n  client sends Commands reliable\n  server publishes :World latest\n}\n");
        foreach (var language in Languages)
        {
            var code = GesSchemaGenerator.Generate(set, [":Game"], new GesSchemaParameters(), new() { Language = language });
            StringAssert.Contains(code, "client sends Commands reliable");
            StringAssert.Contains(code, "undecodable Commands");
            StringAssert.Contains(code, "undecodable :World");
            StringAssert.Contains(code, "The message " + (language == GesSchemaLanguage.CSharp ? "<c>Fire</c>" : "`Fire`") + ", read and written");
            Assert.DoesNotMatchRegex(new Regex("[^:]:(Commands|Fire)\\b"), code);
        }
    }
}
