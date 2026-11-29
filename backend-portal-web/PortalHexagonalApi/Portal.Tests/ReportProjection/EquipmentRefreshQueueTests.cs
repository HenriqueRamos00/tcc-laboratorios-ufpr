using Portal.Application.ReportProjection;
using Portal.Application.Visibility;
using Portal.Tests.AutoLab;

using Xunit;

namespace Portal.Tests.ReportProjection;

public sealed class EquipmentRefreshQueueTests
{
    private static readonly EquipmentOutcome Read = new(ReportsRead: 1, Failed: false);
    private static readonly EquipmentOutcome Broken = new(ReportsRead: 0, Failed: true);

    private readonly EquipmentRefreshQueue _queue = new();
    private readonly CompanyScope _scope = TestCompanies.ScopeOf(TestCompanies.Energy);

    [Fact]
    public void TheGeneralRefreshQueuesTheKeysInTheOrderTheyCame()
    {
        RefreshProgress progress = _queue.EnqueueLast("42", _scope, ["A", "B", "C"]).Progress;

        Assert.Equal(new RefreshProgress(true, 0, 3), progress);
        Assert.Equal(["A", "B", "C"], _queue.Waiting);
        Assert.Equal(["A", "B", "C"], TakeAll());
    }

    [Fact]
    public void TheVisiblePageJumpsToTheFrontAndNothingElseLeavesTheQueue()
    {
        _queue.EnqueueLast("42", _scope, ["A", "B", "C", "D", "E"]);

        _queue.EnqueueFirst("42", _scope, ["D", "X"], onlyIfMissing: true);

        Assert.Equal(["D", "X", "A", "B", "C", "E"], _queue.Waiting);

        _queue.EnqueueFirst("42", _scope, ["E", "B"], onlyIfMissing: true);
        _queue.EnqueueFirst("42", _scope, ["D", "X"], onlyIfMissing: true);

        Assert.Equal(["D", "X", "E", "B", "A", "C"], _queue.Waiting);
        Assert.Equal(new RefreshProgress(true, 0, 5), _queue.ProgressOf("42"));
    }

    [Fact]
    public void AKeyAlreadyQueuedNeverGetsASecondEntry()
    {
        _queue.EnqueueFirst("42", _scope, ["A", "B"], onlyIfMissing: true);
        _queue.EnqueueFirst("77", _scope, ["B", "A"], onlyIfMissing: true);
        _queue.EnqueueLast("78", _scope, ["A", "B", "C"]);
        _queue.EnqueueLast("78", _scope, ["A", "B", "C"]);

        Assert.Equal(["B", "A", "C"], _queue.Waiting);
        Assert.Equal(new RefreshProgress(true, 0, 3), _queue.ProgressOf("78"));
    }

    [Fact]
    public void TheSameKeyInAnotherScopeIsAnotherEquipment()
    {
        _queue.EnqueueFirst("42", _scope, ["A"], onlyIfMissing: true);
        _queue.EnqueueFirst("77", TestCompanies.ScopeOf(TestCompanies.Distributor), ["A"], onlyIfMissing: true);

        Assert.Equal(["A", "A"], _queue.Waiting);
    }

    [Fact]
    public void AskingForTheKeyThatIsBeingReadOnlyRegistersTheInterest()
    {
        _queue.EnqueueFirst("42", _scope, ["A", "B"], onlyIfMissing: true);
        Assert.True(_queue.TryTakeEquipment(out TakenEquipment? reading));

        _queue.EnqueueFirst("77", _scope, ["A"], onlyIfMissing: false);
        RefreshProgress general = _queue.EnqueueLast("78", _scope, ["A", "B"]).Progress;

        Assert.Equal(["B"], _queue.Waiting);
        Assert.Equal(new RefreshProgress(true, 0, 2), general);

        EquipmentCompletion completion = _queue.Complete(reading.Equipment, Read);

        Assert.Equal(["42", "77", "78"], completion.Interested.Order());
        Assert.Equal([new UserProgress("78", new RefreshProgress(true, 1, 2))], completion.Advanced);
        Assert.Equal(["B"], _queue.Waiting);
    }

