using System.Globalization;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// A tag named by a block, checked the same way wherever it appears.
internal static class ProgramTags
{
    public static PlcTag? Parse(string? written, string? type, int? maxLength, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        return Parse(written, type, maxLength, elements: null, start: null, plc, path, errors);
    }

    // A read's or a write's tag, which may be an array.
    public static PlcTag? Parse(string? written, string? type, int? maxLength, int? elements, int? start, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        string? address = ParseAddress(written, plc.Controller, $"{path}.Address", errors);
        PlcType? parsed = ParseType(type, plc, $"{path}.Type", errors);
        if (parsed is not null)
        {
            CheckLength(parsed, maxLength, plc, path, errors);
        }

        CheckArray(elements, start, plc, path, errors);
        return errors.Count > before || address is null || parsed is null ? null : new PlcTag(address, parsed, maxLength, elements, start ?? 0);
    }

    public static PlcTag? Parse(TagConfig? tag, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        if (tag is null)
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.MissingTag, "The tag is missing."));
            return null;
        }

        return Parse(tag.Address, tag.Type, tag.MaxLength, plc, path, errors);
    }

    // One of the controller's types, which every tag and variable must name.
    public static PlcType? ParseType(string? written, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        string type = FieldRules.Required(written, path, errors);
        return type.Length == 0 ? null : plc.Controller.Types.Parse(type, path, errors);
    }

    private static string? ParseAddress(string? text, IController controller, string path, List<ConfigurationError> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.AddressMissing, "Tag address is missing."));
            return null;
        }

        string? address = controller.Canonical(text);
        if (address is null)
        {
            errors.Add(new ConfigurationError(
                path,
                ProgramCodes.AddressInvalid,
                $"'{text}' is not a {controller.Name} PLC tag; write it as {controller.AddressForm}.",
                new Dictionary<string, object> { ["text"] = text, ["controller"] = controller.Name, ["form"] = controller.AddressForm }));
        }

        return address;
    }

    // A length goes with the types whose size the type alone does not give,
    // as the PLC declares it, and with no other; and it stays within what
    // the controller's type holds.
    public static void CheckLength(PlcType type, int? maxLength, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        IController controller = plc.Controller;
        if (type.TakesLength && maxLength is null or <= 0)
        {
            errors.Add(new ConfigurationError(
                $"{path}.MaxLength",
                ProgramCodes.LengthMissing,
                $"{type} needs a positive MaxLength matching the length declared on the PLC.",
                new Dictionary<string, object> { ["type"] = type.Name }));
        }
        else if (type.TakesLength && type.LongestText is int max && maxLength > max)
        {
            errors.Add(new ConfigurationError(
                $"{path}.MaxLength",
                ProgramCodes.LengthTooLong,
                $"A {type} holds at most {max} characters on a {controller.Name} PLC.",
                new Dictionary<string, object> { ["type"] = type.Name, ["max"] = max, ["controller"] = controller.Name }));
        }
        else if (!type.TakesLength && maxLength is not null)
        {
            errors.Add(new ConfigurationError(
                $"{path}.MaxLength",
                ProgramCodes.LengthNotApplicable,
                $"MaxLength applies to text only, not to {type}.",
                new Dictionary<string, object> { ["type"] = type.Name }));
        }
    }

    // An array names how many elements it takes, within what one message of
    // the station's protocol carries, and where they begin, counted from its
    // first element.
    private static void CheckArray(int? elements, int? start, PlcRules plc, string path, List<ConfigurationError> errors)
    {
        if (elements is null)
        {
            if (start is not null)
            {
                errors.Add(new ConfigurationError(
                    $"{path}.Start",
                    ProgramCodes.ArrayStartWithoutElements,
                    "Start applies to arrays only: also set Elements."));
            }

            return;
        }

        if (plc.MostArrayElements is not { } most || plc.MostArrayStart is not { } highest)
        {
            return;
        }

        if (elements <= 0 || elements > most)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Elements",
                ProgramCodes.ArrayElementsRange,
                string.Create(CultureInfo.InvariantCulture, $"An array takes from 1 to {most:N0} elements."),
                new Dictionary<string, object> { ["max"] = most }));
        }

        if (start is < 0 || start > highest)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Start",
                ProgramCodes.ArrayStartRange,
                string.Create(CultureInfo.InvariantCulture, $"Start counts from the array's first element: from 0 to {highest:N0}."),
                new Dictionary<string, object> { ["max"] = highest }));
        }
    }
}
