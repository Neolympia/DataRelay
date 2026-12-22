using System.Net;
using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

// Reading whole columns of an agent's tables with GetNext.
public sealed class ColumnWalkTests
{
    private static readonly Oid ColumnA = Oid.Parse("1.3.6.1.4.1.99.1.1");
    private static readonly Oid ColumnB = Oid.Parse("1.3.6.1.4.1.99.1.2");

    // Several columns are read together, one request per row, and each ends
    // where the agent leaves it; when version 1 answers noSuchName for the
    // one column with nothing after it, the others are read on, whatever the
    // column's place in the request. Risk: a table read cell by cell, or a
    // whole walk lost because one column ended at the end of the agent's
    // objects.
    [Fact]
    public async Task Walk_ReadsColumnsTogether_AndGoesOnPastAColumnThatEnds()
    {
        SortedDictionary<Oid, (byte, byte[])> values = [];
        for (uint row = 1; row <= 3; row++)
        {
            values[ColumnA.Then(row)] = TestAgent.Value("int", $"{row}");
        }

        values[ColumnB.Then(1)] = TestAgent.Value("str", "one");
        using var agent = new TestAgent(values);

        SnmpTable table = await WalkAsync(agent, [ColumnA, ColumnB]);

        Assert.Equal(["1", "2", "3"], table.Indexes(ColumnA));
        Assert.Equal(["1"], table.Indexes(ColumnB));
        Assert.Equal(5, agent.Requests);

        using var reversed = new TestAgent(values);
        SnmpTable fromLast = await WalkAsync(reversed, [ColumnB, ColumnA]);

        Assert.Equal(["1", "2", "3"], fromLast.Indexes(ColumnA));
        Assert.Equal(["1"], fromLast.Indexes(ColumnB));
    }

    // A column stops at MostRows rows, whatever the agent holds. Risk: an
    // agent with a table of thousands of rows keeping the search on one
    // address and filling memory.
    [Fact]
    public async Task Walk_StopsAColumnAtMostRows()
    {
        SortedDictionary<Oid, (byte, byte[])> values = [];
        for (uint row = 1; row <= 3 * ColumnWalk.MostRows; row++)
        {
            values[ColumnA.Then(row)] = TestAgent.Value("int", "1");
        }

        using var agent = new TestAgent(values);

        SnmpTable table = await WalkAsync(agent, [ColumnA]);

        Assert.Equal(ColumnWalk.MostRows, table.Count(ColumnA));
        Assert.Equal(ColumnWalk.MostRows, agent.Requests);
    }

    // An agent that answers a GetNext with the object asked, or one before
    // it, ends that column. Risk: a broken agent keeping the walk asking the
    // same row forever.
    [Fact]
    public async Task Walk_EndsAColumnThatDoesNotMoveOn()
    {
        Oid stuck = ColumnA.Then(1);
        using var agent = new TestAgent(request => [TestAgent.Response(request, 0, 0, [(stuck, BerTag.Integer, [1])])]);

        SnmpTable table = await WalkAsync(agent, [ColumnA]);

        Assert.Equal(1, table.Count(ColumnA));
        Assert.Equal(2, agent.Requests);
    }

    // An answer too big for the agent is asked again one column at a time,
    // so the table is still read whole. Risk: an agent with long texts
    // giving no table at all.
    [Fact]
    public async Task Walk_AsksColumnByColumn_WhenTheAnswerIsTooBig()
    {
        SortedDictionary<Oid, (byte Tag, byte[] Value)> values = new()
        {
            [ColumnA.Then(1)] = TestAgent.Value("str", "a"),
            [ColumnB.Then(1)] = TestAgent.Value("str", "b"),
        };
        using var agent = new TestAgent(request => request.Oids.Count > 1
            ? [TestAgent.Response(request, SnmpResponse.TooBig, 0, [])]
            : [Next(values, request)]);

        SnmpTable table = await WalkAsync(agent, [ColumnA, ColumnB]);

        Assert.Equal((1, 1), (table.Count(ColumnA), table.Count(ColumnB)));
        Assert.Equal(5, agent.Requests);
    }

    // A column alone that is answered too big is not asked again by itself
    // (it is already alone): its walk ends with nothing after one request.
    // Tried with an agent that answers too big to everything, and a time that
    // is up after the fifth request so that a walk that does ask again ends
    // by itself. Risk: a walk that asks the same column for ever, an address
    // never let go of.
    [Fact]
    public async Task Walk_EndsAColumnAloneThatIsAnsweredTooBig()
    {
        using var timeUp = new CancellationTokenSource();
        int asked = 0;
        using var agent = new TestAgent(request =>
        {
            if (Interlocked.Increment(ref asked) >= 5)
            {
                timeUp.Cancel();
            }

            return [TestAgent.Response(request, SnmpResponse.TooBig, 0, [])];
        });
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");

        SnmpTable table = await ColumnWalk.WalkAsync(session, [ColumnA], timeUp.Token, TestContext.Current.CancellationToken);

        Assert.Equal((0, 1), (table.Count(ColumnA), agent.Requests));
    }

