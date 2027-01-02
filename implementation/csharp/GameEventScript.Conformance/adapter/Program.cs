// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Tests.Conformance;

const int maxBytes = 32 * 1024 * 1024;
var capabilities = new[] { "compiler", "program-binary", "bytecode-snapshot", "host", "vm", "observer", "publish-sink", "external-types", "native-handlers", "value-api", "message-api", "document-api", "schema-api", "network-api", "literal-parsing", "external-values", "network-datagram", "network-encryption", "network-client-stores", "network-server-end", "network-resume", "network-store-views", "network-leases", "network-id-values", "network-id-spelling", "lazy-records", "message-derivation", "temporal", "commit-writer", "extension-check", "external-declarations", "function-calls", "message-check", "editing", "formatting" };
var implementation = new { id = "csharp", version = typeof(GesProgramBuilder).Assembly.GetName().Version!.ToString() };
try
{
    if (args.SequenceEqual(new[] { "--describe" }))
    {
        var supportedKinds = new[] { "bytecodeSnapshot", "compileError", "bytecode", "compileMetadata", "programBinary", "scriptApi", "loadError", "valueApi", "messageApi", "documentApi", "schemaApi", "networkApi", "functionApi", "editing", "formatting" };
        var performanceProfiles = new List<string>();
#if !DEBUG
        performanceProfiles.Add(AllocationObservations.Profile);
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64) performanceProfiles.Add(TimingObservations.Profile);
#endif
        Console.WriteLine(JsonSerializer.Serialize(new { formatVersion = 1, implementation, capabilities, supportedKinds, supportedBinarySteps = true, performanceProfiles }));
        return 0;
    }
    var allocation = args.SequenceEqual(new[] { "--measure" });
    var benchmarkRounds = args.Length == 2 && args[0] == "--benchmark-compile" && int.TryParse(args[1], out var rounds) && rounds is > 0 and <= 1000 ? rounds : 0;
    var syntaxTokens = args.SequenceEqual(new[] { "--syntax-tokens" });
    var syntaxTrees = args.SequenceEqual(new[] { "--syntax-trees" });
    var editingNames = args.SequenceEqual(new[] { "--editing-names" });
    var editingMutants = args.Length == 2 && args[0] == "--editing-mutants" && int.TryParse(args[1], out var mutants) && mutants is > 0 and <= 1000000 ? mutants : 0;
    if (args.Length != 0 && !allocation && benchmarkRounds == 0 && !syntaxTokens && !syntaxTrees && !editingNames && editingMutants == 0)
        throw new ArgumentException("Use no arguments for a JSON batch on stdin, --measure, --benchmark-compile <rounds>, --syntax-tokens, --syntax-trees, --editing-names, --editing-mutants <count>, or --describe.");
    using var input = Console.OpenStandardInput();
    using var buffer = new MemoryStream();
    var chunk = new byte[8192];
    int count;
    while ((count = input.Read(chunk)) != 0)
    {
        if (buffer.Length + count > maxBytes) throw new ArgumentException("Request exceeds 32 MiB.");
        buffer.Write(chunk, 0, count);
    }
    using var document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 64 });
    RejectDuplicateProperties(document.RootElement);
    var request = document.RootElement;
    Fields(request, "formatVersion", "requestDigest", "cases");
    if (request.GetProperty("formatVersion").GetInt32() != 1) throw new ArgumentException("Unsupported protocol version.");
    var digest = Text(request, "requestDigest");
    if (digest.Length != 64 || !digest.All(char.IsAsciiHexDigit)) throw new ArgumentException("Invalid request digest.");
    var cases = request.GetProperty("cases");
    if (cases.ValueKind != JsonValueKind.Array || cases.GetArrayLength() is < 1 or > 10000) throw new ArgumentException("Invalid case batch.");
    var observations = new Dictionary<string, object>(StringComparer.Ordinal);
    // Validate the complete batch before invoking any compiler.
    foreach (var test in cases.EnumerateArray())
    {
        ValidateCase(test, capabilities, allocation);
        if (!observations.TryAdd(Text(test, "id"), null!)) throw new ArgumentException("Duplicate case ID.");
    }
    if (syntaxTokens || syntaxTrees)
    {
        using var tokenOutput = Console.OpenStandardOutput();
        JsonSerializer.Serialize(tokenOutput, new { formatVersion = 1, implementation, sources = syntaxTrees ? SyntaxTokens.RunTrees(cases) : SyntaxTokens.Run(cases) });
        return 0;
    }
    if (editingNames)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { formatVersion = 1, implementation, editing = EditingNames.Run(cases) }));
        return 0;
    }
    if (editingMutants > 0)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { formatVersion = 1, implementation, editing = EditingMutants.Run(cases, editingMutants) }));
        return 0;
    }
    if (benchmarkRounds > 0)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { formatVersion = 1, implementation, benchmark = CompileBenchmark.Run(cases, benchmarkRounds) }));
        return 0;
    }
    foreach (var test in cases.EnumerateArray())
    {
        var id = Text(test, "id");
        var findings = new List<GesDiagnostic>();
        try
        {
            if (allocation)
            {
                observations[id] = Text(test.GetProperty("measurement"), "profile") == TimingObservations.Profile
                    ? TimingObservations.Run(test) : AllocationObservations.Run(test);
                continue;
            }
            if (Text(test, "kind") is "loadError" or "valueApi" or "messageApi" or "documentApi" or "schemaApi" or "networkApi" or "functionApi" or "editing" or "formatting")
            {
                observations[id] = ApiObservations.Run(test);
                continue;
            }
            if (Text(test, "kind") == "programBinary")
            {
                observations[id] = BinaryObservations.Run(test);
                continue;
            }
            if (Text(test, "kind") == "scriptApi")
            {
                var programs = new Dictionary<string, GameEventScriptProgram>(StringComparer.Ordinal);
                foreach (var source in test.GetProperty("sources").EnumerateArray())
                {
                    var programId = source.GetProperty("program").GetString()!;
                    if (!programs.ContainsKey(programId)) programs.Add(programId, AdapterCompiler.Compile(test, programId: programId));
                }
                observations[id] = new { status = "ok", runtime = RuntimeObservations.Run(programs, test.GetProperty("runtime"), AdapterHandles.From(test)) };
                continue;
            }
            var compiled = AdapterCompiler.Compile(test, findings);
            observations[id] = CompilerObservations.Success(Text(test, "kind"), compiled, findings);
        }
        catch (GesCompileException exception)
        {
            if (Text(test, "kind") is "programBinary" or "scriptApi" or "loadError" or "functionApi")
            {
                observations[id] = new { status = "error", detail = "Runtime input compilation failed. " + exception.Message };
                continue;
            }
            observations[id] = new
            {
                status = "compileError",
                detail = "Compilation failed.",
                diagnostics = findings.Concat(exception.Diagnostics.Where(error => error.Phase == GesDiagnosticPhase.Compile)).Select(CompilerObservations.Finding).ToArray()
            };
        }
        catch (Exception exception)
        {
            observations[id] = new { status = "error", detail = exception.Message };
        }
    }
    var output = JsonSerializer.SerializeToUtf8Bytes(new { formatVersion = 1, requestDigest = digest, implementation, capabilities, observations });
    if (output.Length > maxBytes) throw new ArgumentException("Response exceeds 32 MiB.");
    using var stdout = Console.OpenStandardOutput();
    stdout.Write(output);
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 2;
}

