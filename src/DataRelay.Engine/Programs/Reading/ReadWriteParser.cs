using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// The two blocks that touch the PLC: a read that gathers tags into data
// for the blocks below, and a write that sends data or fixed values back.
internal static class ReadWriteParser
{
    internal static ReadStep? ParseRead(ReadStepConfig read, PlcRules plc, string path, TimeSpan fallback, DataScope scope, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        TimeSpan timeout = BlockRules.Timeout(read.TimeoutMs, fallback, path, errors);
        if (read.Tags is null || read.Tags.Count == 0)
        {
            errors.Add(new ConfigurationError($"{path}.Tags", ProgramCodes.ReadNoTags, "A read names at least one tag."));
            return null;
        }

        List<ReadTag> tags = [];
        for (int i = 0; i < read.Tags.Count; i++)
        {
            string at = $"{path}.Tags[{i}]";
            if (BlockRules.Present(read.Tags[i], at, ProgramCodes.MissingTag, "tag", errors) is not { } config)
            {
                continue;
            }

            string name = FieldRules.Required(config.As, $"{at}.As", errors);
            PlcTag? tag = ProgramTags.Parse(config.Address, config.Type, config.MaxLength, config.Elements, config.Start, plc, at, errors);
            if (tag is not null && name.Length > 0)
            {
                DatumShape shape = DatumShape.Of(tag);
                scope.Assign(name, shape, $"{at}.As", errors);
                tags.Add(new ReadTag(name, tag));
            }
        }

        // A read with a name is a packet too: everything it read, together.
        string packet = read.Name?.Trim() ?? string.Empty;
        if (packet.Length > 0 && errors.Count == before)
        {
            scope.AddPacket(packet, [.. tags.Select(tag => scope.Find(tag.As)!)], $"{path}.Name", errors);
        }

        return errors.Count > before ? null : new ReadStep(packet, tags, timeout);
    }

    internal static WriteStep? ParseWrite(WriteStepConfig write, PlcRules plc, string path, TimeSpan fallback, DataScope scope, List<ConfigurationError> errors)
    {
        int before = errors.Count;
        TimeSpan timeout = BlockRules.Timeout(write.TimeoutMs, fallback, path, errors);
        if (write.Tags is null || write.Tags.Count == 0)
        {
            errors.Add(new ConfigurationError($"{path}.Tags", ProgramCodes.WriteNoTags, "A write names at least one tag."));
            return null;
        }

        string? packetName = string.IsNullOrWhiteSpace(write.FromPacket) ? null : write.FromPacket.Trim();
        Packet? packet = packetName is null ? null : scope.UsePacket(packetName, $"{path}.FromPacket", errors);
        if (packetName is not null && packet is null)
        {
            return null;
        }

        List<WriteTag> tags = [];
        for (int i = 0; i < write.Tags.Count; i++)
        {
            string at = $"{path}.Tags[{i}]";
            if (BlockRules.Present(write.Tags[i], at, ProgramCodes.MissingTag, "tag", errors) is not { } config)
            {
                continue;
            }

            PlcTag? tag = ProgramTags.Parse(config.Address, config.Type, config.MaxLength, config.Elements, config.Start, plc, at, errors);
            if (tag is null)
            {
                continue;
            }

            if (packet is not null)
            {
                if (PacketKey(config, tag, packet, at, errors) is { } key)
                {
                    tags.Add(new WriteTag(tag, key));
                }

                continue;
            }

            DatumShape tagShape = DatumShape.Of(tag);
            ValueSource? source = BlockRules.ParseSource<ValueSource>(
                config.From,
                config.Value,
                at,
                scope,
                errors,
                shape => DataTypes.Fits(shape.Kind, tagShape.Kind),
                text => tag.Elements is null ? PlcLiteral.Of(tag.Type, text) : null,
                SourceTarget.Tag(tagShape.Text),
                datum => new FromData(datum.Name),
                constant => constant);
            if (source is not null)
            {
                tags.Add(new WriteTag(tag, source));
            }
        }

        return errors.Count > before ? null : new WriteStep(write.Name ?? string.Empty, tags, timeout, packetName);
    }

    // From a packet, each tag names its key. A packet a read made is known,
    // so the key and its type are checked now; one a procedure returns is
    // checked as the run goes, where a missing key is an error of the run.
    internal static FromData? PacketKey(WriteTagConfig config, PlcTag tag, Packet packet, string path, List<ConfigurationError> errors)
    {
        if (string.IsNullOrWhiteSpace(config.From) || config.Value is not null)
        {
            errors.Add(new ConfigurationError(
                $"{path}.From",
                ProgramCodes.WritePacketKeyOnly,
                $"When writing from packet '{packet.Name}', each tag names only the key it takes (From).",
                new Dictionary<string, object> { ["name"] = packet.Name }));
            return null;
        }

        string key = config.From.Trim();
        if (packet.Contents is null)
        {
            return new FromData(key);
        }

        Datum? datum = packet.Contents.FirstOrDefault(candidate => candidate.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (datum is null)
        {
            errors.Add(new ConfigurationError(
                $"{path}.From",
                ProgramCodes.WritePacketNoKey,
                $"Packet '{packet.Name}' holds no '{key}'.",
                new Dictionary<string, object> { ["name"] = packet.Name, ["key"] = key }));
            return null;
        }

        DatumShape tagShape = DatumShape.Of(tag);
        if (datum.Shape is { } shape && !DataTypes.Fits(shape.Kind, tagShape.Kind))
        {
            errors.Add(SourceTarget.Tag(tagShape.Text).DatumRefused(key, shape, $"{path}.From"));
            return null;
        }

        return new FromData(datum.Name);
    }
}
