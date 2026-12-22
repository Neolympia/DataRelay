using System.Globalization;
using System.Text.RegularExpressions;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Testing;

// The types of the test provider, written as a word for the family with a
// length in brackets for text and bytes ("whole", "text", "text(8)"), and
// "small" for a whole number of at most 32767 either way, which no real
// database writes. A parameter is shown with a # before it, which a
// station may write or leave out.
public sealed partial class TestParameterTypes : IParameterTypes
{
    public const string TypeUnknown = "test.typeUnknown";

    public static TestParameterTypes Instance { get; } = new();

    private static readonly Dictionary<string, ValueFamily> Words = new(StringComparer.Ordinal)
    {
        ["flag"] = ValueFamily.Logical,
        ["whole"] = ValueFamily.WholeNumber,
        ["real"] = ValueFamily.RealNumber,
        ["text"] = ValueFamily.Text,
        ["bytes"] = ValueFamily.Binary,
        ["moment"] = ValueFamily.Moment,
        ["time"] = ValueFamily.TimeOfDay,
        ["offset"] = ValueFamily.MomentWithOffset
    };

    // It has no text on the page, so its label is shown as it comes.
    public string Label => "Test type";

    public string UnboundedText => "text";

    public ParameterType? Parse(string? text, string path, List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        Match match = Shape().Match(text ?? string.Empty);
        if (match.Success && Words.TryGetValue(match.Groups["word"].Value, out ValueFamily family))
        {
            bool sized = family is ValueFamily.Text or ValueFamily.Binary;
            string length = match.Groups["length"].Value;
            if (length.Length == 0 || sized)
            {
                return new TestParameterType(family, length.Length == 0 ? null : int.Parse(length, CultureInfo.InvariantCulture));
            }
        }
        else if (match.Success && match.Groups["word"].Value == "small" && match.Groups["length"].Value.Length == 0)
        {
            return new TestParameterType(ValueFamily.WholeNumber, null, short.MaxValue);
        }

        errors.Add(new ConfigurationError(path, TypeUnknown, $"'{text}' is no test type.", new Dictionary<string, object> { ["text"] = text ?? string.Empty }));
        return null;
    }

    public string Shown(string parameter) => "#" + parameter;

    public string Named(string written) => written.Trim().TrimStart('#');

    // The type as written, or null when it is none, as a signature reader
    // gives a type the provider cannot pass.
    public static ParameterType? Read(string text) => Instance.Parse(text, string.Empty, []);

    [GeneratedRegex(@"^(?<word>[a-z]+)(\((?<length>[1-9][0-9]{0,3})\))?$")]
    private static partial Regex Shape();
}
