// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tool;

// The schema set of `--schema`, null without the option, with what the sources of a command import: what a host registers of the set
// (null), or with `--import` just what that names, and what `--open` lets them import themselves; null opens everything. Imports of
// `--import` also replace those of the CLI's own messages.
internal sealed class ToolSchemaSet(GesSchemaSet? set, IReadOnlyList<string>? imports, IReadOnlyList<string>? open)
{
    internal GesSchemaSet? Set { get; } = set;

    internal bool HasImports => imports is not null;

    internal GesProgramBuilder Apply(GesProgramBuilder builder)
    {
        if (Set is not null) builder.WithSchemas(Set, open);
        return builder.WithImports([.. imports ?? Registered()]);
    }

    // Every handle type, external type and extension namespace of the set. Messages stay out, because their direction is unknown.
    private IEnumerable<string> Registered()
        => Set is null ? [] : Set.HandleTypes.Select(type => "@" + type.Name).Concat(Set.ExternalTypes.Select(type => ":" + type.Name)).Concat(Set.Extensions.Select(extension => ":" + extension.Namespace).Distinct());
}

// The options `--schema`, `--import`, `--open` and `--messages` of the commands that compile. The given schema sources are read as one schema
// set. The CLI registers no resolver, so only programs that do not read handle state can load.
internal sealed class ToolSchemaOptions
{
    private readonly List<string> _schemas = [];
    private List<string>? _imports;
    private List<string>? _open;

    // The level of `--messages`, or null without the option.
    internal GesMessageStrictness? Messages { get; private set; }

    // Reads one of the options at `index` and its value; false for any other argument. An error is a usage error.
    internal bool Read(string[] arguments, ref int index, out string? error)
    {
        error = null;
        var option = arguments[index];
        if (option == "--messages")
        {
            if (Messages is not null) error = "Specify --messages only once.";
            else if (index + 1 == arguments.Length || Level(arguments[index + 1]) is not { } level) error = "Specify off, warn or error after --messages.";
            else
            {
                Messages = level;
                index++;
            }

            return true;
        }

        if (option is not (ToolSchemas.Option or "--import" or "--open")) return false;
        if (index + 1 == arguments.Length || arguments[index + 1].StartsWith('-') || option == ToolSchemas.Option && string.IsNullOrWhiteSpace(arguments[index + 1]))
        {
            error = option == ToolSchemas.Option ? "Specify a schema path after --schema; prefix a path starting with '-' with './'."
                : $"Specify an import after {option}, such as '@Target' or 'inbound DamageEvents'.";
            return true;
        }

        var value = arguments[++index];
        if (option == ToolSchemas.Option) _schemas.Add(value);
        else
        {
            // An empty text imports or opens nothing, which only a list without entries says.
            var list = option == "--import" ? _imports ??= [] : _open ??= [];
            if (!string.IsNullOrWhiteSpace(value)) list.Add(value);
        }

        return true;
    }

    private static GesMessageStrictness? Level(string text) => text switch
    {
        "off" => GesMessageStrictness.Off,
        "warn" => GesMessageStrictness.Warn,
        "error" => GesMessageStrictness.Error,
        _ => null
    };

    // The usage error of options that need others, or null. `--import` alone names the modules that GES ships.
    internal string? Error => _schemas.Count == 0 && _open is not null ? "--open needs the schemas of --schema." : null;

    internal ToolSchemaSet? Load(ref string? activePath)
        => ToolSchemas.Load(_schemas, ref activePath, _imports, _open);
}

internal static class ToolSchemas
{
    internal const string Option = "--schema";

    internal static ToolSchemaSet? Load(IReadOnlyList<string> arguments, ref string? activePath, IReadOnlyList<string>? imports = null, IReadOnlyList<string>? open = null)
        => Sources(ToolFiles.Disk, arguments, ref activePath) is { } sources ? new ToolSchemaSet(ToolBuiltinSchemas.Parse(sources), imports, open) : imports is null ? null : new ToolSchemaSet(null, imports, open);

    // The strict UTF-8 sources of `--schema`, each named by its path as given or expanded; null without the option.
    internal static GesSchemaSource[]? Sources(ToolFiles files, IReadOnlyList<string> arguments, ref string? activePath)
        => arguments.Count == 0 ? null : Read(files, CompileSources.Expand(arguments), ref activePath);

