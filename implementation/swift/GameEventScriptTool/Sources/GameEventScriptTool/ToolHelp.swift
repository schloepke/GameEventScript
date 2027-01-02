// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

enum ToolHelp {
    static let overview = #"""
        Game Event Script CLI

        Usage:
          ges [--help | --version]
          ges compile <source.ges> [more.ges ...] [-o <output.gesb>] [--schema <file.gess> ...] [--no-debug] [-v | -q]
          ges check <source.ges> [more.ges ...] [--schema <file.gess> ...] [-v | -q]
          ges run <source.ges> [more.ges ...] [--schema <file.gess> ...] [--scenario <scenario.ges>] [--seed <integer>]
          ges run <program.gesb> [more.gesb ...] [--schema <file.gess> ...] [--args <text> ...] [--seed <integer>]
          ges run <program files ...> [--color] -- <text> ...
          ges run --interactive [--color] [program files ...]
          ges dump <program.gesb> [-o <output.gesa>] [--addresses]
          ges bench <program.gesb> [--entry <name>] [--warmup <count>] [--iterations <count>] [--json]
          ges format <file|directory> [more ...] [--check] [--indent-size <n>] [--max-line-length <n>] [-q]
          ges document check <data.gesd> [more.gesd ...] [--schema <file.gess> ...] [-q]
          ges document format <data.gesd> [--schema <file.gess> ...] [--blocks] [-o <output.gesd>] [--color]
          ges store export <store.gesd> [more.gesd ...] --schema <file.gess> ... [--format json] [-o <output.json>]
          ges schema <check|format|hash|canonical|dump|layout|generate> <schema.gess> ...
          ges schema builtin [<Name>]
          ges build [<build.gesd>] [<target|step> ...] [--check | --plan | --watch] [--keep-going] [--param <name>=<literal> ...]
          ges launch [<name>] [<build.gesd>] [--no-build | --watch] [--plan] [--<parameter> <value> ...] [-- <argument> ...]

        Commands:
          compile     Compile UTF-8 source files together to .gesb. Use 'ges compile --help' for options.
          check       Validate source files without writing a binary. Use 'ges check --help' for options.
          run         Run Main(args), an event scenario, or the event console. Use 'ges run --help' for options.
          dump        Dump a .gesb file as GESA text. Use 'ges dump --help' for options.
          bench       Measure the steady state of a compiled program in this process. Use 'ges bench --help' for options.
          format      Lay out scripts, schemas and documents in place. Use 'ges format --help' for options.
          document    Check or format GES documents (.gesd). Use 'ges document --help' for options.
          store       Export the entries of GES store files as JSON. Use 'ges store --help' for options.
          schema      Check, format or hash GES schemas (.gess), dump binary data, and generate code. Use 'ges schema --help' for options.
          build       Run the steps of a build file (build.gesd) in dependency order. Use 'ges build --help' for options.
          launch      Build a launch's target and run its processes together. Use 'ges launch --help' for options.

        Options:
          -h, --help  Show this help.
          --version   Show the tool version.
        """#
    static let build = #"""
        Usage:
          ges build [<build.gesd>] [<target|step> ...] [--check | --plan | --watch] [--keep-going] [--force]
                    [--param [<set>.]<name>=<literal> ...] [--set <name>=<value> ...]

        Options:
          --check             Write nothing: compare what each step would write with its files and run the
                              checks; outdated files fail the build. Implies --keep-going.
          --plan              Print the commands that the steps run, one 'ges' line each, without running them.
          --keep-going        After a failed step, go on with the steps that do not depend on it.
          --force             Run every selected step, also those that are up to date.
          --watch             After the build, watch the steps' input files and the build file, and build
                              the steps whose inputs change, with the steps that depend on them, again.
          --param <n>=<v>     Bind the parameter n of every selected set whose sources declare it to the literal v;
                              <set>.<n>=<v> binds it in that set only. Repeatable.
          --set <n>=<v>       Give the variable n the text v, over its environment variable, build.local.gesd
                              and its defaults. Repeatable.
          -h, --help          Show this help.

