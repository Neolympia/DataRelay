using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Tests.Access;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace DataRelay.WebStudio.Tests.Unlock;

public sealed class KeyUnlockTest : IDisposable
{
    private static readonly KeySlots Slots = CheapHashing.KeySlots;
    private static readonly Secret Password = new("Mario's own long password");

    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-unlock-").FullName;

    private string Stations => LockedKey.StationsIn(_root);

    // The keeper goes by the key file's header: a file kept by the system
    // goes to the system's keeper, a slots file reads as locked until a key
    // is held, then as that key; a system file read meanwhile leaves the key
    // held, and only Forget lets it go. Taking a slots file to the system's
    // keeper would call the key lost; a read of the old file racing the
    // passwords being turned on, dropping the key just held, would lock the
    // running process until a restart.
    [Fact]
    public void TheKeeper_GoesByTheFilesHeader()
    {
        var keeper = new SlotKeeper(new PlainKeyKeeper());
        byte[] key = RandomNumberGenerator.GetBytes(DataSeal.KeySize);
        byte[] slots = Slots.Put(null, key, "Mario", Password);

        Assert.Equal(key, keeper.Unprotect(key));
        Assert.Throws<DataKeyLockedException>(() => keeper.Unprotect(slots));
        keeper.Hold(key);
        Assert.Equal(key, keeper.Unprotect(slots));
        Assert.Equal(key, keeper.Protect(key));

        keeper.Unprotect(key);
        Assert.Equal(key, keeper.Unprotect(slots));
        keeper.Forget();

        Assert.Throws<DataKeyLockedException>(() => keeper.Unprotect(slots));
    }

    // The slots are under the system's protection as well as under the
    // passwords: a data folder copied away from what protects it on its own
    // computer reads as a key that will not open, never as one waiting for a
    // password, and its file shows no slot; where it belongs, the password
    // opens it. Tried with a key handed over and with another in its place.
    // Otherwise whoever copied the folder, or a backup of it, could try an
    // administrator's passwords at leisure, and with one right hold every
    // account, credential and station.
    [Fact]
    public void ACopyOfTheFolder_GivesNoPasswordToGuessAt()
    {
        string stations = LockedKey.StationsIn(_root);
        Directory.CreateDirectory(stations);
        SlotKeeper here = HandedOver("here");
        DataSeal running = SealedUnder(here);
        StationFile.SealedIn(stations, running).Write("line1", [1]);
        new KeyPasswords(running, here, Slots, fromNetwork: false).TurnOn("Mario", Password);

        SlotKeeper elsewhere = HandedOver("elsewhere");
        Assert.Equal(DataKeyState.Unreadable, SealedUnder(elsewhere).KeyState);
        using (var guessing = new KeyUnlock(SealedUnder(elsewhere), elsewhere, Slots, new ManualClock()))
        {
            Assert.Equal(UnlockOutcome.OutOfReach, guessing.TryUnlock("Mario", Password, UnlockWay.Page));
        }

        Assert.DoesNotContain("Slots", Encoding.Latin1.GetString(File.ReadAllBytes(running.KeyFile!)), StringComparison.Ordinal);

        var restarted = new SlotKeeper(here.System);
        DataSeal started = SealedUnder(restarted);
        Assert.Equal(DataKeyState.Locked, started.KeyState);
        using var unlock = new KeyUnlock(started, restarted, Slots, new ManualClock());
        Assert.Equal(UnlockOutcome.Unlocked, unlock.TryUnlock("Mario", Password, UnlockWay.Page));
        Assert.Equal(DataKeyState.Usable, started.KeyState);

        DataSeal SealedUnder(SlotKeeper keeper) => new(Path.Combine(_root, "secrets"), keeper, stations);

        SlotKeeper HandedOver(string name)
        {
            string folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
            File.WriteAllBytes(Path.Combine(folder, HandedOverKeyKeeper.CredentialName), RandomNumberGenerator.GetBytes(DataSeal.KeySize));
            return new SlotKeeper(new HandedOverKeyKeeper(folder));
        }
    }

    // Each way an unlock can be refused is answered with its own code and
    // status, the same on the page and over the channel, since both show
    // their words by the code; tried with every refusal but the shut one,
    // which carries a wait of its own, among them those no real unlock here
    // brings about (another answer being checked, the key's file out of
    // reach). A code lost or shared would leave whoever unlocks with no
    // words, or the wrong ones.
    [Theory]
    [InlineData(UnlockOutcome.Refused, "unlock.refused", StatusCodes.Status403Forbidden)]
    [InlineData(UnlockOutcome.Busy, "unlock.busy", StatusCodes.Status409Conflict)]
    [InlineData(UnlockOutcome.AlreadyUnlocked, "unlock.alreadyUnlocked", StatusCodes.Status409Conflict)]
    [InlineData(UnlockOutcome.OutOfReach, "unlock.outOfReach", StatusCodes.Status503ServiceUnavailable)]
    public void EachRefusal_IsAnsweredWithItsOwnCode(UnlockOutcome outcome, string code, int status)
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var unlock = new KeyUnlock(seal, keeper, Slots, new ManualClock());

        JsonHttpResult<Refusal> answer = Assert.IsType<JsonHttpResult<Refusal>>(UnlockEndpoints.Answer(outcome, unlock));