    [Fact]
    public void OnlyTheButtonOfTheRowForcesAReadingAndNeitherThePageNorTheGeneralRefreshUndoesIt()
    {
        _queue.EnqueueFirst("42", _scope, ["A"], onlyIfMissing: true);
        _queue.EnqueueFirst("42", _scope, ["B"], onlyIfMissing: false);
        _queue.EnqueueLast("42", _scope, ["A", "B", "C"]);
        _queue.EnqueueFirst("42", _scope, ["B", "A"], onlyIfMissing: true);

        Assert.True(_queue.TryTakeEquipment(out TakenEquipment? first));
        Assert.True(_queue.TryTakeEquipment(out TakenEquipment? second));
        Assert.True(_queue.TryTakeEquipment(out TakenEquipment? third));
        Assert.Equal(("B", false), (first.Equipment.EquipmentKey, first.OnlyIfMissing));
        Assert.Equal(("A", true), (second.Equipment.EquipmentKey, second.OnlyIfMissing));
        Assert.Equal(("C", true), (third.Equipment.EquipmentKey, third.OnlyIfMissing));
    }

    [Fact]
    public void TheQueueStopsGrowingAtItsCeilingAndStillTakesTheInterestInWhatIsAlreadyThere()
    {
        EquipmentRefreshQueue small = new(capacity: 2);

        IReadOnlyList<string> ofThePage = small.EnqueueFirst("42", _scope, ["A", "B", "C"], onlyIfMissing: true);
        GeneralEnqueue general = small.EnqueueLast("77", _scope, ["B", "D", "E"]);
        GeneralEnqueue refused = small.EnqueueLast("78", _scope, ["D"]);

        Assert.Equal(["B", "C"], ofThePage);
        Assert.Equal(["B", "C"], small.Waiting);
        Assert.Equal(new GeneralEnqueue(new RefreshProgress(true, 0, 1), Accepted: 1, Rejected: 2), general);
        Assert.Equal(new GeneralEnqueue(RefreshProgress.Idle, Accepted: 0, Rejected: 1), refused);
        Assert.Empty(small.EnqueueFirst("78", _scope, ["D"], onlyIfMissing: false));
        Assert.Equal(RefreshProgress.Idle, small.ProgressOf("78"));

        Assert.True(small.TryTakeEquipment(out TakenEquipment? reading));
        Assert.Empty(small.EnqueueFirst("78", _scope, ["D"], onlyIfMissing: true));

        small.Complete(reading.Equipment, Read);

        Assert.Equal(["D"], small.EnqueueFirst("78", _scope, ["D"], onlyIfMissing: true));
        Assert.Equal(["D", "C"], small.Waiting);
        Assert.Throws<ArgumentOutOfRangeException>(() => new EquipmentRefreshQueue(capacity: 0));
    }

    [Fact]
    public void TheGeneralRefreshEndsOnlyWhenTheItemsOfThatUserEnd()
    {
        _queue.EnqueueLast("42", _scope, ["A", "B"]);
        _queue.EnqueueFirst("77", _scope, ["X"], onlyIfMissing: true);

        EquipmentCompletion ofThePage = CompleteNext(Read);
        EquipmentCompletion first = CompleteNext(Read);

        Assert.Equal(["77"], ofThePage.Interested);
        Assert.Empty(ofThePage.Advanced);
        Assert.Empty(ofThePage.Finished);
        Assert.Equal([new UserProgress("42", new RefreshProgress(true, 1, 2))], first.Advanced);
        Assert.Empty(first.Finished);
        Assert.Equal(new RefreshProgress(true, 1, 2), _queue.ProgressOf("42"));

        EquipmentCompletion last = CompleteNext(Broken);

        Assert.Empty(last.Advanced);
        Assert.Equal([new FinishedRefresh("42", 2, 2, 1, Failed: true)], last.Finished);
        Assert.Equal(RefreshProgress.Idle, _queue.ProgressOf("42"));
    }

