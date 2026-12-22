namespace DataRelay.Engine.Programs.Reading;

// The codes of a transaction's program: its blocks, its values and what they
// may hold. Each is a key the page translates, with its English text in
// web/src/i18n/en.ts; one code per sentence.
public static class ProgramCodes
{
    public const string AddressMissing = "config.address.missing";
    public const string AddressInvalid = "config.address.invalid";
    public const string LengthMissing = "config.length.missing";
    public const string ArrayElementsRange = "config.array.elementsRange";
    public const string ArrayStartWithoutElements = "config.array.startWithoutElements";
    public const string ArrayStartRange = "config.array.startRange";
    public const string LengthTooLong = "config.length.tooLong";
    public const string LengthNotApplicable = "config.length.notApplicable";
    public const string LiteralTypeUnsupported = "config.literal.typeUnsupported";
    public const string LiteralInvalid = "config.literal.invalid";
    public const string DuplicateParameter = "config.duplicate.parameter";
    public const string DuplicateVariableName = "config.duplicate.variableName";
    public const string DuplicateAddress = "config.duplicate.address";
    public const string MissingReset = "config.missing.reset";
    public const string MissingParameter = "config.missing.parameter";
    public const string MissingVariable = "config.missing.variable";
    public const string MissingTag = "config.missing.tag";
    public const string SourceBothOrNeither = "config.source.bothOrNeither";
    public const string SourceNoValue = "config.source.noValue";
    public const string SourceDatumIntoParameter = "config.source.datumIntoParameter";
    public const string SourceValueForParameter = "config.source.valueForParameter";
    public const string SourceDatumIntoVariable = "config.source.datumIntoVariable";
    public const string SourceValueForVariable = "config.source.valueForVariable";
    public const string SourceDatumIntoTag = "config.source.datumIntoTag";
    public const string SourceValueForTag = "config.source.valueForTag";
    public const string ConditionTooManyBlocks = "config.condition.tooManyBlocks";
    public const string ConditionMissing = "config.condition.missing";
    public const string ConditionTooDeep = "config.condition.tooDeep";
    public const string ConditionNotOneOf = "config.condition.notOneOf";
    public const string ConditionEmptyCombination = "config.condition.emptyCombination";
    public const string ConditionComparisonMissing = "config.condition.comparisonMissing";
    public const string ConditionCompareNeedsNumber = "config.condition.compareNeedsNumber";
    public const string ConditionCompareNeedsValue = "config.condition.compareNeedsValue";
    public const string ConditionEventUnderNot = "config.condition.eventUnderNot";
    public const string ConditionEventKindMissing = "config.condition.eventKindMissing";
    public const string ConditionEventNeedsBool = "config.condition.eventNeedsBool";
    public const string ScopePacketTaken = "config.scope.packetTaken";
    public const string ScopeNameTaken = "config.scope.nameTaken";
    public const string ScopeVariableCannotHold = "config.scope.variableCannotHold";
    public const string ScopeVariableCannotHoldArray = "config.scope.variableCannotHoldArray";
    public const string EndUnanswered = "config.end.unanswered";
    public const string EndResetNeedsValue = "config.end.resetNeedsValue";
    public const string EndMustBeBool = "config.end.mustBeBool";
    public const string EndMustBeInteger32 = "config.end.mustBeInteger32";
    public const string EndMustBeText = "config.end.mustBeText";
    public const string ExecuteOutputTwice = "config.execute.outputTwice";
    public const string ExecutePacketOutputNotText = "config.execute.packetOutputNotText";
    public const string ExecuteOutputDropped = "config.execute.outputDropped";
    public const string ExecuteInputOneOf = "config.execute.inputOneOf";
    public const string ExecutePacketInputNotText = "config.execute.packetInputNotText";
    public const string ExecutePacketMayOutgrow = "config.execute.packetMayOutgrow";
    public const string ExecuteInputMayNotFit = "config.execute.inputMayNotFit";
    public const string PacketUnknown = "config.packet.unknown";
    public const string ProgramStartMissing = "config.program.startMissing";
    public const string ProgramUnusedValue = "config.program.unusedValue";
    public const string ProgramTooManyVariables = "config.program.tooManyVariables";
    public const string ProgramTooManySteps = "config.program.tooManySteps";
    public const string ProgramTooManyTags = "config.program.tooManyTags";
    public const string ProgramBlockNotOneOf = "config.program.blockNotOneOf";
    public const string ProgramNotDeclared = "config.program.notDeclared";
    public const string ProgramVariableTypeUnsupported = "config.program.variableTypeUnsupported";
    public const string ProgramRunTooLong = "config.program.runTooLong";
    public const string ProgramOverclockNotAllowed = "config.program.overclockNotAllowed";
    public const string ProgramOverclockNotOffered = "config.program.overclockNotOffered";
    public const string ReadNoTags = "config.read.noTags";
    public const string WriteNoTags = "config.write.noTags";
    public const string WritePacketKeyOnly = "config.write.packetKeyOnly";
    public const string WritePacketNoKey = "config.write.packetNoKey";
}