        The build file is the argument ending in .gesd, otherwise build.gesd in the current directory.
        Its document check runs first, then the build validation; every error of either stops the
        build before a step runs. Without a target or step, the target default is built, or every
        step if there is none. A name is looked up as a target first, then as a step; the build
        selects its steps and everything they depend on, and runs them in dependency order, ties in
        file order. Paths in the file are relative to it; the CLI prints them relative to the current
        directory. A run step starts its program without a shell and prefixes each line of its output
        with the step's name; under --check it is skipped unless it says checks: true. A copy step
        writes the files whose bytes or permissions differ. A headers step checks that files hold the
        lines of a header; with tracked: true it asks git which files it tracks. Texts name variables as
        {name}; a variable without a value fails only the steps that run and use it. A step whose arguments, input files
        and outputs are unchanged since its last successful run prints 'up to date' instead of running;
        .ges-build/state.json beside the build file keeps its key, and a run step without inputs always
        runs. Ctrl-C stops the running program and exits with 130. With --watch the CLI checks the
        inputs every 250 ms and rebuilds 200 ms after the last change; a failed build keeps watching,
        and a changed build file is read again, an invalid one leaving the previous in use.
        """#
    static let launch = #"""
        Usage:
          ges launch [<name>] [<build.gesd>] [--no-build | --watch] [--force] [--plan] [--set <name>=<value> ...]
                     [--<parameter> <value> | --<parameter>=<value> | --<flag> ...] [-- <argument> ...]

        Options:
          --no-build          Start the processes without building the launch's target first.
          --force             Run every step of the build, also those that are up to date.
          --watch             Keep running: build the steps whose inputs change again and restart the
                              processes whose restart steps changed their output.
          --plan              Print the commands of the build and the processes' command lines without
                              running them.
          --set <n>=<v>       Give the variable n the text v, over its environment variable, build.local.gesd
                              and its defaults. Repeatable.
          --<parameter> <v>   Give the launch's parameter the text v instead of its default.
          --<flag>            Give the launch's flag, which inserts its value.
          -h, --help          Show this help.

        Without a name, the launches of the build file are listed with their parameters. The build
        file is the argument ending in .gesd, otherwise build.gesd in the current directory; the
        launch's parameters follow its name. A .gesd argument right after --name is the value of
        the launch's parameter name when another argument or build.gesd here gives the build file,
        otherwise, or after a flag, the build file; --name=value always works.
        A launch builds its target as ges build does, skipping the steps that are up to date, then
        starts every process that runs on this system, each without a shell and with standard input
        from the null device, and prefixes each line of their output with the process's name. Texts name variables and the launch's parameters as {name}; an
        argument that is only a parameter with an empty value is left out. The arguments after -- go
        to the process marked rest, otherwise to the first. When one process ends, or on Ctrl-C, all
        processes stop: they get SIGINT, after 5 s SIGTERM, after another 5 s SIGKILL; a second Ctrl-C
        kills them at once. The launch exits with the code of the process that ended (1 if a signal
        ended it), with 130 after Ctrl-C and 143 after SIGTERM. With --watch a process that ends is
        reported and the others keep running; a failed build restarts nothing, a changed build file is
        read again, and the launch runs until Ctrl-C or SIGTERM.
        """#
    static let bench = #"""
        Usage:
          ges bench <program.gesb> [--entry <name>] [--warmup <count>] [--iterations <count>] [--min-time <ms>]
                    [--fresh-instance] [--gc-between] [--per-iteration] [--json]
                    [--seed <integer>] [--max-messages <count>] [--max-steps <count>]

        Measure the steady state of a compiled program in this process: load it once, warm up, then time every run of the
        entry message. The CLI README describes the output, which 'dotnet ges bench' shares.