static string Text(JsonElement element, string name, bool allowEmpty = false)
{
    var value = element.GetProperty(name);
    if (value.ValueKind != JsonValueKind.String || (!allowEmpty && value.GetString()!.Length == 0)) throw new ArgumentException("Invalid text field: " + name);
    return value.GetString()!;
}

static void Fields(JsonElement element, params string[] allowed)
{
    if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)))
        throw new ArgumentException("Unknown field or invalid object.");
    foreach (var name in allowed) _ = element.GetProperty(name);
}

static void ValidateCase(JsonElement test, IReadOnlyCollection<string> capabilities, bool allocation)
{
    if (allocation && Text(test, "kind") != "scriptApi") throw new ArgumentException("Allocation mode requires script input.");
    var binary = Text(test, "kind") == "programBinary";
    // A handle setup is optional for compiler, loading and script cases.
    var handles = test.TryGetProperty("handles", out var store);
    if (handles)
    {
        if (Text(test, "kind") is not ("scriptApi" or "loadError" or "compileError" or "compileMetadata" or "bytecode" or "bytecodeSnapshot" or "functionApi"))
            throw new ArgumentException("Unexpected handle setup.");
        AdapterHandles.Validate(store);
    }
    // The schemas of the compiler, its standard imports and what is open come together.
    var imports = test.TryGetProperty("schemas", out _);
    if (imports)
    {
        if (Text(test, "kind") is not ("scriptApi" or "loadError" or "compileError" or "compileMetadata" or "bytecode" or "bytecodeSnapshot" or "functionApi" or "editing"))
            throw new ArgumentException("Unexpected import setup.");
        AdapterCompiler.ValidateImports(test);
    }
    void CaseFields(params string[] names) => Fields(test, [.. names, .. handles ? ["handles"] : Array.Empty<string>(), .. imports ? ["schemas", "imports", "open"] : Array.Empty<string>()]);
    if (Text(test, "kind") is "loadError" or "valueApi" or "messageApi" or "documentApi" or "schemaApi" or "networkApi" or "functionApi" or "editing" or "formatting") CaseFields("id", "kind", "sources", "compile", "requires", "api");
    else if (binary) CaseFields("id", "kind", "sources", "compile", "requires", "binary");
    else if (Text(test, "kind") == "scriptApi")
    {
        if (allocation) CaseFields("id", "kind", "sources", "compile", "requires", "runtime", "measurement");
        else CaseFields("id", "kind", "sources", "compile", "requires", "runtime");
    }
    else CaseFields("id", "kind", "sources", "compile", "requires");
    _ = Text(test, "id");
    if (Text(test, "kind") is not ("bytecodeSnapshot" or "compileError" or "bytecode" or "compileMetadata" or "programBinary" or "scriptApi" or "loadError"
        or "valueApi" or "messageApi" or "documentApi" or "schemaApi" or "networkApi" or "functionApi" or "editing" or "formatting"))
        throw new ArgumentException("Unsupported test kind.");
    var sources = test.GetProperty("sources");
    if (sources.ValueKind != JsonValueKind.Array
        || (!binary && Text(test, "kind") is not ("scriptApi" or "valueApi" or "messageApi" or "documentApi" or "schemaApi" or "networkApi" or "functionApi" or "editing" or "formatting") && sources.GetArrayLength() == 0))
        throw new ArgumentException("Sources required.");
    string? program = null;
    foreach (var source in sources.EnumerateArray())
    {
        Fields(source, "name", "program", "text");
        _ = Text(source, "name");
        _ = Text(source, "text", allowEmpty: true);
        var current = Text(source, "program");
        program ??= current;
        if (program != current && Text(test, "kind") != "scriptApi") throw new ArgumentException("Compiler case requires one Program.");
    }
    if (binary)
    {
        var input = test.GetProperty("binary");
        Fields(input, "data", "includeDump", "compareCompiledRuntime", "programVersion", "runtime");
        _ = input.GetProperty("programVersion").GetUInt64();
        var runtime = input.GetProperty("runtime");
        if (runtime.ValueKind != JsonValueKind.Null)
        {
            ValidateRuntime(runtime);
            HostScenario.Validate(runtime, new HashSet<string>(StringComparer.Ordinal) { "main" });
        }
        var bytes = Convert.FromBase64String(Text(input, "data", allowEmpty: true));
        if (bytes.Length > BinaryObservations.MaxResourceBytes) throw new ArgumentException("Binary resource exceeds limit.");
        _ = input.GetProperty("includeDump").GetBoolean();
        if (input.GetProperty("compareCompiledRuntime").GetBoolean() && sources.GetArrayLength() == 0) throw new ArgumentException("Comparison requires sources.");
        if (test.GetProperty("compile").GetProperty("binaryRoundTrip").GetBoolean()) throw new ArgumentException("Binary input cannot request another roundtrip.");
    }
    if (Text(test, "kind") == "scriptApi")
    {
        ValidateRuntime(test.GetProperty("runtime"));
        HostScenario.Validate(test.GetProperty("runtime"), sources.EnumerateArray().Select(s => s.GetProperty("program").GetString()!).ToHashSet(StringComparer.Ordinal));
        if (sources.GetArrayLength() == 0 && test.GetProperty("runtime").GetProperty("nativeHandlers").GetArrayLength() == 0) throw new ArgumentException("Sources or native handlers required.");
    }
    if (Text(test, "kind") == "loadError")
    {
        var api = test.GetProperty("api");
        Fields(api, "limits", "externalTypeRegistry");
        ValidateLimits(api.GetProperty("limits"));
        if (Text(api, "externalTypeRegistry") is not ("environment" or "absent" or "mismatch")) throw new ArgumentException("Unknown external registry mode.");
    }
    if (Text(test, "kind") == "messageApi")
    {
        if (sources.GetArrayLength() != 0) throw new ArgumentException("Message API cannot contain source.");
        MessageApiObservations.Validate(test.GetProperty("api"));
    }
    if (Text(test, "kind") == "valueApi")
    {
        if (sources.GetArrayLength() != 0) throw new ArgumentException("Value API cannot contain source.");
        ValueApiObservations.Validate(test.GetProperty("api"));
    }
    if (Text(test, "kind") == "documentApi")
    {
        if (sources.GetArrayLength() != 0) throw new ArgumentException("Document API cannot contain source.");
        DocumentApiObservations.Validate(test.GetProperty("api"));
    }
    if (Text(test, "kind") == "schemaApi")
    {
        if (sources.GetArrayLength() != 0) throw new ArgumentException("Schema API cannot contain source.");
        SchemaApiObservations.Validate(test.GetProperty("api"));
    }
    if (Text(test, "kind") == "networkApi")
    {
        if (sources.GetArrayLength() != 0) throw new ArgumentException("Network API cannot contain source.");
        NetworkApiObservations.Validate(test.GetProperty("api"));
    }
    if (Text(test, "kind") == "formatting") FormattingObservations.Validate(test.GetProperty("api"));
    if (Text(test, "kind") == "editing") EditingObservations.Validate(test);
    if (allocation && Text(test.GetProperty("measurement"), "profile") == TimingObservations.Profile) TimingObservations.Validate(test);
    else if (allocation) AllocationObservations.Validate(test);
    var options = test.GetProperty("compile");
    Fields(options, ["debugInfo", "binaryRoundTrip", .. options.TryGetProperty("messages", out _) ? ["messages"] : Array.Empty<string>()]);
    _ = GameEventScriptConformanceEnvironment.Strictness(options);
    _ = options.GetProperty("binaryRoundTrip").GetBoolean();
    var debug = options.GetProperty("debugInfo");
    var names = new HashSet<string>(StringComparer.Ordinal);
    foreach (var item in debug.EnumerateArray())
    {
        var name = item.GetString();
        if (name is not ("debugSymbols" or "sourceMap" or "sourceArchive") || !names.Add(name)) throw new ArgumentException("Invalid debug options.");
    }
    var requires = test.GetProperty("requires");
    Fields(requires, "core", "optional");
    foreach (var category in requires.EnumerateObject())
        foreach (var capability in category.Value.EnumerateArray())
            if (!capabilities.Contains(capability.GetString())) throw new ArgumentException("Unsupported required capability.");
}