        Assert.Equal((code, status), (answer.Value!.Code, answer.StatusCode));
    }

    // A key found back under the system's protection lets the start go on
    // with no name, marked as perhaps not recorded so the start records it,
    // and a password tried after it is told the key is unlocked rather than
    // counted wrong. Otherwise a start whose key went back while its entry
    // could not be written would wait for good on a password no slot holds,
    // and the change would be in no log.
    [Fact]
    public async Task AKeyPutBack_LetsTheStartGoOn()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var unlock = new KeyUnlock(seal, keeper, Slots, new ManualClock());
        Assert.False(unlock.OpenedByKeyCopy());

        await LockedKey.PutBackAsync(seal, Slots, "Mario", Password, TestContext.Current.CancellationToken);

        Assert.Equal(UnlockOutcome.AlreadyUnlocked, unlock.TryUnlock("Mario", Password, UnlockWay.Page));
        Assert.Equal(new Unlocked.ByKeyCopyUnrecorded(), await unlock.Done);
        Assert.Equal(0, unlock.FailuresSoFar());
    }

    // An administrator's name and password unlock the key: the start is
    // told who, from where and after how many wrong answers, and what was
    // sealed before opens. Tried after two wrong answers, one of them a
    // name with no slot; once unlocked, a further answer is told so and
    // changes nothing. The audit log is written from this, and a key held
    // without anybody known would leave no one answerable for the start.
    [Fact]
    public async Task TheRightNameAndPassword_Unlock_AndSayWho()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var unlock = new KeyUnlock(seal, keeper, Slots, new ManualClock());

        Assert.Equal(UnlockOutcome.Refused, unlock.TryUnlock("Mario", new Secret("wrong"), UnlockWay.Page));
        Assert.Equal(UnlockOutcome.Refused, unlock.TryUnlock("Nobody", Password, UnlockWay.Page));
        Assert.False(unlock.Done.IsCompleted);
        Assert.Equal(DataKeyState.Locked, seal.KeyState);

        Assert.Equal(UnlockOutcome.Unlocked, unlock.TryUnlock("mario", Password, UnlockWay.Channel));

        Assert.Equal(new Unlocked.ByPassword("Mario", UnlockWay.Channel, 2), await unlock.Done);
        Assert.Equal(DataKeyState.Usable, seal.KeyState);
        Assert.Equal([1], StationFile.SealedIn(Stations, seal).Open("line1").Value);
        Assert.Equal(UnlockOutcome.AlreadyUnlocked, unlock.TryUnlock("Mario", Password, UnlockWay.Page));
    }

    // After AllowedFailures wrong answers in a row the door shuts for a
    // minute, during which even the right password is not tried; each wrong
    // answer after that makes the wait longer, up to a quarter of an hour.
    // Tried with five wrong answers, the right one at once (shut), a
    // minute later a wrong one (two minutes), then many more (fifteen).
    // Without it, the page on this computer would let a program try
    // administrators' passwords as fast as the key derivation runs.
    [Fact]
    public void WrongAnswers_ShutTheDoor_ForLongerEachTime()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        var clock = new ManualClock();
        using var unlock = new KeyUnlock(seal, keeper, Slots, clock);
        var wrong = new Secret("wrong");

        for (int attempt = 0; attempt < KeyUnlock.AllowedFailures; attempt++)
        {
            Assert.Equal(UnlockOutcome.Refused, unlock.TryUnlock("Mario", wrong, UnlockWay.Page));
        }

        Assert.Equal(TimeSpan.FromMinutes(1), unlock.ShutFor());
        Assert.Equal(UnlockOutcome.Shut, unlock.TryUnlock("Mario", Password, UnlockWay.Page));
        Assert.Equal(DataKeyState.Locked, seal.KeyState);

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(UnlockOutcome.Refused, unlock.TryUnlock("Mario", wrong, UnlockWay.Page));
        Assert.Equal(TimeSpan.FromMinutes(2), unlock.ShutFor());

        for (int attempt = 0; attempt < 6; attempt++)
        {
            clock.Advance(WrongPasswordWait.Longest);
            unlock.TryUnlock("Mario", wrong, UnlockWay.Page);
        }

        Assert.Equal(TimeSpan.FromMinutes(15), unlock.ShutFor());
        clock.Advance(WrongPasswordWait.Longest);
        Assert.Equal(UnlockOutcome.Unlocked, unlock.TryUnlock("Mario", Password, UnlockWay.Page));
    }

    // A key file that is not the system's protection nor the slots, whose
    // bytes no keeper reads, is not taken for a key put back: nothing opens
    // and the start goes on waiting. Opening on anything that is not a slots
    // file would let the start go on with a key that does not open the data.
    [Fact]
    public void AKeyFileNobodyCanRead_IsNotAKeyPutBack()
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var unlock = new KeyUnlock(seal, keeper, Slots, new ManualClock());
        File.WriteAllBytes(seal.KeyFile!, [1, 2, 3]);

        Assert.False(unlock.OpenedByKeyCopy());
        Assert.False(unlock.OpenedByKeyCopyUnrecorded());

        Assert.False(unlock.Done.IsCompleted);
    }

    // No name, or one that is only spaces, is refused as a wrong answer and
    // counted as one, with no slot looked up for it: an unlock needs the name
    // of an administrator. A lookup for an empty name would fail with an
    // error where a refusal and its count are wanted.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoName_IsRefusedAndCounted(string? name)
    {
        (DataSeal seal, SlotKeeper keeper) = LockedKey.Under(_root, Slots, "Mario", Password);
        using var unlock = new KeyUnlock(seal, keeper, Slots, new ManualClock());

        Assert.Equal(UnlockOutcome.Refused, unlock.TryUnlock(name, Password, UnlockWay.Page));

        Assert.Equal(1, unlock.FailuresSoFar());
        Assert.False(unlock.Done.IsCompleted);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