        Options:
          --entry <name>        Message every run sends (default: Main); Main(args) receives an empty list.
          --warmup <count>      Untimed runs before measuring (default: 50).
          --iterations <count>  Timed runs (default: 50).
          --min-time <ms>       Continue warming up until this many milliseconds have passed.
          --fresh-instance      Create the Host and instance for every run; their creation is timed separately.
          --gc-between          Collect garbage before every run, untimed (no effect: Swift uses reference counting).
          --per-iteration       List every timed run.
          --json                Print one JSON object instead of text.
          --seed <integer>      Signed 64-bit random seed. Omit for a fresh host seed.
          --max-messages <n>    Maximum processed messages per pump (default: 64).
          --max-steps <n>       Maximum execution steps per handler (default: 100000).
          -h, --help            Show this help.
        """#
    static let compile = #"""
        Usage:
          ges compile <source.ges> [more.ges ...] [-o <output.gesb>] [--schema <file.gess> ...]
                      [--import '<import>' ...] [--open '<import>' ...] [--messages off|warn|error]
                      [--no-debug] [--ranges] [-v | -q]

        Options:
          -o, --output <path>  Output file. Required for multiple sources; otherwise defaults to source.gesb.
          --schema <file.gess> Load a schema set and import its handle types, external types and
                              extension namespaces. Repeatable.
          --import '<import>' Import what the text names instead, as 'import' does in a source, such as
                              '@Target' or 'inbound DamageEvents leading (drone)'. '' imports
                              nothing. It also replaces the messages of 'run', which are imported
                              otherwise: 'inbound Main' and 'outbound Console by name'. Without
                              --schema it names the modules of GES and the CLI, 'ges.geometry',
                              'ges.host' and 'ges.cli'. Repeatable.
          --open '<import>'   Let sources import only what the given texts name; '' opens nothing.
                              Without it everything is open. Repeatable; needs --schema.
          --messages <level>  Report handlers that no message reaches and sends that nothing takes:
                              'off' not at all, 'warn' as warnings (default), 'error' as errors.
          --no-debug          Omit debug symbols, source map, and source archive.
          --ranges            Print where each error and warning ends too: path(line,column,endLine,endColumn).
          -v, --verbose       Include bindings, dependencies, bytecode size, and resource requirements.
          -q, --quiet         Suppress successful compilation output. Errors and warnings are still reported.
          -h, --help          Show this help.
          --                  Treat remaining arguments as file names.

        Sources are compiled together in argument order. File-name patterns such as
        "scripts/*.ges" expand in scalar order; directory wildcards and recursion are not supported.
        Repeated paths are included once, keeping their first position.
        Output directories are created as needed. Existing output is replaced after
        successful compilation. Source files must be UTF-8, with an optional UTF-8 BOM.
        The schema files of --schema are read as one set; file-name patterns expand as for sources.
        """#
    static let check = #"""
        Usage:
          ges check <source.ges> [more.ges ...] [--schema <file.gess> ...] [--import '<import>' ...] [--open '<import>' ...]
                    [--messages off|warn|error] [--ranges] [-v | -q]

        Options:
          --schema <file.gess> Load a schema set and import its handle types, external types and
                              extension namespaces. Repeatable.
          --import '<import>' Import what the text names instead, as 'import' does in a source, such as
                              '@Target' or 'inbound DamageEvents leading (drone)'. '' imports
                              nothing. It also replaces the messages of 'run', which are imported
                              otherwise: 'inbound Main' and 'outbound Console by name'. Without
                              --schema it names the modules of GES and the CLI, 'ges.geometry',
                              'ges.host' and 'ges.cli'. Repeatable.
          --open '<import>'   Let sources import only what the given texts name; '' opens nothing.
                              Without it everything is open. Repeatable; needs --schema.
          --messages <level>  Report handlers that no message reaches and sends that nothing takes:
                              'off' not at all, 'warn' as warnings (default), 'error' as errors.
          --ranges            Print where each error and warning ends too: path(line,column,endLine,endColumn).
          -v, --verbose       Include bindings, dependencies, bytecode size, and resource requirements.
          -q, --quiet         Suppress success output. Errors and warnings are still reported.
          -h, --help          Show this help.
          --                  Treat remaining arguments as file names.

        Sources are compiled and validated together without writing a binary or executing
        handlers. Source order, UTF-8 decoding, and file-name patterns match 'ges compile'.
        Checking does not resolve host extensions, external types or handle resolvers against a runtime registry.
        """#
    static let dump = #"""
        Usage:
          ges dump <program.gesb> [-o <output.gesa>] [--addresses]

