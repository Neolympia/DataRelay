using DataRelay.Engine.Dispatch;

namespace DataRelay.WebStudio.Certificates;

public static class CertificatesSetup
{
    // https is DataRelay's own HTTPS certificate, which only the start knows
    // how to find; the protocols' own come from the engine.
    public static IServiceCollection AddCertificates(this IServiceCollection services, IOwnHttpsCertificate https)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider => new OwnCertificateList(
            provider.GetRequiredService<ProtocolOwnCertificates>(),
            https,
            TimeProvider.System));
        services.AddSingleton<CertificateChanges>();
        return services;
    }
}
