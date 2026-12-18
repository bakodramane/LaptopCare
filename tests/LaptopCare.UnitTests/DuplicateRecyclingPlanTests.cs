using LaptopCare.Core.Storage;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DuplicateRecyclingPlanTests
{
    private const string Root = "C:\\Scope";
    private static readonly DateTimeOffset Started = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Completed = new(2026, 1, 2, 3, 4, 6, TimeSpan.Zero);

    [Fact]
    public void NewPlan_StartsWithNoCandidatesAndNoAutomaticOriginal()
    {
        var a = CreateFile("a.bin", 100, 1, allocated: 4096);
        var b = CreateFile("b.bin", 100, 2, allocated: 8192);
        var result = CreateResult(DuplicateDiscoveryOutcome.Complete, (1, [a, b]));
        var session = new DuplicateRecyclingPlanSession();

        Assert.Null(session.Current);
        session.SetResult(result);
        var plan = Assert.IsType<DuplicateRecyclingPlan>(session.Current);

        Assert.True(plan.CanPropose);
        Assert.Equal(0, plan.SelectedCount);
        Assert.Equal(0, plan.SelectedGroupCount);
        Assert.Equal(0, plan.ProposedLogicalBytes);
        Assert.Empty(plan.SelectedCandidates);
        Assert.False(plan.IsProposed(1, a));
        Assert.False(plan.IsProposed(1, b));
        Assert.True(plan.SetProposed(1, a, false) == DuplicatePlanChangeOutcome.Unchanged);
        Assert.Equal(0, plan.SelectedCount);
    }

    [Fact]
    public void SetProposed_EnforcesKeepOneUnselectedCopyInSameGroup()
    {
        var a = CreateFile("a.bin", 100, 1, allocated: 4096);
        var b = CreateFile("b.bin", 100, 2, allocated: 8192);
        var plan = CreatePlan(CreateResult(DuplicateDiscoveryOutcome.Complete, (1, [a, b])));

        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, a, true));
        Assert.True(plan.IsProposed(1, a));
        Assert.Equal(DuplicatePlanChangeOutcome.Unchanged, plan.SetProposed(1, a, true));
        Assert.Equal(1, plan.SelectedCount);
        Assert.Equal(1, plan.SelectedGroupCount);
        Assert.Equal(100, plan.ProposedLogicalBytes);
        var selected = Assert.Single(plan.SelectedCandidates);
        Assert.Equal(1, selected.GroupIndex);
        Assert.Equal(a, selected.File);

        Assert.Equal(DuplicatePlanChangeOutcome.KeepOneCopyRequired, plan.SetProposed(1, b, true));
        Assert.False(plan.IsProposed(1, b));
        Assert.Equal(1, plan.SelectedCount);

        Assert.Equal(DuplicatePlanChangeOutcome.Deselected, plan.SetProposed(1, a, false));
        Assert.Equal(0, plan.SelectedCount);
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, b, true));
        Assert.Equal(DuplicatePlanChangeOutcome.KeepOneCopyRequired, plan.SetProposed(1, a, true));
        Assert.True(plan.IsProposed(1, b));
        Assert.False(plan.IsProposed(1, a));
    }

    [Fact]
    public void SetProposed_AllowsAllButOneInLargerGroupAndKeepsGroupsIndependent()
    {
        var first = CreateFile("first.bin", 30, 1);
        var second = CreateFile("second.bin", 30, 2);
        var third = CreateFile("third.bin", 30, 3);
        var otherA = CreateFile("other-a.bin", 80, 4);
        var otherB = CreateFile("other-b.bin", 80, 5);
        var plan = CreatePlan(CreateResult(
            DuplicateDiscoveryOutcome.Complete,
            (1, [first, second, third]),
            (2, [otherA, otherB])));

        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, first, true));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(2, otherA, true));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, second, true));
        Assert.Equal(DuplicatePlanChangeOutcome.KeepOneCopyRequired, plan.SetProposed(1, third, true));
        Assert.Equal(DuplicatePlanChangeOutcome.KeepOneCopyRequired, plan.SetProposed(2, otherB, true));
        Assert.Equal(3, plan.SelectedCount);
        Assert.Equal(2, plan.SelectedGroupCount);
        Assert.Equal(140, plan.ProposedLogicalBytes);
        Assert.Equal([first, second], plan.SelectedCandidates.Where(candidate => candidate.GroupIndex == 1).Select(candidate => candidate.File));

        Assert.Equal(DuplicatePlanChangeOutcome.Deselected, plan.SetProposed(1, first, false));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(1, third, true));
        Assert.Equal(3, plan.SelectedCount);

        plan.Clear();
        Assert.Equal(0, plan.SelectedCount);
        Assert.Equal(0, plan.ProposedLogicalBytes);
        Assert.Empty(plan.SelectedCandidates);
    }

    [Fact]
    public void SetProposed_RejectsNonMembersMissingIdentityAndArbitraryPaths()
    {
        var a = CreateFile("a.bin", 100, 1);
        var b = CreateFile("b.bin", 100, 2);
        var outsider = CreateFile("outside.bin", 100, 3);
        var noIdentity = CreateFile("no-identity.bin", 100, 4) with { Identity = null };
        var c = CreateFile("c.bin", 100, 5);
        var plan = CreatePlan(CreateResult(
            DuplicateDiscoveryOutcome.Complete,
            (1, [a, b]),
            (2, [noIdentity, c])));

        Assert.Equal(DuplicatePlanChangeOutcome.NotMember, plan.SetProposed(1, outsider, true));
        Assert.Equal(DuplicatePlanChangeOutcome.NotMember, plan.SetProposed(2, a, true));
        Assert.Equal(DuplicatePlanChangeOutcome.NotMember, plan.SetProposed(99, a, true));

        var clone = CreateFile("a.bin", 100, 1);
        Assert.Equal(DuplicatePlanChangeOutcome.NotMember, plan.SetProposed(1, clone, true));

        Assert.Equal(DuplicatePlanChangeOutcome.MissingIdentity, plan.SetProposed(2, noIdentity, true));
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, plan.SetProposed(2, c, true));
        Assert.Equal(1, plan.SelectedCount);
        Assert.False(plan.IsProposed(2, noIdentity));
    }

    [Theory]
    [InlineData(DuplicateDiscoveryOutcome.Partial)]
    [InlineData(DuplicateDiscoveryOutcome.Cancelled)]
    [InlineData(DuplicateDiscoveryOutcome.Inaccessible)]
    public void IncompleteResults_AreReviewOnlyAndRejectSelection(DuplicateDiscoveryOutcome outcome)
    {
        var a = CreateFile("a.bin", 100, 1);
        var b = CreateFile("b.bin", 100, 2);
        var plan = CreatePlan(CreateResult(outcome, (1, [a, b])));

        Assert.False(plan.CanPropose);
        Assert.Equal(DuplicatePlanChangeOutcome.Unavailable, plan.SetProposed(1, a, true));
        Assert.Equal(0, plan.SelectedCount);
        Assert.False(plan.IsProposed(1, a));
        Assert.Equal(DuplicatePlanChangeOutcome.Unavailable, plan.SetProposed(1, b, true));
        Assert.Equal(0, plan.SelectedCount);
    }

    [Fact]
    public void Session_KeepsSameResultAndClearsSelectionsForNewOrClearedResult()
    {
        var a = CreateFile("a.bin", 100, 1);
        var b = CreateFile("b.bin", 100, 2);
        var result = CreateResult(DuplicateDiscoveryOutcome.Complete, (1, [a, b]));
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(result);
        var firstPlan = session.Current!;
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, firstPlan.SetProposed(1, a, true));

        session.SetResult(result);
        Assert.Same(firstPlan, session.Current);
        Assert.Equal(1, session.Current!.SelectedCount);
        Assert.True(session.Current.IsProposed(1, a));

        // A new discovery result, even with identical paths, sizes and identities,
        // must not inherit selections and must reject stale member references.
        var newA = a with { };
        var newB = b with { };
        var newResult = CreateResult(DuplicateDiscoveryOutcome.Complete, (1, [newA, newB]));
        session.SetResult(newResult);

        var newPlan = Assert.IsType<DuplicateRecyclingPlan>(session.Current);
        Assert.Equal(0, firstPlan.SelectedCount);
        Assert.NotSame(firstPlan, newPlan);
        Assert.NotSame(result, newPlan.Result);
        Assert.Equal(0, newPlan.SelectedCount);
        Assert.Equal(0, newPlan.ProposedLogicalBytes);
        Assert.Equal(DuplicatePlanChangeOutcome.NotMember, newPlan.SetProposed(1, a, true));
        Assert.Equal(0, newPlan.SelectedCount);
        Assert.Equal(DuplicatePlanChangeOutcome.Selected, newPlan.SetProposed(1, newA, true));

        session.SetResult(null);
        Assert.Null(session.Current);
    }

    private static DuplicateRecyclingPlan CreatePlan(DuplicateDiscoveryResult result)
    {
        var session = new DuplicateRecyclingPlanSession();
        session.SetResult(result);
        return session.Current!;
    }

    private static ScannedFile CreateFile(string name, long logicalBytes, ulong id, long? allocated = null) =>
        new(
            WindowsPath.Combine(Root, name),
            name,
            name,
            ".bin",
            logicalBytes,
            allocated ?? logicalBytes,
            Started,
            new FileIdentity(1, 0, id));

    private static DuplicateDiscoveryResult CreateResult(
        DuplicateDiscoveryOutcome outcome,
        params (int Index, ScannedFile[] Files)[] groups)
    {
        var duplicateGroups = groups
            .Select(group => new DuplicateGroup(
                group.Index,
                group.Files[0].LogicalBytes,
                group.Files[0].LogicalBytes == 0
                    ? DuplicateComparisonStatus.ConfirmedEmpty
                    : DuplicateComparisonStatus.ConfirmedIdentical,
                group.Files))
            .ToArray();
        var files = duplicateGroups.SelectMany(group => group.Files).ToArray();
        var scanOutcome = outcome switch
        {
            DuplicateDiscoveryOutcome.Complete => StorageScanOutcome.Complete,
            DuplicateDiscoveryOutcome.Partial => StorageScanOutcome.Partial,
            DuplicateDiscoveryOutcome.Cancelled => StorageScanOutcome.Cancelled,
            _ => StorageScanOutcome.Inaccessible,
        };
        var rejection = outcome == DuplicateDiscoveryOutcome.Inaccessible
            ? FolderScopeRejectionReason.ReparsePoint
            : FolderScopeRejectionReason.None;
        var scan = new StorageScanResult(
            Root,
            scanOutcome,
            Started,
            Completed,
            files,
            new FolderTotals(
                files.Length,
                1,
                files.Sum(file => file.LogicalBytes),
                files.Sum(file => file.AllocatedBytes ?? 0),
                0,
                0,
                0),
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            rejection);
        return new DuplicateDiscoveryResult(
            Root,
            outcome,
            Started,
            Completed,
            scan,
            files.Length,
            files.Length,
            0,
            0,
            duplicateGroups,
            [],
            new Dictionary<StorageSkipReason, int>(),
            0,
            false,
            rejection);
    }
}