        Options:
          -o, --output <path>  Write to a UTF-8 file instead of stdout.
          --addresses         Include zero-based instruction addresses.
          -h, --help          Show this help.
          --                  Treat remaining arguments as file names.

        The binary is validated before producing GESA text. Embedded debug information
        is used when available; source files and host bindings are not required.
        Output directories are created as needed. An existing output file is replaced
        only after successful decoding and dump generation.
        Terminal output uses four-column tab stops; files and redirected output retain tabs.
        """#
    static let run = #"""
        Run Game Event Script programs

        Usage:
          ges run [options] <source.ges> [more.ges ...] [-- <text> ...]
          ges run [options] <program.gesb> [more.gesb ...] [-- <text> ...]
          ges run --interactive [--color] [program files ...]

        Execution mode:
          (default)              Finish initialization, then send Main(args) once.
          --scenario <file.ges>  Run a separate scenario instead of Main. Repeat for combined sources.
          --interactive         Open the event console instead of Main. Initial files are optional.

        Compilation:
          --schema <file.gess>  Load a schema set whose handle types, external types and extension
                                namespaces every compilation imports, including scenarios, :load,
                                :reload, :edit and console input. Repeatable; patterns expand as for
                                sources. Binary programs must import matching handle types.
                                :reload reads the schema files again.
          --import '<import>'   Import what the text names instead, as 'import' does in a source,
                                for all compilations; '' imports nothing. Without --schema it names
                                the modules that GES ships, 'ges.geometry' and 'ges.host'. Repeatable.
          --open '<import>'     Let sources import only what the given texts name; '' opens nothing.
                                Without it everything is open. Repeatable; needs --schema.
          --messages <level>    Report handlers of the sources that no message reaches and sends that
                                nothing takes: 'off' not at all, 'warn' as warnings (default),
                                'error' as errors. The messages of 'run' itself are always known.
                                Only when running Main.

        Main arguments (always Text, in command-line order):
          --arg <text>          Append exactly one value, even if it looks like an option.
          --args <text> ...     Append values until the next option. Negative numbers are values.
          -- <text> ...         Append everything remaining, including option-looking values.
                                No implicit parsing. Use 'parse arg' in the script if needed.

        Output and execution:
          --color               Enable ANSI colors and live input highlighting (unless NO_COLOR is set).
          -v, --verbose         Trace emit, publish, and dispatch on stderr; yellow in colored interactive mode.
          -q, --quiet           Hide completion/load/unload/reload reports; console output, errors and warnings remain visible.
          --profile <report.md> Write an opcode/source-line Markdown profile (batch/scenario only).
          --seed <integer>      Signed 64-bit random seed. Omit for a fresh host seed.
          --max-messages <n>    Maximum processed messages per pump/input (default: 64).
          --max-steps <n>       Maximum execution steps per handler (default: 100000).
          -h, --help            Show this help.

        Examples:
          ges run --color example.ges --args 12 'Hello' 34
          ges run first.gesb second.gesb -- 12 Hello --color
          ges run example.ges --arg hello --arg world
          ges run --interactive --color
          ges run game.ges --scenario scenario.ges --seed 42

        Event console:
          :help                 Show commands, examples, and session behavior.
          :help load            Explain loading a program into the current session.
          :load "extra.gesb"    Add one source or binary file and run its initialization.
          :unload <module|ID>   Detach one loaded program.
          :unloadAll            Detach all programs; keep native console handlers.
          :reload               Re-read active programs on a fresh host. Use :help reload for details.
          :list                 List loaded programs/modules and their IDs.
          :handler              List registered script and native handlers.
          :dump <module|ID>     Show a loaded program as GESA. Use :help dump for details.
          :source <module|ID>   Show current draft or embedded sources. --color highlights source and dumps.
          :show <file>          Show a .ges, .gesa, .gesd or .gess file and mark its errors, without loading it.
          :edit [ID]            Edit scratch 0 or a loaded source program. Use :help edit for details.
          :save [ID]            Save modified drafts; :save 0 "file.ges" saves scratch.
          :quit                 End the session unless there are unsaved changes (or use EOF).
          :quit!                Discard unsaved changes and end the session.

