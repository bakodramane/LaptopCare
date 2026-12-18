namespace LaptopCare.Core.Storage;

/// <summary>
/// Result of trying to change whether one confirmed duplicate member is a proposed
/// recycling candidate. A proposal is held in memory only and never recycles or
/// deletes anything.
/// </summary>
public enum DuplicatePlanChangeOutcome
{
    Selected,
    Deselected,
    Unchanged,
    Unavailable,
    NotMember,
    MissingIdentity,
    KeepOneCopyRequired,
}

/// <summary>
/// One confirmed duplicate member explicitly marked by the user as a proposed
/// recycling candidate. This is only a proposal.
/// </summary>
public sealed record ProposedDuplicateCandidate(int GroupIndex, ScannedFile File)
{
    public long LogicalBytes => File.LogicalBytes;
}

/// <summary>
/// In-memory review plan for exactly one confirmed duplicate discovery result.
/// Every copy starts unselected, no original is designated, and each group must
/// keep at least one unselected copy. Proposals are allowed only for a Complete
/// result. The plan does no filesystem access and performs no recycling or
/// deletion.
/// </summary>
public sealed class DuplicateRecyclingPlan
{
    private readonly Dictionary<PlanKey, ScannedFile> _selected = [];

    public DuplicateRecyclingPlan(DuplicateDiscoveryResult result)
    {
        Result = result ?? throw new ArgumentNullException(nameof(result));
    }

    public DuplicateDiscoveryResult Result { get; }

    /// <summary>
    /// Increases on every accepted selection change or clear. A revalidation check
    /// result is invalidated when this version changes.
    /// </summary>
    public long SelectionVersion { get; private set; }

    public bool CanPropose => Result.Outcome == DuplicateDiscoveryOutcome.Complete;

    public int SelectedCount => _selected.Count;

    public int SelectedGroupCount => _selected.Keys.Select(key => key.GroupIndex).Distinct().Count();

    /// <summary>
    /// Sum of logical bytes of proposed candidates. This is logical size only and is
    /// not guaranteed recoverable space.
    /// </summary>
    public long ProposedLogicalBytes => _selected.Values.Sum(file => file.LogicalBytes);

    public IReadOnlyList<ProposedDuplicateCandidate> SelectedCandidates =>
        _selected
            .OrderBy(pair => pair.Key.GroupIndex)
            .ThenBy(pair => pair.Value.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new ProposedDuplicateCandidate(pair.Key.GroupIndex, pair.Value))
            .ToArray();

    public bool IsProposed(int groupIndex, ScannedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Identity is { } identity &&
               _selected.ContainsKey(new PlanKey(groupIndex, identity));
    }

    public DuplicatePlanChangeOutcome SetProposed(int groupIndex, ScannedFile file, bool proposed)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!TryFindMember(groupIndex, file, out var group))
        {
            return DuplicatePlanChangeOutcome.NotMember;
        }

        if (file.Identity is not { } identity)
        {
            return DuplicatePlanChangeOutcome.MissingIdentity;
        }

        if (!CanPropose)
        {
            return DuplicatePlanChangeOutcome.Unavailable;
        }

        var key = new PlanKey(groupIndex, identity);
        if (!proposed)
        {
            if (!_selected.Remove(key))
            {
                return DuplicatePlanChangeOutcome.Unchanged;
            }

            SelectionVersion++;
            return DuplicatePlanChangeOutcome.Deselected;
        }

        if (_selected.ContainsKey(key))
        {
            return DuplicatePlanChangeOutcome.Unchanged;
        }

        var selectedInGroup = _selected.Keys.Count(existing => existing.GroupIndex == groupIndex);
        if (group.Files.Count - selectedInGroup <= 1)
        {
            return DuplicatePlanChangeOutcome.KeepOneCopyRequired;
        }

        _selected.Add(key, file);
        SelectionVersion++;
        return DuplicatePlanChangeOutcome.Selected;
    }

    public void Clear()
    {
        if (_selected.Count == 0)
        {
            return;
        }

        _selected.Clear();
        SelectionVersion++;
    }

    private bool TryFindMember(int groupIndex, ScannedFile file, out DuplicateGroup group)
    {
        var match = Result.Groups.FirstOrDefault(candidate =>
            candidate.Index == groupIndex &&
            candidate.Files.Count >= 2 &&
            candidate.Files.Any(member => ReferenceEquals(member, file)));
        if (match is null)
        {
            group = null!;
            return false;
        }

        group = match;
        return true;
    }

    private readonly record struct PlanKey(int GroupIndex, FileIdentity Identity);
}

/// <summary>
/// Holds the plan for the current duplicate result. A new result instance clears
/// selections; the same result instance keeps them (for example when rows are
/// rebuilt after a language switch). Passing null clears the plan.
/// </summary>
public sealed class DuplicateRecyclingPlanSession
{
    public DuplicateRecyclingPlan? Current { get; private set; }

    public void SetResult(DuplicateDiscoveryResult? result)
    {
        if (result is null)
        {
            Clear();
            return;
        }

        if (Current is not null && ReferenceEquals(Current.Result, result))
        {
            return;
        }

        Current?.Clear();
        Current = new DuplicateRecyclingPlan(result);
    }

    public void Clear()
    {
        Current?.Clear();
        Current = null;
    }
}
