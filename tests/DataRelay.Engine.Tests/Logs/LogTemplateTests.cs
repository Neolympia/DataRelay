using System.Globalization;
using DataRelay.Engine.Logs;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

public sealed class LogTemplateTests
{
    // A template composed again from its values, each written plainly, reads
    // as the logging library writes it: doubled braces as one, alignment to
    // the right and to the left, a value's format in the invariant culture
    // whatever the machine's, a list with commas, nothing as "(null)"; tried
    // under a culture whose decimal mark is a comma. Every entry of every
    // category is composed again so that only its values are hidden: one
    // that read otherwise would make the log disagree with what the code
    // that wrote it said.
    [Theory]
    [InlineData("{A,5}|{B,-5}|{C,8:0.00}")]
    [InlineData("{A:D4} {B} {C:0.0}")]
    [InlineData("{{literal}} and }} around {A} {B} {C}")]
    [InlineData("{L} then {N} then {A}")]
    public void ATemplate_ReadsAsTheLibraryWritesIt(string template)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var library = new Composing();
            Action<ILogger, object?, object?, object?, Exception?> log = LoggerMessage.Define<object?, object?, object?>(LogLevel.Information, default, template);
            if (template.Contains("{L}", StringComparison.Ordinal))
            {
                log(library, Pair, null, 7, null);
            }
            else
            {
                log(library, 42, "x", 3.14159, null);
            }

            string? rendered = LogTemplate.Render(template, library.Values!, (_, value, format) => LogTemplate.Plain(value, format));

            Assert.Equal(library.Message, rendered);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    // A template that is malformed (a brace never closed, an alignment that
    // is no number) or names a value it was not given is not composed: the
    // caller then hides the text the logger composed itself. Composing it
    // anyway would drop or misplace a value of the entry.
    [Theory]
    [InlineData("Station {Station")]
    [InlineData("Station {Station,wide}")]
    [InlineData("Station {Other}")]
    public void AMalformedTemplate_OrAValueNotGiven_IsNotComposed(string template)
    {
        KeyValuePair<string, object?>[] values = [new("Station", "Press4")];

        Assert.Null(LogTemplate.Render(template, values, (_, value, format) => LogTemplate.Plain(value, format)));
    }

    private static readonly int[] Pair = [1, 2];

    // Keeps the values and the text the logging library made of one entry.
    private sealed class Composing : ILogger
    {
        public IReadOnlyList<KeyValuePair<string, object?>>? Values { get; private set; }

        public string? Message { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Values = (IReadOnlyList<KeyValuePair<string, object?>>)state!;
            Message = formatter(state, exception);
        }
    }
}