        ConsoleOut(...) writes to stdout; ConsoleErr(...) writes to stderr.
        ErrorCode(code: 0..255) sets the script exit code; nothing resets it to 0.
        All initial Programs load before execution. Sources compile together; binaries
        load independently in input order. Sources and binaries cannot be mixed in one run.
        --scenario and --interactive are mutually exclusive and accept no Main arguments.
        Use './-file.ges' for a program path starting with '-'. No custom extensions,
        external types or handle resolvers are registered; a program that reads handle
        state fails to load. Runtime errors/limits exit with 1; usage errors with 2.
        """#
    static let console = #"""
        GES event console

        Commands:
          :help                 Show this help.
          :help load            Show load behavior and path examples.
          :help dump            Show program/handler inspection and source/dump details.
          :load <file>          Add one .ges or .gesb program; run its initialization.
          :unload <module|ID>   Detach one loaded program.
          :unloadAll            Detach all programs; keep native console handlers.
          :reload               Re-read active programs on a fresh host. Use :help reload for details.
          :list                 List loaded programs/modules and their IDs.
          :handler              List registered script and native handlers.
          :dump <module|ID>    Show a loaded program as GESA, e.g. :dump game or :dump 1.
          :source <module|ID>  Show current draft or embedded sources; --color highlights source and dumps.
          :show <file>         Show a .ges, .gesa, .gesd or .gess file and mark its errors, without loading it.
          :edit [ID]            Edit scratch 0 or a loaded source program. See :help edit.
          :save [ID]            Save modified drafts; :save 0 "file.ges" saves scratch.
          :quit                 End the session unless there are unsaved changes.
          :quit!                Discard unsaved changes and end the session.

        Send messages and inspect values:
          emit Start(value: 41)
          emit Main(args: ["12", "Hello"])
          emit ConsoleOut("Result: ", 1 + 2)
          emit after 0.2s ConsoleOut("Later")
          emit ConsoleErr("Problem found")
          emit ErrorCode(code: 7)
          emit ErrorCode(nothing)

        Main(args) receives a List of Text from the CLI. Parse explicitly when needed:
          let value be parse "12"; emit ConsoleOut(value)
        ConsoleOut writes to stdout, ConsoleErr to stderr. Both concatenate values without
        separators and append a newline; include spaces in your Text values when needed.
        ErrorCode selects the final process status (0..255); nothing resets it to 0.
        These messages do not end a session.

        Draft editing: :edit [ID], :save [ID], :save 0 "file.ges". See :help edit.
        :quit protects unsaved changes; :quit! discards them.

        Session behavior:
          Loaded program handlers and the host's random state persist between inputs.
          Each GES input has its own local scope; local variables/functions do not persist.
          Use :load for persistent handlers. Main is never invoked automatically here.
          Syntax/link/load errors reject the input and allow another command; final exit is 1.
          Runtime errors, output failures, and runtime limits end the session.

        Editing:
          The editor and terminal source/dump displays use a tab width of four columns.
          Delayed output is pumped while waiting for input; unfinished input is preserved.
          Enter submits. Plain/redirected input accepts one line (braces/semicolons allowed).
          With --color and terminal streams: live syntax colors, cursor editing, Up/Down
          history, Ctrl+N to insert a newline, Ctrl+C to cancel, Ctrl+D on empty input to quit.
          Shift+Enter and Alt/Option+Enter also insert a newline when the terminal reports
          their modifiers. Ghostty's default Shift+Enter is supported without remapping.
          In Warp, configure Option as Meta to use Option+Enter. If a terminal sends
          ordinary Enter for a modified key, use Ctrl+N instead.
          --verbose shows emit/publish/dispatch traces; interactive color traces are yellow.
          --quiet hides completion/load/unload/reload reports. Help, prompts, and diagnostics use stderr.
        """#
    static let lifecycle = #"""
        Manage loaded programs