static void RejectDuplicateProperties(JsonElement element)
{
    if (element.ValueKind == JsonValueKind.Object)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Add(property.Name)) throw new ArgumentException("Duplicate JSON property.");
            RejectDuplicateProperties(property.Value);
        }
    }
    else if (element.ValueKind == JsonValueKind.Array)
    {
        foreach (var child in element.EnumerateArray()) RejectDuplicateProperties(child);
    }
}

static void ValidateRuntime(JsonElement runtime)
{
    Fields(runtime, "limits", "steps", "random", "hostCount", "nativeHandlers", "deferredPrograms", "stepActions", "initializationPump", "publishSink");
    if (Text(runtime, "publishSink") is not ("accept" or "absent" or "reject" or "throw")) throw new ArgumentException("Invalid publish sink mode.");
    if (Text(runtime, "initializationPump") is not ("start" or "completion")) throw new ArgumentException("Invalid initialization pump.");
    NativeHandlers.Validate(runtime.GetProperty("nativeHandlers"));
    if (runtime.GetProperty("hostCount").GetInt32() is < 1 or > 256) throw new ArgumentException("Invalid host count.");
    RuntimeRandom.Validate(runtime.GetProperty("random"));
    ValidateLimits(runtime.GetProperty("limits"));
    var stepIds = new HashSet<string>(StringComparer.Ordinal);
    foreach (var step in runtime.GetProperty("steps").EnumerateArray())
    {
        Fields(step, "id", "input", "pump", "budget", "route");
        var route = step.GetProperty("route");
        if (route.ValueKind != JsonValueKind.Null)
        {
            Fields(route, "source", "route", "latest");
            _ = route.GetProperty("source").GetInt64();
            _ = route.GetProperty("route").GetInt32();
            _ = route.GetProperty("latest").GetBoolean();
        }
        var pump = Text(step, "pump");
        if (pump is not ("completion" or "enqueue" or "frame" or "frames")) throw new ArgumentException("Invalid pump mode.");
        if (pump is "frame" or "frames")
        {
            if (step.GetProperty("budget").GetInt32() <= 0) throw new ArgumentException("Invalid frame budget.");
        }
        else if (step.GetProperty("budget").ValueKind != JsonValueKind.Null) throw new ArgumentException("Unexpected frame budget.");
        if (!stepIds.Add(Text(step, "id"))) throw new ArgumentException("Duplicate step ID.");
        _ = RuntimeValues.DecodeMessage(step.GetProperty("input"));
    }

}

static void ValidateLimits(JsonElement limits)
{
    var allowedLimits = new[]
    {
        "maxProcessedMessagesPerRun", "maxQueuedMessages", "maxExecutionSteps", "maxRegisterValues", "maxLoopIterations", "maxCallDepth",
        "maxRandomScopeDepth", "maxRangeItems", "maxGeneratedCollectionItems", "maxValueDepth", "maxDiceCount", "maxDiceSides", "maxNamedTimers", "maxPendingTransactions",
        "maxTransactionLog", "maxIdempotencyKeys", "maxIdempotencyKeysPerParty", "idempotencyWindowMicroseconds", "maxCompensationImages"
    };
    foreach (var property in limits.EnumerateObject())
    {
        if (!allowedLimits.Contains(property.Name) || property.Value.GetInt32() < (property.Name == "maxCompensationImages" ? 0 : 1)) throw new ArgumentException("Invalid runtime limit.");
        if (property.Name == "maxRandomScopeDepth" && property.Value.GetInt32() > 65535) throw new ArgumentException("Random scope depth exceeds portable bound.");
    }
}
