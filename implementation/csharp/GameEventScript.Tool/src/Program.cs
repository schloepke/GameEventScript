// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;

namespace GameEventScript.Tool;

internal static class Program
{
    private const string HelpText = """
Game Event Script CLI

Usage:
  dotnet ges [--help | --version]
  dotnet ges compile <source.ges> [more.ges ...] [-o <output.gesb>] [--schema <file.gess> ...] [--no-debug] [-v | -q]
  dotnet ges check <source.ges> [more.ges ...] [--schema <file.gess> ...] [-v | -q]
  dotnet ges run <source.ges> [more.ges ...] [--schema <file.gess> ...] [--scenario <scenario.ges>] [--seed <integer>]
  dotnet ges run <program.gesb> [more.gesb ...] [--schema <file.gess> ...] [--args <text> ...] [--seed <integer>]
  dotnet ges run <program files ...> [--color] -- <text> ...
  dotnet ges run --interactive [--color] [program files ...]
  dotnet ges dump <program.gesb> [-o <output.gesa>] [--addresses]
  dotnet ges bench <program.gesb> [--entry <name>] [--warmup <count>] [--iterations <count>] [--json]
  dotnet ges format <file|directory> [more ...] [--check] [--indent-size <n>] [--max-line-length <n>] [-q]
  dotnet ges document check <data.gesd> [more.gesd ...] [-q]
  dotnet ges document format <data.gesd> [--schema <file.gess> ...] [--blocks] [-o <output.gesd>] [--color]
  dotnet ges store export <store.gesd> [more.gesd ...] --schema <file.gess> ... [--format json] [-o <output.json>]
  dotnet ges schema <check|format|hash|canonical|dump|layout|generate> <schema.gess> ...
  dotnet ges schema builtin [<Name>]
  dotnet ges build [<build.gesd>] [<target|step> ...] [--check | --plan | --watch] [--keep-going] [--param <name>=<literal> ...]
  dotnet ges launch [<name>] [<build.gesd>] [--no-build | --watch] [--plan] [--<parameter> <value> ...] [-- <argument> ...]
  dotnet ges lsp

Commands:
  compile     Compile UTF-8 source files together to .gesb. Use 'dotnet ges compile --help' for options.
  check       Validate source files without writing a binary. Use 'dotnet ges check --help' for options.
  run         Run Main(args), an event scenario, or the event console. Use 'dotnet ges run --help' for options.
  dump        Dump a .gesb file as GESA text. Use 'dotnet ges dump --help' for options.
  bench       Measure the steady state of a compiled program in this process. Use 'dotnet ges bench --help' for options.
  format      Lay out scripts, schemas and documents in place. Use 'dotnet ges format --help' for options.
  document    Check or format GES documents (.gesd). Use 'dotnet ges document --help' for options.
  store       Export the entries of GES store files as JSON. Use 'dotnet ges store --help' for options.
  schema      Check, format or hash GES schemas (.gess), dump binary data, and generate code. Use 'dotnet ges schema --help' for options.
  build       Run the steps of a build file (build.gesd) in dependency order. Use 'dotnet ges build --help' for options.
  launch      Build a launch's target and run its processes together. Use 'dotnet ges launch --help' for options.
  lsp         Run the language server that editors start. Use 'dotnet ges lsp --help' for details.

Options:
  -h, --help  Show this help.
  --version   Show the tool version.
""";

    internal static string Version => typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    private static int Main(string[] arguments)
    {
        // The tool's output, schema hashes and generated code use ASCII digits and signs whatever the system locale, as the
        // Swift CLI does; a locale whose minus sign is U+2212 would otherwise change them.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        if (arguments is ["compile", ..]) return CompileCommand.Run(arguments[1..]);
        if (arguments is ["check", ..]) return CompileCommand.Run(arguments[1..], checkOnly: true);
        if (arguments is ["run", ..]) return RunCommand.Run(arguments[1..]);
        if (arguments is ["dump", ..]) return DumpCommand.Run(arguments[1..]);
        if (arguments is ["bench", ..]) return BenchCommand.Run(arguments[1..]);
        if (arguments is ["format", ..]) return FormatCommand.Run(arguments[1..]);
        if (arguments is ["document", ..]) return DocumentCommand.Run(arguments[1..]);
        if (arguments is ["store", ..]) return StoreCommand.Run(arguments[1..]);
        if (arguments is ["schema", ..]) return SchemaCommand.Run(arguments[1..]);
        if (arguments is ["build", ..]) return BuildCommand.Run(arguments[1..]);
        if (arguments is ["launch", ..]) return LaunchCommand.Run(arguments[1..]);
        if (arguments is ["lsp", ..]) return LspCommand.Run(arguments[1..]);

        if (arguments.Length == 0 || arguments is ["--help"] or ["-h"])
        {
            Console.WriteLine(HelpText);
            return 0;
        }

        if (arguments is ["--version"])
        {
            Console.WriteLine("dotnet ges " + Version);
            return 0;
        }

        Console.Error.WriteLine("Unknown command or arguments. Run 'dotnet ges --help' for usage.");
        return 2;
    }
}