          :unload <module|ID>  Detach one program, selected as with :dump.
          :unloadAll           Detach every program; keep native console handlers.
          :reload              Re-read active programs and initialize them on a fresh host.

        Unloaded programs disappear from :list and :handler. Their IDs are never reused.
        An ambiguous module name requires an ID. Unloading preserves the host's random
        state and script exit code. Use :unloadAll followed by :reload for an empty fresh host.

        :reload reads the original files again, keeping load order, jointly compiled source
        groups, and active IDs. All programs are loaded before initialization is pumped.
        Main is not called. Unloaded programs are not restored. The host uses the original
        limits and seed options; a fixed --seed restarts its sequence. ErrorCode resets to
        zero unless initialization sets it again. Native console handlers are registered once.

        Read/compile/decode/link failures preserve the entire existing session. Runtime
        errors or limits during initialization end the session. Rejected commands make the
        final session exit code 1 even after a successful reload. :reload and :unloadAll
        accept no arguments. --quiet hides successful load/unload/reload status reports.
        """#
    static let load = #"""
        :load <file.ges|file.gesb>

        Add one program to the current host and immediately run its initialization.
        Previously loaded programs remain active. Main is not called automatically.
        Source files compile in memory; binaries are validated and linked before execution.

        Examples:
          :load extra.ges
          :load "programs/combat rules.gesb"
          emit Main(args: ["12", "Hello"])

        Paths are relative to the process working directory. The entire remainder of the
        line is one path; surrounding single/double quotes are optional. Backslashes are
        literal; double a surrounding quote to include that quote in a quoted path.
        Wildcards, shell expansion, and multiple paths are not supported by :load.
        Compile related sources together with 'ges compile' and load the resulting binary.

        Loading is additive: loading the same file again creates another active instance.
        It does not replace the previous instance or share its functions/constants.
        A read/compile/decode/link failure leaves the existing session usable. Runtime
        errors or limits during initialization end the session. Rejected inputs/load
        commands make the final exit code 1, even if later commands succeed.
        """#
    static let editing = #"""
        Edit source drafts without changing original files

          :edit                 Create or reopen scratch 0 in the configured editor.
          :edit 1               Edit a loaded source program; binaries are read-only.
          :edit 1 2             Select source 2 of a jointly compiled program.
          :source [ID|module]   Show the current draft, or embedded source if not edited.
          :dump [ID|module]     Show the last successful compile, with a stale-draft notice.
          :save                 Save all modified file-backed drafts.
          :save 1               Save one program's modified source files.
          :save 0 "file.ges"    Save scratch as a normal program with a fresh positive ID.
          :quit                 Exit only if no unsaved changes remain.
          :quit!                Discard unsaved changes and exit.

        :source and :dump without a selector refer to scratch 0. A missing scratch is an
        error; :edit creates one. A saved scratch becomes a normal program; the next
        :edit creates a new scratch. Module names remain independent of scratch IDs.
        :edit reads the editor's temporary file, compiles the draft, then restarts the
        host using current memory sources/programs. Initializations run again; queued
        messages are discarded and a configured random seed restarts. Preparation errors
        keep the running host; initialization/runtime errors end the session. External
        effects cannot be rolled back. Main is not called automatically.

        Failed drafts remain editable and saveable. :list marks unsaved drafts with *
        and drafts not successfully applied with [draft not applied]. :reload preserves
        unsaved editor drafts; clean file-backed programs are reread from disk. Save refuses external
        file changes and existing scratch destinations. Unload refuses unsaved drafts.
        EOF with unsaved drafts reports a failure for redirected input; terminal EOF
        keeps the prompt open. Use :quit! to discard explicitly.
        EOF waits for scheduled delayed messages before it exits; :quit discards them.
        :save writes UTF-8 without a BOM through a symbolic link to its target and keeps the
        file permissions.

