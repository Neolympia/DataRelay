namespace DataRelay.WebStudio.Hosting;

// Where other computers reach the studio, and the certificate it shows them
// there. Both or neither: the network is never offered without HTTPS.
public sealed record HttpsEndpoint(NetworkListening Listening, HttpsCertificate Certificate)
{
    // The address to print for people: the machine's name when every
    // interface listens, since "::" is not somewhere a browser can go.
    public string Url => Listening.OnEveryInterface || Listening.EndPoint.Address.Equals(System.Net.IPAddress.Any)
        ? $"https://{Environment.MachineName}:{Listening.EndPoint.Port}"
        : $"https://{Listening.EndPoint}";
}
