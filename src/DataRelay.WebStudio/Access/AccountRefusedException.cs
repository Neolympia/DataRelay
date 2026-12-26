using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Access;

// A change to the accounts that the rules do not allow. It carries the same
// code and values a Refusal does, so an endpoint passes it on as it is.
public sealed class AccountRefusedException : Exception
{
    public AccountRefusedException(string code, string message, IReadOnlyDictionary<string, object>? values = null)
        : base(message)
    {
        Code = code;
        Values = values;
    }

    public string Code { get; }

    public IReadOnlyDictionary<string, object>? Values { get; }

    private Refusal ToRefusal() => new(Code, Message, Values);

    // Runs a change to the accounts and turns a refusal of it into the answer
    // its route and its MCP tool share: the code and values the page
    // translates, with a status that says what kind of no it is.
    public static async Task<Reply> ReplyAsync(Func<Task<Reply>> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        try
        {
            return await change();
        }
        catch (AccountRefusedException ex)
        {
            return Reply.No(ex.ToRefusal(), ex.Status);
        }
    }

    private int Status => Code switch
    {
        "users.notFound" or "users.keyNotFound" or "users.notAnOwner" => StatusCodes.Status404NotFound,
        "users.nameTaken" or "users.roleNeedsNewAccount" or "access.setupAlreadyDone" => StatusCodes.Status409Conflict,
        "users.notManaged" or "users.roleNotYours" or "access.wrongCredentials" => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status400BadRequest
    };
}