        Editor selection uses GES_EDITOR, then VISUAL, then EDITOR (blank values are skipped).
        Without configuration, the default is nano on macOS/Linux and notepad.exe on Windows.
        For a GES-only setting, use GES_EDITOR='code --wait' or GES_EDITOR=nano. Command
        arguments support quoted paths, without shell expansion. GUI editors must wait
        until the file closes. Message pumping pauses while the editor is open. Only
        :save writes original files. Errors are red with --color unless NO_COLOR is set.
        """#

    static let inspection = #"""
        Inspect the current session

          :list                 List loaded programs, module names, versions, files, and handler counts.
          :handler              List registered script and native handlers with signatures and tag filters.
          :dump <module>        Show the loaded program as GESA, using its exact module name.
          :dump 1              Select a program by its session ID from :list.
          :source <module|ID>  Show current draft or embedded source; defaults to scratch 0.
          :show <file>         Show a .ges, .gesa, .gesd or .gess file and mark its errors, without loading it.

        Numeric IDs select programs; the legacy @1 spelling is also accepted.
        Each successful persistent load receives a stable ID. Jointly compiled sources
        are one program; each loaded binary or :load adds a separate program instance.
        Sources without a module declaration use the compiler's generated anonymous.*
        name; ID is a convenient alternative. If a module name occurs more than once,
        :dump and :source require an ID instead of choosing an instance implicitly.

        :source shows the original source text with a filename heading for each document.
        If the program has no source archive, it reports that without failing the session.
        Use --color for GES source colors and GESA dump colors, including embedded GES.
        NO_COLOR disables both. No source text is reconstructed from bytecode.
        Terminal displays use four-column tab stops; redirected output retains tabs.

        :show reads the file again on each call and selects GES, GESA, GES document or GES
        schema highlighting by its extension. Each error is listed below the text with its line,
        column and code, followed by the line and a caret marker. A GES document reports its
        first reading or construction error; GES source reports its syntax errors or
        single-source rule violations. Errors in the file do not fail the session.

        :handler includes ConsoleOut, ConsoleErr, and ErrorCode. (...) [name-only] matches
        any argument signature; [signature] matches the shown ordered argument labels.
        Matching and excluded tags are shown. Completed initialization handlers, functions,
        predicates, outbound message bindings, and temporary console inputs are not listed.

        These commands write to stderr, even with --quiet, with a blank line before and
        after their output. They do not execute handlers; only :show reads a file.
        An invalid command or missing/ambiguous module is recoverable but makes the final
        session exit code 1, like other rejected console commands.
        """#
    static let format = #"""
        Usage:
          ges format <file|directory> [more ...] [--check] [-q]
                     [--indent-style space|tab] [--indent-size <n>] [--tab-width <n>]
                     [--max-line-length <n>|off] [--end-of-line lf|crlf|cr]
                     [--insert-final-newline true|false]

        Lay out scripts (.ges), schemas (.gess) and documents (.gesd) in place. Only white
        space and line breaks change; words, comments, their order and the line breaks of
        the author stay. Of a directory all files of these kinds are formatted, those of its
        folders included; names that start with a dot and symbolic links are skipped. A file
        with syntax errors stays as it is, its errors are reported and the exit code is 1.

        Options:
          --check              Change nothing; name each file that is not formatted and end
                               with exit code 1 if there is one.
          --indent-style <s>   Indent with 'space' or 'tab'.
          --indent-size <n>    Columns of one level: 4 in scripts, 2 in schemas and documents.
          --tab-width <n>      Columns of a tab; the indent size without it.
          --max-line-length <n> Break lines that are longer, 'off' breaks none (the default).
          --end-of-line <e>    End lines with 'lf' (the default), 'crlf' or 'cr'.
          --insert-final-newline <b> End the last line too: 'true' (the default) or 'false'.
          -q, --quiet          Hide the report of what was formatted.
          -h, --help           Show this help.
          --                   Treat remaining arguments as file names.

        Without an option the '.editorconfig' files above a file decide, by its standard keys
        of the same names (indent_style, indent_size, tab_width, max_line_length, end_of_line,
        insert_final_newline), and without them the defaults. Every other key is ignored.
        """#

    static let document = #"""
        Usage:
          ges document check <data.gesd> [more.gesd ...] [--schema <file.gess> ...] [--param <name>=<literal> ...] [-q]
          ges document check <store.gesd> ... [--schema <file.gess> ...] [--program <file.ges|.gesb> ...] [--store @<Type> ...] [-q]
          ges document format <data.gesd> [--schema <file.gess> ...] [--blocks] [-o <output.gesd>] [--color]

