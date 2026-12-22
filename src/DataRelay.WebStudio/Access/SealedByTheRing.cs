using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace DataRelay.WebStudio.Access;

// Data Protection's step for encrypting a key's secret, left as it is: the
// whole key is sealed under the data key by SessionKeyRing. Without a step
// named here, Data Protection warns at every new key that it may be kept in
// clear, which is not so.
public sealed class SealedByTheRing : IXmlEncryptor, IXmlDecryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        return new EncryptedXmlInfo(new XElement(plaintextElement), typeof(SealedByTheRing));
    }

    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);
        return new XElement(encryptedElement);
    }
}
