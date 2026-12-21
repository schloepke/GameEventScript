// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// Executable-only interoperability adapter for date and time text. Writing and reading run through the VM.
internal static class TemporalTextProbe
{
    private static readonly string[] Types = ["Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration"];

    internal static int Run(string input, string output)
    {
        using var requests = JsonDocument.Parse(File.ReadAllText(input));
        var program = new GesProgramBuilder().AddScript(
            "on Probe(value, text, literal) { emit Result(iso: value.iso, formatted: value as :Text, instant: text as :Instant, dateTime: text as :DateTime, " +
            "date: text as :Date, time: text as :Time, yearWeek: text as :YearWeek, yearMonth: text as :YearMonth, duration: text as :Duration, parsed: parse strict literal) }").Compile();
        var host = GameEventScriptHost.CreateBuilder().Build();
        var capture = new Capture();
        host.Subscribe("Result", ["iso", "formatted", "instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration", "parsed"], capture);
        host.Load(program);
        if (host.Start().State != GesStartState.Ready) throw new InvalidOperationException("Probe host failed to start.");
        var responses = new List<object>();
        foreach (var row in requests.RootElement.EnumerateArray())
        {
            var value = row.TryGetProperty("value", out var source) ? Value(source) : GesValue.GesNothing();
            var text = row.TryGetProperty("text", out var textInput) ? textInput.GetString()! : "";
            var literal = row.TryGetProperty("literal", out var literalInput) ? literalInput.GetString()! : "nothing";
            capture.Message = null;
            capture.Count = 0;
            host.Receive(GameEventScriptMessage.Create("Probe", [new("value", value), new("text", GesValue.GesText(text)), new("literal", GesValue.GesText(literal))]));
            if (host.RunToCompletion().State != GesExecutionState.Completed || capture.Count != 1 || capture.Message is not { } result)
                throw new InvalidOperationException("Probe did not produce exactly one result.");
            var reads = new Dictionary<string, string>();
            for (var i = 0; i < Types.Length; i++) reads[Types[i]] = Describe(result.Arguments[2 + i]);
            responses.Add(new
            {
                source = Describe(value),
                iso = result.Arguments[0].IsNothing ? null : result.Arguments[0].AsText(),
                formatted = result.Arguments[1].AsText(),
                reads,
                parsed = Describe(result.Arguments[9])
            });
        }

        File.WriteAllText(output, JsonSerializer.Serialize(responses));
        return 0;
    }

    private static int Part(JsonElement value, string name) => value.GetProperty(name).GetInt32();

    private static long Count(JsonElement value, string name) => value.GetProperty(name).GetInt64();

    // Builds the value from its parts through the public constructors only.
    private static GesValue Value(JsonElement value) => value.GetProperty("type").GetString() switch
    {
        "Instant" => GesValue.GesInstant(GesInstant.FromEpochMilliseconds(Count(value, "epoch"))),
        "DateTime" => GesValue.GesDateTime(new GesDateTime(GesDate.FromDayCount(Count(value, "day")), Time(value))),
        "Date" => GesValue.GesDate(GesDate.FromDayCount(Count(value, "day"))),
        "Time" => GesValue.GesTime(Time(value)),
        "YearWeek" => GesValue.GesYearWeek(new GesYearWeek(Part(value, "weekYear"), Part(value, "week"))),
        "YearMonth" => GesValue.GesYearMonth(new GesYearMonth(Part(value, "year"), Part(value, "month"))),
        "Duration" => GesValue.GesDuration(new GesDuration(Count(value, "months"), Count(value, "days"), Count(value, "milliseconds"))),
        _ => throw new InvalidOperationException("Unknown temporal input type.")
    };

    private static GesTime Time(JsonElement value) => new(Part(value, "hour"), Part(value, "minute"), Part(value, "second"), Part(value, "millisecond"));

    // `Type:count`, a Duration `Duration:months:days:milliseconds`, from the public accessors.
    private static string Describe(GesValue value)
    {
        if (value.IsNothing) return "nothing";
        static string Text(long count) => count.ToString(CultureInfo.InvariantCulture);
        return value.ValueKind switch
        {
            GesBytecodeTypeKind.Instant => "Instant:" + Text(value.AsInstant()!.Value.EpochMilliseconds),
            GesBytecodeTypeKind.DateTime => "DateTime:" + Text(value.AsDateTime()!.Value.MillisecondCount),
            GesBytecodeTypeKind.Date => "Date:" + Text(value.AsDate()!.Value.DayCount),
            GesBytecodeTypeKind.Time => "Time:" + Text(value.AsTime()!.Value.MillisecondOfDay),
            GesBytecodeTypeKind.YearWeek => "YearWeek:" + Text(value.AsYearWeek()!.Value.WeekCount),
            GesBytecodeTypeKind.YearMonth => "YearMonth:" + Text(value.AsYearMonth()!.Value.MonthCount),
            GesBytecodeTypeKind.Duration => "Duration:" + Text(value.AsDuration()!.Value.Months) + ":" + Text(value.AsDuration()!.Value.Days) + ":" + Text(value.AsDuration()!.Value.Milliseconds),
            var kind => "other:" + kind
        };
    }

    private sealed class Capture : IGesNativeMessageHandler
    {
        internal GameEventScriptMessage? Message;
        internal int Count;

        /// <inheritdoc />
        public void Handle(GameEventScriptMessage message, GesContext context)
        {
            Message = message;
            Count++;
        }
    }
}