        Commands:
          check   Read GES documents and report every error with its line and column.
          format  Print a GES document as 'ges format' lays it out.

        Options:
          --schema <file.gess> Check each document against the schema its header names, in
                               format before it is laid out; repeatable.
          --param <n>=<v>      Check against the schemas of --schema with the parameter n bound to
                               the literal v, such as worldWidth=2000m; repeatable.
          --blocks             With a schema, print the document anew with records of schemas
                               with a block form as blocks where they read back as the same.
          --program <file>     Read the internal stores of this Program: sources are compiled
                               together, .gesb files are read; repeatable.
          --store @<Type>      Read only this handle type from the store files; repeatable.
          -o, --output <path>  Write the formatted document to a UTF-8 file instead of stdout.
          --color              Color terminal output (unless NO_COLOR is set).
          -q, --quiet          Hide the success report of check.
          -h, --help           Show this help.
          --                   Treat remaining arguments as file names.

        Reading follows the strict document rules: unquoted Text, duplicate keys and
        invalid literals are errors. Formatting changes only white space and line breaks, by
        the '.editorconfig' files above the document; comments stay. An existing output file is
        replaced only after successful reading. With --blocks the document is printed anew in
        the recommended layout: entries keep their order, values its fields read by name are
        written bare, and records of schemas with a block form as blocks wherever reading the
        block back gives the same record. A document with comments, which would be lost, is
        refused (format.comment).

        With --schema, check reads the given files as one schema set and checks every
        document with a header against its schema: :Schema(:Name) names a schema of the
        set, :Schema('file.gess') a file relative to the document that must be one of the
        given files. A schema that the set does not hold is schema.unknownName. Documents
        without a header are only read. A parameter of --param must be declared by a source
        of --schema with a literal of its kind and unit (build.unknownParameter,
        build.parameterType, exit code 2); a bound whose parameter has no value is not checked.

        The CLI also knows GES's own schemas, such as :GesBuild of build files (list them
        with 'ges schema builtin'). A document whose header names one is checked and
        formatted against it without --schema; a schema of --schema of that name comes first.

        A document with a :Store(@Type, ...) header is a store file and needs --schema
        or --program. Check reads all given store files together as the roots of one read
        and reports every error: without --store every handle type their headers name,
        with --store only the named types, which every store file must hold. Imports are
        read relative to the directory of their root file and cannot leave it. Entries
        may pin entries of every type of the read. A document whose header names the state
        of a type the check reads as a store is read as that state, after the stores: its
        references and handles name entries of the stores read, its own type's included, as
        those of a root entry do; when the stores have errors, it is not read. An internal
        type that a Program of --program declares is read against that Program as its host
        loads it: its record constructor fills defaults and checks the field rules. Other
        types come from the schemas of --schema.
        """#

    static let store = #"""
        Usage:
          ges store export <store.gesd> [more.gesd ...] --schema <file.gess> ... [--store @<Type> ...] [--format json] [-o <output.json>]

        Commands:
          export  Read store files and write their entries as one store export.

        Options:
          --schema <file.gess> The schemas that declare the handle types of the stores; repeatable, required.
          --store @<Type>      Export only this handle type; repeatable. Without it, every type the headers name.
          --format json        The export format; json, the default, is the only one.
          -o, --output <path>  Write the export to a UTF-8 file instead of stdout.
          -h, --help           Show this help.
          --                   Treat remaining arguments as file names.

        The given files are the roots of one read, as document check reads them, and every
        error is reported. The export holds one store per handle type in code-point order of
        the type names, each with its entries in id order: the handle with its version, the
        state as a value object of value JSON V1 and the content hash of the state. It is
        compact JSON followed by a line break, the same bytes in every port. Internal types
        of a Program never leave their host and cannot be exported. An existing output file
        is replaced only after a successful read.
        """#
}
