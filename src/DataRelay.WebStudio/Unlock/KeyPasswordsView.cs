namespace DataRelay.WebStudio.Unlock;

// Whether the key passwords are on, and whether this request may change them
// (KeyPasswords.WhyNotHere); as their route and their MCP tool both show it.
public sealed record KeyPasswordsView(bool On, bool ChangeableHere)
{
    public static KeyPasswordsView Of(HttpContext context, KeyPasswords passwords)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(passwords);
        return new KeyPasswordsView(passwords.On, passwords.WhyNotHere(context) is null);
    }
}
