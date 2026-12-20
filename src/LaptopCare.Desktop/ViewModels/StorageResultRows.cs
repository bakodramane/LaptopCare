using LaptopCare.Core.Localization;
using LaptopCare.Core.Storage;

namespace LaptopCare.Desktop.ViewModels;

public sealed class FileResultRow
{
    public FileResultRow(ScannedFile file, StringsCatalog catalog)
    {
        File = file;
        LogicalSizeText = catalog.FormatBytes(file.LogicalBytes);
        AllocatedSizeText = catalog.FormatBytes(file.AllocatedBytes);
        ModifiedText = file.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", catalog.Culture);
        ExtensionKey = file.Extension.ToLowerInvariant();
        ExtensionText = file.Extension.Length == 0 ? "—" : file.Extension;
    }

    public ScannedFile File { get; }

    public string FullPath => File.FullPath;

    public string Name => File.Name;

    public string RelativeFolder => File.RelativePath;

    public string ExtensionKey { get; }

    public string ExtensionText { get; }

    public long LogicalBytes => File.LogicalBytes;

    public string LogicalSizeText { get; }

    public long AllocatedSortValue => File.AllocatedBytes ?? -1;

    public string AllocatedSizeText { get; }

    public DateTimeOffset ModifiedSortValue => File.LastModifiedUtc;

    public string ModifiedText { get; }
}

/// <summary>
/// One row of the storage usage summary. Text carries the value so colour and
/// the bar are not the only way to read the row.
/// </summary>
public sealed class FolderUsageRow
{
    public FolderUsageRow(
        string label,
        long logicalBytes,
        int fileCount,
        double sharePercent,
        string sizeText,
        string percentText,
        string valueText,
        string accessibleText)
    {
        Label = label;
        LogicalBytes = logicalBytes;
        FileCount = fileCount;
        SharePercent = sharePercent;
        SizeText = sizeText;
        PercentText = percentText;
        ValueText = valueText;
        AccessibleText = accessibleText;
    }

    public string Label { get; }

    public long LogicalBytes { get; }

    public int FileCount { get; }

    public double SharePercent { get; }

    public string SizeText { get; }

    public string PercentText { get; }

    public string ValueText { get; }

    public string AccessibleText { get; }
}

/// <summary>
/// One confirmed duplicate member. A group has no original or recommended copy.
/// Marking a member only proposes a recycling candidate in memory.
/// </summary>
public sealed class DuplicateMemberRow : ObservableObject
{
    private readonly Func<DuplicateMemberRow, bool, bool>? _setProposal;
    private bool _isProposedCandidate;
    private bool _isProposalEditable;

    public DuplicateMemberRow(
        DuplicateGroup group,
        ScannedFile file,
        StringsCatalog catalog,
        DuplicateRecyclingPlan? plan = null,
        Func<DuplicateMemberRow, bool, bool>? setProposal = null,
        bool proposalEditingEnabled = true)
    {
        File = file;
        Plan = plan;
        GroupIndex = group.Index;
        GroupText = group.Index.ToString(catalog.Culture);
        FullPath = file.FullPath;
        SizeText = catalog.FormatBytes(file.LogicalBytes);
        StatusText = catalog.FolderDuplicateComparisonText(group.ComparisonStatus);
        CanPropose = plan is { CanPropose: true } && file.Identity is not null;
        _isProposalEditable = CanPropose && proposalEditingEnabled;
        ProposalCheckboxName = catalog.FolderDuplicatePlanCheckboxName(file);
        _isProposedCandidate = plan?.IsProposed(group.Index, file) ?? false;
        _setProposal = setProposal;
    }

    public ScannedFile File { get; }

    public DuplicateRecyclingPlan? Plan { get; }

    public int GroupIndex { get; }

    public string GroupText { get; }

    public string FullPath { get; }

    public string SizeText { get; }

    public string StatusText { get; }

    public bool CanPropose { get; }

    public bool IsProposalEditable
    {
        get => _isProposalEditable;
        private set
        {
            if (_isProposalEditable != value)
            {
                _isProposalEditable = value;
                OnPropertyChanged();
            }
        }
    }

    public void SetProposalEditingEnabled(bool enabled) =>
        IsProposalEditable = CanPropose && enabled;

    public string ProposalCheckboxName { get; }

    public bool IsProposedCandidate
    {
        get => _isProposedCandidate;
        set
        {
            if (_isProposedCandidate == value)
            {
                return;
            }

            var effective = _setProposal is null ? _isProposedCandidate : _setProposal(this, value);
            if (_isProposedCandidate != effective)
            {
                _isProposedCandidate = effective;
                OnPropertyChanged();
            }
            else if (effective != value)
            {
                // A rejected change must refresh the bound check box back to the effective state.
                OnPropertyChanged();
            }
        }
    }

    public void SyncProposalState()
    {
        var effective = Plan?.IsProposed(GroupIndex, File) ?? false;
        if (_isProposedCandidate != effective)
        {
            _isProposedCandidate = effective;
            OnPropertyChanged(nameof(IsProposedCandidate));
        }
    }
}
