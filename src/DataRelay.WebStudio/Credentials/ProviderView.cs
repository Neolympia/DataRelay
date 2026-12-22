namespace DataRelay.WebStudio.Credentials;

// A database provider a credential can be set for: its name, which the
// credential keeps, and its label, the key of its text on the page.
public sealed record ProviderView(string Name, string Label);