    [Fact]
    public void WhoAsksTheGeneralRefreshWithTheQueueRunningWaitsOnlyForWhatIsLeft()
    {
        _queue.EnqueueLast("42", _scope, ["A", "B", "C"]);
        CompleteNext(Read);

        RefreshProgress late = _queue.EnqueueLast("77", _scope, ["A", "B", "C"]).Progress;
        RefreshProgress again = _queue.EnqueueLast("42", _scope, ["A", "B", "C"]).Progress;

        Assert.Equal(new RefreshProgress(true, 0, 2), late);
        Assert.Equal(new RefreshProgress(true, 1, 3), again);
        Assert.Equal(["B", "C"], _queue.Waiting);

        CompleteNext(Read);
        EquipmentCompletion last = CompleteNext(Read);

        Assert.Equal(["42", "77"], last.Finished.Select(finished => finished.UserKey).Order());
        Assert.Equal([(3, 3), (2, 2)], last.Finished
            .OrderBy(finished => finished.UserKey, StringComparer.Ordinal)
            .Select(finished => (finished.Done, finished.Total)));
        Assert.False(_queue.TryTakeEquipment(out _));
    }

    [Fact]
    public void AGeneralRefreshWithNothingToReadDoesNotStart()
    {
        Assert.Equal(new GeneralEnqueue(RefreshProgress.Idle, 0, 0), _queue.EnqueueLast("42", _scope, []));
        Assert.Equal(GeneralEnqueue.Nothing, _queue.EnqueueLast(" ", _scope, ["A"]));
        Assert.Equal(RefreshProgress.Idle, _queue.ProgressOf("42"));
        Assert.Empty(_queue.Waiting);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AKeyThatIdentifiesNobodyDoesNotEnter(string userKey)
    {
        _queue.EnqueueFirst(userKey, _scope, ["A"], onlyIfMissing: true);

        Assert.Empty(_queue.Waiting);
    }

    [Fact]
    public void TheDailyRoundWaitsBehindEveryEquipmentAndIsOneHoweverManyTimesItIsAsked()
    {
        Task<ReportLoadResult> daily = _queue.EnqueueDaily();
        Task<ReportLoadResult> repeated = _queue.EnqueueDaily();
        _queue.EnqueueFirst("42", _scope, ["A"], onlyIfMissing: true);

        Assert.Same(daily, repeated);
        Assert.True(_queue.TryTakeEquipment(out _));
        Assert.False(_queue.TryTakeEquipment(out _));
        Assert.True(_queue.TryTakeDaily(out TaskCompletionSource<ReportLoadResult>? taken));
        Assert.Same(daily, taken.Task);
        Assert.False(_queue.TryTakeDaily(out _));
    }

    [Fact]
    public void TheSlotHoldsOneConsumerAtATime()
    {
        Assert.False(_queue.IsOccupied);
        Assert.True(_queue.TryOccupy());
        Assert.False(_queue.TryOccupy());
        Assert.True(_queue.IsOccupied);

        _queue.Leave();

        Assert.True(_queue.TryOccupy());
    }

    [Fact]
    public async Task QueuingWakesTheConsumerOnceHoweverManyAsked()
    {
        Assert.False(_queue.WaitForWorkAsync(new CancellationToken(canceled: true)).IsCompletedSuccessfully);

        _queue.EnqueueFirst("42", _scope, ["A"], onlyIfMissing: true);
        _queue.EnqueueLast("77", _scope, ["B"]);
        await _queue.WaitForWorkAsync(CancellationToken.None);

        using CancellationTokenSource limit = new(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _queue.WaitForWorkAsync(limit.Token));

        _ = _queue.EnqueueDaily();
        await _queue.WaitForWorkAsync(CancellationToken.None);
    }

    [Fact]
    public void CompletingWhatIsNotBeingReadChangesNothing()
    {
        _queue.EnqueueLast("42", _scope, ["A"]);

        EquipmentCompletion completion = _queue.Complete(new QueuedEquipment(_scope, "A"), Read);

        Assert.Same(EquipmentCompletion.Nothing, completion);
        Assert.Equal(["A"], _queue.Waiting);
        Assert.Equal(new RefreshProgress(true, 0, 1), _queue.ProgressOf("42"));
    }

    private List<string> TakeAll()
    {
        List<string> taken = [];

        while (_queue.TryTakeEquipment(out TakenEquipment? next)) taken.Add(next.Equipment.EquipmentKey);

        return taken;
    }

    private EquipmentCompletion CompleteNext(EquipmentOutcome outcome)
    {
        Assert.True(_queue.TryTakeEquipment(out TakenEquipment? next));

        return _queue.Complete(next.Equipment, outcome);
    }
}
