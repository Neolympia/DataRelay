using DataRelay.Engine.Secrets;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// Hands the SDK the password the engine's own private keys are written and
// read under.
internal sealed class KeyPasswordProvider(Secret password) : ICertificatePasswordProvider
{
    public char[] GetPassword(CertificateIdentifier certificateIdentifier) => password.Reveal().ToCharArray();
}
