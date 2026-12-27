using System.Text;
using System.Text.Json.Nodes;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class UserStoreTest : IDisposable
{
    private static readonly AuditActor By = new("Admin", AuditActor.Session, "127.0.0.1");

    private readonly string _directory = Directory.CreateTempSubdirectory("datarelay-users-").FullName;
    private readonly AuditLog _audit;

    public UserStoreTest() => _audit = new AuditLog(Path.Combine(_directory, "audit"), TestSeal.In(_directory), TimeProvider.System);

    private SealedFolder Folder => AccessSetup.FolderIn(_directory, TestSeal.In(_directory));

    private string File => Folder.PathOf(UserStore.FileName);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string OwnerPassword = "the owner's long secret";

    // A store with its first account, Admin, an owner, who makes the changes
    // the tests ask for.
    private async Task<UserStore> OwnedAsync()
    {
        UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);
        await users.AddFirstAsync(By.Name!, OwnerPassword, By, Ct);
        return users;
    }

    private static AuditActor ActingAs(string name) => new(name, AuditActor.Session, "127.0.0.1");

    // A missing users file is a fresh installation with no accounts, not an
    // error. Otherwise the first start, which must lead to creating the first
    // account, would fail.
    [Fact]
    public async Task NoFile_IsAnInstallationWithNoAccounts()
    {
        using UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);

        Assert.True(users.IsEmpty);
    }

    // The store the product opens hashes every new password, of an account
    // added or of a password changed, at the full cost of 600 000 iterations,
    // the count OWASP gives for PBKDF2-SHA256. The tests open theirs at a
    // lower cost; if that cost leaked into the product, a stolen users file
    // would be that much faster to break.
    [Fact]
    public async Task TheProductsStore_HashesNewPasswordsAtTheFullCost()
    {
        using UserStore users = await UserStore.OpenAsync(Folder, _audit, Ct);

        UserAccount added = await users.AddFirstAsync("Mario", "a long enough secret", By, Ct);
        UserAccount changed = await users.SetOwnPasswordAsync(added, "another long secret", By, Ct);

        Assert.StartsWith("pbkdf2-sha256$600000$", added.PasswordHash, StringComparison.Ordinal);
        Assert.StartsWith("pbkdf2-sha256$600000$", changed.PasswordHash, StringComparison.Ordinal);
    }

    // One's own password changes only on the account as it was when the
    // current one was checked: with a password set by somebody else in
    // between the change is refused as a wrong password is, and theirs stays.
    // Risk: whoever learnt the old password, put out by an administrator who
    // sets a new one, gets the account back with a request already under way.
    [Fact]
    public async Task OnesOwnPassword_DoesNotUndoOneSetMeanwhile()
    {
        using UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);
        await users.AddFirstAsync(By.Name!, "the owner's long secret", By, Ct);
        UserAccount verified = await users.AddAsync("Mario", "a secret somebody learnt", Role.Operator, [], By, Ct);
        await users.SetPasswordAsync("Mario", "the one set by the owner", By, Ct);

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetOwnPasswordAsync(verified, "the intruder's new one", By, Ct));

        Assert.Equal("access.wrongCredentials", refused.Code);
        Assert.NotNull(users.SignIn("Mario", "the one set by the owner"));
    }

    // A role the service does not know - a number, a misspelt name - would
    // load and then fail every check of what its holder may do, including the
    // one every change to the accounts makes. The file is refused whole, with
    // its path, before anything runs on it, and a snapshot's reading of it
    // finds no accounts. Tried with 1, a number that is a role's, and 99.
    [Theory]
    [InlineData("99")]
    [InlineData("1")]
    [InlineData("\"Operater\"")]
    public async Task ARoleThatIsNotOneByName_RefusesTheFile(string role)
    {
        string text = $$"""{"schemaVersion":1,"users":[{"name":"Mario","role":{{role}},"grants":[],"passwordHash":"x","stamp":"s"}]}""";
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes(text));

        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct));

        Assert.Contains(File, error.Message, StringComparison.Ordinal);
        Assert.Null(UserStore.AccountsIn(text));
    }

    // A users file is read only when every account in it has a name a new
    // account could be given (a missing one included): opening refuses the
    // file whole with its path, and a snapshot's reading of it finds no
    // accounts. Otherwise an account kept under "..", say, would sign
    // in yet could never be changed or removed through the routes.
    [Theory]
    [InlineData("\".\"")]
    [InlineData("\"..\"")]
    [InlineData("\" Mario\"")]
    [InlineData("\"\"")]
    [InlineData("null")]
    public async Task ANameNoNewAccountCouldHave_RefusesTheFile(string name)
    {
        string text = $$"""{"schemaVersion":1,"users":[{"name":{{name}},"role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}""";
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes(text));

        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct));

        Assert.Contains(File, error.Message, StringComparison.Ordinal);
        Assert.Null(UserStore.AccountsIn(text));
    }

    // An account that was added signs in with its password (the name in any
    // case) after the store is reopened from the file, with the capabilities
    // of its roles; a wrong password or an unknown name does not. If it did
    // not survive, accounts would vanish at every restart.
    [Fact]
    public async Task Added_SignsInAndSurvivesARestart()
    {
        using (UserStore users = await OwnedAsync())
        {
            await users.AddAsync("Mario", "a long enough secret", Role.Integrator, [], By, Ct);
        }

        using UserStore reopened = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);
        UserAccount? user = reopened.SignIn("mario", "a long enough secret");

        Assert.NotNull(user);
        Assert.Contains(Capability.ApplyConfiguration, user.Capabilities);
        Assert.Null(reopened.SignIn("Mario", "the wrong secret!!"));
        Assert.Null(reopened.SignIn("Nobody", "a long enough secret"));
    }

    // Of two first accounts added at once, past any gate in front of the
    // store, one is added and the other refused as the first already
    // existing: each found no account before hashing its password, and the
    // check is made again when the file is written. Otherwise a second
    // owner could be created without signing in.
    [Fact]
    public async Task TwoFirstAccountsAtOnce_AddOneOnly()
    {
        using UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);

        Task<UserAccount>[] adds =
        [
            users.AddFirstAsync("Mario", "a long enough secret", By, Ct),
            users.AddFirstAsync("Luigi", "a long enough secret", By, Ct),
        ];
        Task all = Task.WhenAll(adds);
        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => all);

        Assert.Single(users.All);
        Assert.Equal("access.setupAlreadyDone", refused.Code);
    }

    // The users file keeps a hash of each password and the role, never a
    // password nor the capabilities, which are worked out from the role and
    // the grants each time.
    [Fact]
    public async Task File_HoldsNoPasswordAndNoCapabilities()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);

        string text = Encoding.UTF8.GetString(Folder.Open(UserStore.FileName).Value!);

        Assert.DoesNotContain("a long enough secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("capabilities", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("language", text, StringComparison.Ordinal);
        Assert.Contains("\"Observer\"", text, StringComparison.Ordinal);
    }

    // On disk the accounts file shows nothing of who has access: no name, no
    // role, no hash, so a copy of the disk tells a thief whom to aim at no
    // more than the file's size. Tried with one account, Mario, an Observer.
    [Fact]
    public async Task File_HoldsNothingInClear()
    {
        using UserStore users = await OwnedAsync();
        UserAccount mario = await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);

        string bytes = Encoding.Latin1.GetString(await System.IO.File.ReadAllBytesAsync(File, Ct));

        Assert.DoesNotContain("Mario", bytes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Observer", bytes, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(mario.PasswordHash!, bytes, StringComparison.Ordinal);
    }

    // An accounts file that will not open, whether damaged or sealed under
    // another key, refuses the store with its path, and is never taken for no
    // file: that would offer the first account to whoever came first. Tried
    // with bytes that are no sealed file and with a file sealed under another
    // key.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatWillNotOpen_RefusesTheStore(bool anotherKey)
    {
        if (anotherKey)
        {
            string elsewhere = Path.Combine(_directory, "elsewhere");
            AccessSetup.FolderIn(elsewhere, TestSeal.In(elsewhere)).Write(UserStore.FileName, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"users":[]}"""));
            Folder.Write("first", [1]);
            System.IO.File.Copy(Path.Combine(elsewhere, UserStore.FileName + DataSeal.Extension), File);
        }
        else
        {
            Folder.Write("first", [1]);
            await System.IO.File.WriteAllBytesAsync(File, [1, 2, 3], Ct);
        }

        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct));

        Assert.Contains(File, error.Message, StringComparison.Ordinal);
    }

    // A password shorter than the minimum is refused with its own code and no
    // account is created. Short passwords are the easiest to guess, and the
    // page needs the code to tell the person why.
    [Fact]
    public async Task ShortPassword_IsRefused()
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("Mario", "short", Role.Observer, [], By, Ct));

        Assert.Equal("access.passwordTooShort", refused.Code);
        Assert.Null(users.Find("Mario"));
    }

    // A name that is only "." or "..", for a person or a service, is refused
    // with its own code and no account is created. A name is a segment of the
    // routes' paths, where a URI resolves those two: the account could never
    // be changed or removed from the page or the terminal.
    [Theory]
    [InlineData(".")]
    [InlineData(" .. ")]
    public async Task DotSegmentName_IsRefused(string name)
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException person = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync(name, "a long enough secret", Role.Observer, [], By, Ct));
        AccountRefusedException service = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync(name, Role.Observer, [], By, Ct));

        Assert.Equal("access.nameIsDots", person.Code);
        Assert.Equal("access.nameIsDots", service.Code);
        Assert.Equal([By.Name], users.All.Select(user => user.Name));
    }

    // A new name, of a person or a service, holds letters of any language,
    // digits, spaces and . - _ ' @: a slash, a percent sign, a middle dot, a
    // character that is not drawn or that turns the text around, a mark laid
    // over a letter, a sign of phonetics drawn as a plain letter and half a
    // character are refused with their own code. Risk:
    // two accounts nobody can tell apart in the audit log and the approvals,
    // a name that reads like another way in, or an account no route reaches.
    [Theory]
    [InlineData("line/backup")]
    [InlineData("50%")]
    [InlineData("MES · API key a1b2")]
    [InlineData("Mario\x200B")]
    [InlineData("\x202EoiraM")]
    [InlineData("Mario\x3164")]
    [InlineData("Ma\x0336rio")]
    [InlineData("Mario\xFE0F")]
    [InlineData("Mario\xD800")]
    [InlineData("Mario\x2028Rossi")]
    [InlineData("\x0261iulia")]
    [InlineData("Mari\x1D0F")]
    public async Task ANameWithWhatIsNotSeenOrReadsAsASign_IsRefused(string name)
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException person = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync(name, "a long enough secret", Role.Observer, [], By, Ct));
        AccountRefusedException service = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync(name, Role.Observer, [], By, Ct));

        Assert.Equal("access.nameCharacters", person.Code);
        Assert.Equal("access.nameCharacters", service.Code);
        Assert.Equal([By.Name], users.All.Select(user => user.Name));
    }

    // Letters of two alphabets drawn alike do not go together in one name:
    // tried with a Cyrillic a, a Greek capital omicron, an Armenian o, a
    // Coptic, a Cherokee and a Lisu letter among Latin ones. Risk:
    // a second Mario, drawn exactly as the first, whose approvals and changes
    // are read as his.
    [Theory]
    [InlineData("M\x0430rio")]
    [InlineData("MARI\x039F")]
    [InlineData("Mari\x0585")]
    [InlineData("MARI\x2C9E")]
    [InlineData("\x13AAnna")]
    [InlineData("\xA4EEnna")]
    public async Task ANameOfTwoAlphabetsThatLookAlike_IsRefused(string name)
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync(name, "a long enough secret", Role.Observer, [], By, Ct));

        Assert.Equal("access.nameAlphabets", refused.Code);
    }

    // Names in any one script are accepted, with their accents and vowel
    // signs, and Japanese or Chinese ones beside Latin letters. Risk: people
    // who cannot be called by their own name.
    [Theory]
    [InlineData("José Núñez-Pérez")]
    [InlineData("D'Angelo_2 l.r@plant")]
    [InlineData("Иван Петров")]
    [InlineData("Γιώργος")]
    [InlineData("Արմեն")]
    [InlineData("ᏣᎳᎩ")]
    [InlineData("田中 Taro")]
    [InlineData("नीलेश")]
    [InlineData("김민준")]
    public async Task ANameInAnyLanguage_IsAccepted(string name)
    {
        using UserStore users = await OwnedAsync();

        await users.AddAsync(name, "a long enough secret", Role.Observer, [], By, Ct);

        Assert.Equal(name, users.SignIn(name, "a long enough secret")?.Name);
    }

    // One name typed on another keyboard is the same name: an accent apart
    // from its letter, full width letters, a curved apostrophe, two spaces for
    // one. It is kept in one form, taken only once, and opens the account.
    // Risk: a person who cannot sign in from another computer, or two accounts
    // that read the same.
    [Theory]
    [InlineData("José", "Jose\x0301")]
    [InlineData("Taro", "Ｔａｒｏ")]
    [InlineData("D'Angelo", "D\x2019Angelo")]
    [InlineData("Mario Rossi", "Mario  Rossi")]
    public async Task ANameTypedAnotherWay_IsTheSameName(string kept, string typed)
    {
        using UserStore users = await OwnedAsync();

        UserAccount added = await users.AddAsync(typed, "a long enough secret", Role.Observer, [], By, Ct);
        AccountRefusedException twice = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync(kept, "a long enough secret", Role.Observer, [], By, Ct));

        Assert.Equal(kept, added.Name);
        Assert.Equal("users.nameTaken", twice.Code);
        Assert.Equal(kept, users.SignIn(typed, "a long enough secret")?.Name);
    }

    // Two accounts never share a name, whatever the case, and the refusal has
    // its own code. Otherwise sign-in and the audit log could not tell the
    // two people apart.
    [Fact]
    public async Task SameNameTwice_IsRefused()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("MARIO", "another long secret", Role.Observer, [], By, Ct));

        Assert.Equal("users.nameTaken", refused.Code);
    }

    // A preference set to what it already is writes nothing: any account may
    // ask, as often as it likes, and every change of an account waits for the
    // same turn. Risk: an account that may only look keeping an administrator
    // from closing it.
    [Fact]
    public async Task APreferenceSetToWhatItIs_WritesNothing()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);
        await users.SetLanguageAsync("Mario", "de", Ct);
        byte[] before = await System.IO.File.ReadAllBytesAsync(File, Ct);

        await users.SetLanguageAsync("Mario", "de", Ct);
        byte[] same = await System.IO.File.ReadAllBytesAsync(File, Ct);
        await users.SetLanguageAsync("Mario", "it", Ct);

        Assert.Equal(before, same);
        Assert.NotEqual(before, await System.IO.File.ReadAllBytesAsync(File, Ct));
    }

    // The role, the grants and the password decide access, so changing them
    // ends the sessions the account had; the language and the choice of a
    // still page do not.
    [Fact]
    public async Task Stamp_ChangesWithAccessAndPasswordButNotLanguageOrMotion()
    {
        using UserStore users = await OwnedAsync();
        UserAccount mario = await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);

        await users.SetLanguageAsync("Mario", "de", Ct);
        UserAccount language = users.Find("Mario")!;
        await users.SetStillAsync("Mario", true, Ct);
        UserAccount still = users.Find("Mario")!;
        UserAccount role = await users.SetAccessAsync("Mario", Role.Operator, [], By, Ct);
        UserAccount grant = await users.SetAccessAsync("Mario", Role.Operator, [Grant.TakeSnapshots], By, Ct);
        UserAccount password = await users.SetPasswordAsync("Mario", "another long secret", By, Ct);

        Assert.Equal(mario.Stamp, language.Stamp);
        Assert.Equal(mario.Stamp, still.Stamp);
        Assert.NotEqual(language.Stamp, role.Stamp);
        Assert.NotEqual(role.Stamp, grant.Stamp);
        Assert.NotEqual(grant.Stamp, password.Stamp);
        Assert.NotNull(users.SignIn("Mario", "another long secret"));
        Assert.Null(users.SignIn("Mario", "a long enough secret"));
    }

    // The first account is an owner, and nobody manages their own account:
    // an owner can neither remove nor demote themselves, nor set their own
    // password as somebody else's, each refused as users.notManaged. Since
    // only an owner manages another, an owner is always left; without one,
    // nobody could ever fix the accounts again.
    [Fact]
    public async Task TheFirstAccount_IsAnOwner_WhoNeverManagesThemselves()
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException removed = await Assert.ThrowsAsync<AccountRefusedException>(() => users.RemoveAsync(By.Name!, By, Ct));
        AccountRefusedException demoted = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync(By.Name!, Role.Integrator, [], By, Ct));
        AccountRefusedException password = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetPasswordAsync(By.Name!, "another long secret", By, Ct));

        Assert.Equal(["users.notManaged", "users.notManaged", "users.notManaged"], [removed.Code, demoted.Code, password.Code]);
        Assert.Equal(Role.Owner, users.Find(By.Name!)!.Role);
        Assert.NotNull(users.SignIn(By.Name!, OwnerPassword));
    }

    // Somebody who manages accounts manages only those whose role is below
    // their own, and gives only roles below their own: an administrator
    // changes an integrator, but not another administrator, an owner, an
    // auditor (off the ladder, the owners' alone) or themselves, each refused
    // as users.notManaged; nor makes anybody, new or not, an administrator,
    // an owner or an auditor, refused as users.roleNotYours. Otherwise an
    // administrator could name more administrators, remove the others, or
    // choose who reads the audit log that checks them.
    [Fact]
    public async Task AnAdministrator_ManagesOnlyTheRolesBelow()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Ada", "a long enough secret", Role.Administrator, [], By, Ct);
        await users.AddAsync("Pia", "a long enough secret", Role.Administrator, [], By, Ct);
        await users.AddAsync("Ida", "a long enough secret", Role.Integrator, [], By, Ct);
        await users.AddAsync("Rex", "a long enough secret", Role.Auditor, [], By, Ct);
        AuditActor ada = ActingAs("Ada");

        await users.SetAccessAsync("Ida", Role.Operator, [], ada, Ct);
        string[] notManaged =
        [
            .. await Task.WhenAll(new[] { "Pia", By.Name!, "Rex", "Ada" }.Select(async name =>
                (await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync(name, Role.Observer, [], ada, Ct))).Code))
        ];
        string[] notGiven =
        [
            .. await Task.WhenAll(new[] { Role.Administrator, Role.Owner, Role.Auditor }.Select(async role =>
                (await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Ida", role, [], ada, Ct))).Code)),
            (await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("Eva", "a long enough secret", Role.Administrator, [], ada, Ct))).Code
        ];

        Assert.All(notManaged, code => Assert.Equal("users.notManaged", code));
        Assert.All(notGiven, code => Assert.Equal("users.roleNotYours", code));
        Assert.Equal(Role.Operator, users.Find("Ida")!.Role);
        Assert.Equal(Role.Administrator, users.Find("Pia")!.Role);
        Assert.Null(users.Find("Eva"));
    }

    // An account an administrator manages never becomes an administrator, an
    // owner or an auditor, not even by an owner's hand: refused as
    // users.roleNeedsNewAccount, for a person and for a service, and left as
    // it is. Between roles only owners manage it moves freely, and down it
    // always goes. Raised, it would keep the password or the keys the
    // administrator who managed it set, and they would sign in as the owner
    // it has become.
    [Fact]
    public async Task AnAccountAnAdministratorManages_NeverClimbsOutOfTheirReach()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Ida", "a long enough secret", Role.Integrator, [], By, Ct);
        await users.AddServiceAsync("Mes", Role.Observer, [], By, Ct);
        await users.AddAsync("Ada", "a long enough secret", Role.Administrator, [], By, Ct);
        (string Name, Role Role)[] climbs = [("Ida", Role.Administrator), ("Ida", Role.Owner), ("Ida", Role.Auditor), ("Mes", Role.Administrator), ("Mes", Role.Auditor)];

        foreach ((string name, Role role) in climbs)
        {
            UserAccount before = users.Find(name)!;
            AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync(name, role, [], By, Ct));

            Assert.Equal("users.roleNeedsNewAccount", refused.Code);
            Assert.Equal(before, users.Find(name));
        }

        await users.SetAccessAsync("Ada", Role.Auditor, [], By, Ct);
        await users.SetAccessAsync("Ada", Role.Owner, [], By, Ct);
        await users.SetAccessAsync("Ada", Role.Integrator, [], By, Ct);
        await users.SetAccessAsync("Ida", Role.Operator, [], By, Ct);
    }

    // The roles an account is offered are exactly those the change takes, for
    // whoever asks: tried with every role held, by an owner and by an
    // administrator, for a person and for a service. A role offered and then
    // refused, or kept back though it could be given, would mislead the page
    // and the terminal alike.
    [Fact]
    public async Task TheRolesOfferedForAnAccount_AreThoseTheChangeTakes()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Ada", "a long enough secret", Role.Administrator, [], By, Ct);
        foreach (Role held in Enum.GetValues<Role>())
        {
            await users.AddAsync($"{held}-person", "a long enough secret", held, [], By, Ct);
            if (RoleHierarchy.FitsService(held))
            {
                await users.AddServiceAsync($"{held}-service", held, [], By, Ct);
            }
        }

        foreach (string actor in new[] { By.Name!, "Ada" })
        {
            foreach (UserAccount target in users.All)
            {
                Role[] taken = [.. Enum.GetValues<Role>().Where(role =>
                    Record.Exception(() => users.AccessOrRefuse(target.Name, role, [], ActingAs(actor))) is null)];

                Assert.Equal(taken, RoleHierarchy.RolesFor(users.Find(actor)!, target));
            }
        }
    }

    // Owners manage one another, the one exception to managing only those
    // below: an owner names another, who may set the first one's password and
    // remove them. Otherwise an owner who left, or forgot their password,
    // could never be replaced.
    [Fact]
    public async Task Owners_ManageOneAnother()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Deputy", "a long enough secret", Role.Owner, [], By, Ct);
        AuditActor deputy = ActingAs("Deputy");

        await users.SetPasswordAsync(By.Name!, "a password set by the deputy", deputy, Ct);
        await users.RemoveAsync(By.Name!, deputy, Ct);

        Assert.Equal(["Deputy"], users.All.Select(user => user.Name));
    }

    // A grant goes only to a role on the ladder at or above its own lowest -
    // translating logs from the observer up, taking snapshots and managing
    // certificates from the operator up - and never to an auditor, refused as
    // users.grantDoesNotFit; one the role already holds is not kept. A
    // snapshot taken by somebody who cannot even run a station would be a
    // power with nothing around it, and a grant kept beside the same power of
    // the role would linger after a demotion nobody meant it to survive.
    [Fact]
    public async Task AGrant_GoesNoLowerThanItsRole_AndIsNotKeptWhereTheRoleHoldsIt()
    {
        using UserStore users = await OwnedAsync();

        UserAccount observer = await users.AddAsync("Oli", "a long enough secret", Role.Observer, [Grant.TranslateLogs], By, Ct);
        UserAccount maintainer = await users.AddAsync("Max", "a long enough secret", Role.Maintainer, [Grant.TakeSnapshots, Grant.TranslateLogs], By, Ct);
        AccountRefusedException tooLow = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Oli", Role.Observer, [Grant.TakeSnapshots], By, Ct));
        AccountRefusedException auditor = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("Rex", "a long enough secret", Role.Auditor, [Grant.TranslateLogs], By, Ct));

        Assert.Equal([Grant.TranslateLogs], observer.Grants);
        Assert.Contains(Capability.TranslateLogs, observer.Capabilities);
        Assert.Equal([Grant.TranslateLogs], maintainer.Grants);
        Assert.Equal("users.grantDoesNotFit", tooLow.Code);
        Assert.Equal("users.grantDoesNotFit", auditor.Code);
        Assert.Equal([Grant.TranslateLogs], users.Find("Oli")!.Grants);
        Assert.Null(users.Find("Rex"));
    }

    // Every grant is a power every role that manages accounts holds: the
    // administrator's and the owner's. A grant is given only by somebody who
    // has its power, and the store relies on this instead of checking it; a
    // grant added that an administrator lacked would let them give what they
    // cannot do.
    [Fact]
    public void EveryGrant_IsHeldByEveryRoleThatManagesAccounts()
    {
        Role[] managers = [.. Enum.GetValues<Role>().Where(role => RoleCapabilities.Of(role, []).Contains(Capability.ManageUsers))];

        Assert.Equal([Role.Administrator, Role.Owner], managers);
        Assert.All(managers, role => Assert.All(Enum.GetValues<Grant>(), grant => Assert.Contains(RoleCapabilities.Of(grant), RoleCapabilities.Of(role, []))));
    }

    // A service account is at most an administrator, or an auditor, and never
    // an owner, refused as users.serviceTooHigh, when added and when changed;
    // an administrator service is made by an owner only. An owner that never
    // signs in would answer for the installation with a key nobody watches.
    [Fact]
    public async Task AServiceAccount_IsAtMostAnAdministrator_OrAnAuditor()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Ada", "a long enough secret", Role.Administrator, [], By, Ct);

        UserAccount administrator = await users.AddServiceAsync("Assistant", Role.Administrator, [], By, Ct);
        UserAccount auditor = await users.AddServiceAsync("Siem", Role.Auditor, [], By, Ct);
        AccountRefusedException added = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync("Robot", Role.Owner, [], By, Ct));
        AccountRefusedException changed = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Assistant", Role.Owner, [], By, Ct));
        AccountRefusedException byAda = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync("Robot", Role.Administrator, [], ActingAs("Ada"), Ct));

        Assert.True(administrator.IsService && auditor.IsService);
        Assert.Equal(["users.serviceTooHigh", "users.serviceTooHigh", "users.roleNotYours"], [added.Code, changed.Code, byAda.Code]);
        Assert.Equal(Role.Administrator, users.Find("Assistant")!.Role);
        Assert.Null(users.Find("Robot"));
    }

    // A change is made only by an account that is there when it is made: one
    // removed since its request began is refused as users.actorGone. Otherwise
    // a session read before its account was removed could still change the
    // accounts.
    [Fact]
    public async Task AChangeByAnAccountNoLongerThere_IsRefused()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Ada", "a long enough secret", Role.Administrator, [], By, Ct);
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);
        await users.RemoveAsync("Ada", By, Ct);

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Mario", Role.Operator, [], ActingAs("Ada"), Ct));

        Assert.Equal("users.actorGone", refused.Code);
        Assert.Equal(Role.Observer, users.Find("Mario")!.Role);
    }

    // Who changed which account and how, and never anything of a password:
    // not the password itself, not even its hash.
    [Fact]
    public async Task EveryChangeToTheAccounts_IsRecordedWithoutPasswords()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "the first secret!!", Role.Operator, [], By, Ct);
        await users.SetAccessAsync("Mario", Role.Operator, [Grant.TakeSnapshots], By, Ct);
        await users.SetPasswordAsync("Mario", "the second secret!!", By, Ct);
        await users.SetLanguageAsync("Mario", "it", Ct);
        await users.AddServiceAsync("Mes", Role.Observer, [], By, Ct);
        (_, ApiKey key) = await users.CreateKeyAsync("Mes", "line MES", By, Ct);
        await users.RevokeKeyAsync("Mes", key.Id, By, Ct);
        await users.RemoveAsync("Mario", By, Ct);

        IReadOnlyList<AuditEntry> entries = [.. (await _audit.FindAsync(new AuditQuery(), Ct)).Reverse()];

        Assert.Equal(
            [
                AuditAction.AccountCreated, AuditAction.AccountCreated, AuditAction.RolesChanged, AuditAction.PasswordChanged,
                AuditAction.AccountCreated, AuditAction.KeyCreated, AuditAction.KeyRevoked, AuditAction.AccountRemoved
            ],
            entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal(By, entry.Actor));
        Assert.Equal([new AuditChange("Role", null, "\"Owner\""), new AuditChange("Grants", null, "[]")], entries[0].Changes!);
        Assert.Equal([new AuditChange("Role", "\"Operator\"", "\"Operator\""), new AuditChange("Grants", "[]", """["TakeSnapshots"]""")], entries[2].Changes!);
        Assert.Null(entries[3].Changes);
        Assert.Equal("service", entries[4].Detail);
        Assert.Equal(new AuditChange($"Keys[{key.Id}]", null, "\"line MES\""), Assert.Single(entries[5].Changes!));
        Assert.Equal(new AuditChange($"Keys[{key.Id}]", "\"line MES\"", null), Assert.Single(entries[6].Changes!));
        Assert.Equal("Mario", entries[7].Target);
        Assert.Equal([new AuditChange("Role", "\"Operator\"", null), new AuditChange("Grants", """["TakeSnapshots"]""", null)], entries[7].Changes!);

        string log = string.Concat(Directory.GetFiles(Path.Combine(_directory, "audit")).Select(System.IO.File.ReadAllText));
        Assert.DoesNotContain("secret", log, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(key.Hash, log, StringComparison.OrdinalIgnoreCase);
    }

    // Only changes that happen go into the audit log: a change the account
    // rules refuse - an owner removing themselves, a name already taken -
    // leaves no entry.
    [Fact]
    public async Task ARefusedChangeToTheAccounts_IsNotRecorded()
    {
        using UserStore users = await OwnedAsync();

        await Assert.ThrowsAsync<AccountRefusedException>(() => users.RemoveAsync(By.Name!, By, Ct));
        await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("admin", "a long enough secret", Role.Observer, [], By, Ct));

        Assert.Equal(AuditAction.AccountCreated, Assert.Single(await _audit.FindAsync(new AuditQuery(), Ct)).Action);
    }

    // No change to the accounts happens that the audit log does not hold:
    // when the log cannot be written, the change is refused and the file
    // stays as it was.
    [Fact]
    public async Task WhenTheLogCannotBeWritten_TheAccountsStayAsTheyWere()
    {
        string blocked = Path.Combine(_directory, "blocked");
        System.IO.File.WriteAllText(blocked, "a file where the log's folder should be");
        using var audit = new AuditLog(blocked, TestSeal.In(_directory), TimeProvider.System);
        using UserStore users = await UserStore.OpenAsync(Folder, audit, CheapHashing.Iterations, Ct);

        await Assert.ThrowsAsync<AuditUnavailableException>(() => users.AddFirstAsync("Admin", "a long enough secret", By, Ct));

        Assert.True(users.IsEmpty);
        Assert.False(System.IO.File.Exists(File));
    }

    // Changing an account that does not exist is refused with a not-found
    // code instead of creating it or failing in some other way. A typo in a
    // name must not make an account appear.
    [Fact]
    public async Task UnknownAccount_IsNotFound()
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetPasswordAsync("Nobody", "a long enough secret", By, Ct));

        Assert.Equal("users.notFound", refused.Code);
    }

    // A store is opened at a hashing cost above zero only: zero or a negative
    // count is refused at once, before the users file is looked at (tried with
    // a file that would be refused itself), since a hash made with no
    // iterations would protect no password at all and a store that reads the
    // file first would answer with a fault of the file for a fault of the call.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AHashingCostBelowOne_IsRefused_BeforeTheFileIsRead(int iterations)
    {
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes("{ nope"));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => UserStore.OpenAsync(Folder, _audit, iterations, Ct));
    }

    // A users file is read only when every account in it is whole, not just
    // the first or the last: one account with a name no new account could have,
    // among valid ones, refuses the file whole and a snapshot's reading finds
    // no accounts. Text that is not JSON gives no accounts either. A check that
    // needed only one good account would let an account that can never be
    // changed through the routes in.
    [Fact]
    public async Task OneBadAccountAmongGoodOnes_RefusesTheFile()
    {
        string text = """{"schemaVersion":1,"users":[{"name":"Mario","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"},{"name":"..","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}""";
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes(text));

        await Assert.ThrowsAsync<InvalidDataException>(() => UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct));

        Assert.Null(UserStore.AccountsIn(text));
        Assert.Null(UserStore.AccountsIn("not json"));
    }

    // An account is given only a role and grants that exist, a service as a
    // person: an undefined role is refused with users.roleRequired, an
    // undefined grant with users.grantDoesNotFit, and no account is created
    // or changed. A role the checks do not know would hold no capability and
    // fail every request of its holder in ways nobody can trace.
    [Fact]
    public async Task ARoleOrGrantThatDoesNotExist_IsRefused_ForServicesPeopleAndChanges()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);
        const Role undefined = (Role)99;

        AccountRefusedException service = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync("Robot", undefined, [], By, Ct));
        AccountRefusedException person = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("Anna", "a long enough secret", undefined, [], By, Ct));
        AccountRefusedException changed = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Mario", undefined, [], By, Ct));
        AccountRefusedException grant = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetAccessAsync("Mario", Role.Observer, [(Grant)99], By, Ct));

        Assert.Equal(["users.roleRequired", "users.roleRequired", "users.roleRequired", "users.grantDoesNotFit"], [service.Code, person.Code, changed.Code, grant.Code]);
        Assert.Equal([By.Name, "Mario"], users.All.Select(user => user.Name));
        Assert.Equal(Role.Observer, users.Find("Mario")!.Role);
        Assert.Empty(users.Find("Mario")!.Grants);
    }

    // A users file is read only when each account's role and grants keep the
    // rules a change is held to - a role named, a grant no lower than its
    // role, a service no higher than an administrator - and refused whole
    // otherwise, with its path, and a snapshot's reading of it finds no
    // accounts. A file edited by hand would otherwise bring in what no change
    // could make: an account without its role read as an observer, or a
    // service owner.
    [Theory]
    [InlineData("""{"name":"Mario","grants":[],"passwordHash":"x","stamp":"s"}""")]
    [InlineData("""{"name":"Mario","role":"Observer","grants":["TakeSnapshots"],"passwordHash":"x","stamp":"s"}""")]
    [InlineData("""{"name":"Mario","role":"Owner","grants":[],"stamp":"s"}""")]
    [InlineData("""{"name":"Mario","role":"Observer","passwordHash":"x","stamp":"s"}""")]
    public async Task AnAccountTheRulesRefuse_RefusesTheFile(string account)
    {
        string text = $$"""{"schemaVersion":1,"users":[{"name":"Admin","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"},{{account}}]}""";
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes(text));

        InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() => UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct));

        Assert.Contains(File, error.Message, StringComparison.Ordinal);
        Assert.Null(UserStore.AccountsIn(text));
    }

    // A password of exactly the minimum, 12 characters, is accepted and one
    // character fewer is refused, for a new account and for a password
    // changed, which leaves the old password signing in. Refusing at the
    // minimum itself would turn away the passwords the page tells people are
    // enough; letting one fewer in would weaken every account by a character.
    [Fact]
    public async Task APasswordOfExactlyTheMinimum_IsAccepted_OneFewerIsRefused()
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException shortAdd = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync("Mario", new string('a', 11), Role.Observer, [], By, Ct));
        await users.AddAsync("Mario", new string('a', 12), Role.Observer, [], By, Ct);
        AccountRefusedException shortChange = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetPasswordAsync("Mario", "short", By, Ct));

        Assert.Equal("access.passwordTooShort", shortAdd.Code);
        Assert.Equal("access.passwordTooShort", shortChange.Code);
        Assert.NotNull(users.SignIn("Mario", new string('a', 12)));
        Assert.Null(users.SignIn("Mario", "short"));
    }

    // A name of exactly AccountName.MaxLength characters is accepted and one
    // more is refused with access.nameRequired, and so is a name with a control
    // character among others, for a person and for a service. A name is written
    // to routes, logs and files on one line: the bound is the one the page
    // states, and a control character could split a log line.
    [Fact]
    public async Task ANameAtTheMaximumLength_IsAccepted_OneMoreOrAControlCharacterIsRefused()
    {
        using UserStore users = await OwnedAsync();

        AccountRefusedException tooLong = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddAsync(new string('n', AccountName.MaxLength + 1), "a long enough secret", Role.Observer, [], By, Ct));
        AccountRefusedException control = await Assert.ThrowsAsync<AccountRefusedException>(() => users.AddServiceAsync("Ro\tbot", Role.Observer, [], By, Ct));
        UserAccount longest = await users.AddAsync(new string('n', AccountName.MaxLength), "a long enough secret", Role.Observer, [], By, Ct);

        Assert.Equal("access.nameRequired", tooLong.Code);
        Assert.Equal("access.nameRequired", control.Code);
        Assert.Equal(AccountName.MaxLength, longest.Name.Length);
        Assert.Equal([By.Name, longest.Name], users.All.Select(user => user.Name));
    }

    // A language the studio does not offer is refused with
    // access.languageUnknown and the account keeps the one it had. A language
    // the page has no texts for would leave the person with an interface of
    // keys.
    [Fact]
    public async Task ALanguageThatIsNotOffered_IsRefused_AndTheAccountKeepsItsOwn()
    {
        using UserStore users = await OwnedAsync();
        await users.AddAsync("Mario", "a long enough secret", Role.Observer, [], By, Ct);
        await users.SetLanguageAsync("Mario", "it", Ct);

        AccountRefusedException refused = await Assert.ThrowsAsync<AccountRefusedException>(() => users.SetLanguageAsync("Mario", "xx", Ct));

        Assert.Equal("access.languageUnknown", refused.Code);
        Assert.Equal("it", users.Find("Mario")!.Language);
    }

    // A service account's keys are each its own: a second key joins the first
    // without dropping it, an account the file holds with no keys at all takes
    // its first, revoking one of two leaves the other, and the log names the
    // label of the key revoked, not of the first one the account has. A key
    // dropped by creating another would cut a MES off with nothing in the log
    // to say so, and a wrong label would make the log say another key went.
    [Fact]
    public async Task ServiceKeys_AreKeptApart_ByCreatingAndRevoking()
    {
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"users":[{"name":"Admin","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"},{"name":"Bare","role":"Observer","grants":[],"stamp":"s"}]}"""));
        using UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);
        await users.AddServiceAsync("Mes", Role.Observer, [], By, Ct);

        (_, ApiKey bare) = await users.CreateKeyAsync("Bare", "first", By, Ct);
        (_, ApiKey one) = await users.CreateKeyAsync("Mes", "line one", By, Ct);
        (_, ApiKey two) = await users.CreateKeyAsync("Mes", "line two", By, Ct);
        await users.RevokeKeyAsync("Mes", two.Id, By, Ct);

        Assert.Equal([bare.Id], users.Find("Bare")!.Keys!.Select(key => key.Id));
        Assert.Equal([one.Id], users.Find("Mes")!.Keys!.Select(key => key.Id));
        AuditEntry revoked = (await _audit.FindAsync(new AuditQuery(), Ct)).First(entry => entry.Action == AuditAction.KeyRevoked);
        Assert.Equal(new AuditChange($"Keys[{two.Id}]", "\"line two\"", null), Assert.Single(revoked.Changes!));
    }

    // A key's label is one line of at most 64 characters, refused otherwise
    // with nothing kept, whoever sends it: the page, the terminal or an MCP
    // tool, whose requests may be far larger than the page's. It stays in the
    // accounts' file, read and written whole at every change, and in the audit
    // log, which nothing shortens: long ones would swell both for good.
    [Fact]
    public async Task AKeysLabel_IsOneShortLine()
    {
        using UserStore users = await OwnedAsync();
        await users.AddServiceAsync("Mes", Role.Observer, [], By, Ct);

        AccountRefusedException tooLong = await Assert.ThrowsAsync<AccountRefusedException>(() => users.CreateKeyAsync("Mes", new string('a', 65), By, Ct));
        await Assert.ThrowsAsync<AccountRefusedException>(() => users.CreateKeyAsync("Mes", "line\none", By, Ct));

        Assert.Equal("users.keyLabelTooLong", tooLong.Code);
        Assert.Empty(users.Find("Mes")!.Keys ?? []);
        (_, ApiKey kept) = await users.CreateKeyAsync("Mes", new string('a', 64), By, Ct);
        Assert.Equal(64, kept.Label.Length);
    }

    // A key opens a service's account alone: the same key in a person's
    // account, as a file altered before it is restored may hold it, opens
    // nothing. Risk: a way in that no page shows and no new password closes.
    [Fact]
    public async Task AKeyInAPersonsAccount_OpensNothing()
    {
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes("""{"schemaVersion":1,"users":[{"name":"Admin","role":"Owner","grants":[],"passwordHash":"x","stamp":"s"}]}"""));
        string key;
        using (UserStore users = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct))
        {
            await users.AddServiceAsync("Mes", Role.Observer, [], By, Ct);
            (key, _) = await users.CreateKeyAsync("Mes", "line one", By, Ct);
            Assert.NotNull(users.Authenticate(key));
        }

        JsonNode file = JsonNode.Parse(Folder.Open(UserStore.FileName).Value!)!;
        file["users"]![1]!["passwordHash"] = "x";
        Folder.Write(UserStore.FileName, Encoding.UTF8.GetBytes(file.ToJsonString()));

        using UserStore restored = await UserStore.OpenAsync(Folder, _audit, CheapHashing.Iterations, Ct);
        Assert.False(restored.Find("Mes")!.IsService);
        Assert.Null(restored.Authenticate(key));
    }

    public void Dispose()
    {
        _audit.Dispose();
        Directory.Delete(_directory, recursive: true);
    }
}