    // The sources of these files, in which `activePath` names the one being read.
    internal static GesSchemaSource[] Read(ToolFiles files, IReadOnlyList<string> paths, ref string? activePath)
    {
        var sources = new GesSchemaSource[paths.Count];
        for (var index = 0; index < sources.Length; index++)
        {
            activePath = paths[index];
            sources[index] = new GesSchemaSource(paths[index], files.Read(paths[index]));
        }
        return sources;
    }

    // Every error on a line of its own.
    internal static void Report(GesSchemaException exception)
        => ToolFinding.Print(Findings(exception));

    internal static IEnumerable<ToolFinding> Findings(GesSchemaException exception)
        => exception.Diagnostics.Select(error => ToolFinding.Of(error, error.SourceLocation is { Line: not null, Column: not null } location ? location.SourceName : "schema"));

    // The messages of the CLI (`ges.cli`), which its sources handle and send without an import of their own.
    private static readonly string[] CliImports = ["inbound Main from ges.cli", "outbound Console by name from ges.cli"];

    // A compilation with the schemas and imports of the options. The CLI's own messages come with them unless `--import` names all
    // imports; `run` exchanges them with every program and brings them always. Their module can be imported in any case.
    internal static GesProgramBuilder Builder(ToolSchemaSet? schemas, GesMessageStrictness messages, bool isRun)
    {
        var builder = new GesProgramBuilder().WithHostSchemas(ToolBuiltinSchemas.Cli).WithMessageStrictness(messages);
        schemas?.Apply(builder);
        return isRun || schemas is not { HasImports: true } ? builder.WithImports(CliImports) : builder;
    }

    // A host with the native parts of the modules that GES ships, so that it loads what a compilation with `ges.geometry` and `ges.host` accepts.
    internal static GesHostBuilder HostBuilder()
        => GameEventScriptHost.CreateBuilder().WithExternalTypeRegistry(GesGeometryLibrary.ExternalTypes()).WithExtensionRegistry(GesHostLibrary.Extensions(GesGeometryLibrary.Extensions()));

    // Checks every handle type a binary Program imports against the schemas of `--schema`. A type the schemas declare
    // links on a throwaway host whose resolvers are never called, so the comparison is the runtime's own; a type they
    // do not declare fails with the same code. Without `--schema` nothing is checked.
    internal static void CheckImports(GameEventScriptProgram program, ToolSchemaSet? schemas)
    {
        if (schemas?.Set is not { } set) return;
        GesHostBuilder? builder = null;
        foreach (var bind in program.Bindings.Entries)
        {
            if (bind.Kind != GesBinaryBindKind.HandleType) continue;
            var name = program.StringConstants.Resolve(bind.Name);
            var type = set.HandleTypes.FirstOrDefault(candidate => candidate.Name == name)
                ?? throw new GesDynamicLinkException(new GesDiagnostic(
                    GesDiagnosticPhase.Link,
                    GesDiagnosticCodes.LinkMismatchedHandleType,
                    $"The schemas declare no handle type @{name}, which the Program was compiled with.",
                    name,
                    ProgramName: program.ModuleName));
            builder ??= HostBuilder();
            builder.WithHandleResolver(type, UnusedResolver.Instance);
        }
        builder?.Build().Load(program);
    }

    // A loading host with the Programs of `document check --program`, which reads their internal stores. A handle type a
    // Program imports links to a resolver that is never called, as for the import check.
    internal static GameEventScriptHost ProgramHost(IReadOnlyList<GameEventScriptProgram> programs, ToolSchemaSet? schemas)
    {
        var builder = HostBuilder();
        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var program in programs)
            foreach (var bind in program.Bindings.Entries)
            {
                if (bind.Kind != GesBinaryBindKind.HandleType) continue;
                var name = program.StringConstants.Resolve(bind.Name);
                if (schemas?.Set?.HandleTypes.FirstOrDefault(candidate => candidate.Name == name) is { } type && linked.Add(name))
                    builder.WithHandleResolver(type, UnusedResolver.Instance);
            }
        var host = builder.Build();
        foreach (var program in programs) host.Load(program);
        return host;
    }

    private sealed class UnusedResolver : IGesHandleResolver
    {
        internal static readonly UnusedResolver Instance = new();

        public void Resolve(GesHandleResolveCall call) => throw new InvalidOperationException("The import check reads no state.");
    }
}