    // An answer of noSuchName ends one column only when its error index names
    // one of the columns asked, from 1 to their number; any other index (none
    // at 0, one past the columns) ends the walk with what it has, and nothing
    // throws. Risk: an agent's strange index removing a column that is not
    // there and stopping the search with an exception.
    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task Walk_EndsOnANoSuchNameThatNamesNoColumn(int errorIndex)
    {
        using var agent = new TestAgent(request => [TestAgent.Response(request, SnmpResponse.NoSuchName, errorIndex, [])]);

        SnmpTable table = await WalkAsync(agent, [ColumnA]);

        Assert.Equal((0, 1), (table.Count(ColumnA), agent.Requests));
    }

    // A value tagged as one of version 2's exceptions (noSuchObject 0x80,
    // noSuchInstance 0x81, endOfMibView 0x82) is no value: it ends its
    // column and is not kept, while the tag just below them is a value like
    // any other. Risk: a row of "no such object" shown as a cell of the
    // table.
    [Theory]
    [InlineData(0x80, 0)]
    [InlineData(0x82, 0)]
    [InlineData(0x7E, 1)]
    public async Task Walk_DoesNotKeepAnException_InPlaceOfAValue(byte tag, int kept)
    {
        using var agent = new TestAgent(request => [TestAgent.Response(request, 0, 0, [(ColumnA.Then(1), tag, [1])])]);

        SnmpTable table = await WalkAsync(agent, [ColumnA]);

        Assert.Equal(kept, table.Count(ColumnA));
    }

    // When time is up the walk asks nothing more and gives back what it
    // read. Risk: an address that takes longer than the search allows,
    // whose answer is then lost whole.
    [Fact]
    public async Task Walk_AsksNothingMore_WhenTimeIsUp()
    {
        using var agent = new TestAgent([]);
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");

        SnmpTable table = await ColumnWalk.WalkAsync(session, [ColumnA], new CancellationToken(canceled: true), TestContext.Current.CancellationToken);

        Assert.Equal(0, table.Count(ColumnA));
        Assert.Equal(0, agent.Requests);
    }

    // An answer that carries an error, or a number of bindings other than
    // the columns asked, is not read: the walk ends with what it has, and
    // none of the cells of such an answer is kept. Tried with an error
    // status of the agent's own (genErr) beside a good binding, and with
    // two bindings for one column and no error. Risk: a table filled with
    // values from an answer that said it failed, or read under columns it
    // does not belong to.
    [Fact]
    public async Task Walk_EndsOnAnAnswerWithAnErrorOrAnotherNumberOfBindings_KeepingNothingOfIt()
    {
        Oid first = ColumnA.Then(1);
        using var failed = new TestAgent(request => [TestAgent.Response(request, 5, 1, [(first, BerTag.Integer, [1])])]);
        using var surplus = new TestAgent(request => [TestAgent.Response(request, 0, 0, [(first, BerTag.Integer, [1]), (ColumnA.Then(2), BerTag.Integer, [2])])]);

        SnmpTable afterAnError = await WalkAsync(failed, [ColumnA]);
        SnmpTable afterTooMany = await WalkAsync(surplus, [ColumnA]);

        Assert.Equal((0, 1), (afterAnError.Count(ColumnA), failed.Requests));
        Assert.Equal((0, 1), (afterTooMany.Count(ColumnA), surplus.Requests));
    }

    private static async Task<SnmpTable> WalkAsync(TestAgent agent, IReadOnlyList<Oid> columns)
    {
        using var session = new SnmpSession(new IPEndPoint(IPAddress.Loopback, agent.Port), "public");
        return await ColumnWalk.WalkAsync(session, columns, CancellationToken.None, TestContext.Current.CancellationToken);
    }

    private static byte[] Next(SortedDictionary<Oid, (byte Tag, byte[] Value)> values, TestRequest request)
    {
        Oid? next = values.Keys.FirstOrDefault(oid => oid.CompareTo(request.Oids[0]) > 0);
        return next is null
            ? TestAgent.Response(request, SnmpResponse.NoSuchName, 1, [])
            : TestAgent.Response(request, 0, 0, [(next, values[next].Tag, values[next].Value)]);
    }
}
