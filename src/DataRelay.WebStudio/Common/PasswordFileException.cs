namespace DataRelay.WebStudio.Common;

public sealed class PasswordFileException(PasswordFileRefusal refusal, Exception? inner = null)
    : Exception($"The file under a password was refused: {refusal}.", inner)
{
    public PasswordFileRefusal Refusal { get; } = refusal;
}
