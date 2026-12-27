using System.Globalization;
using LaptopCare.Core.Localization;
using LaptopCare.Core.Storage;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// One scanned file. Display text is formatted on first read, so only rows that the grid
/// realises pay for it.
/// </summary>
public sealed class FileResultRow
{
    private readonly StringsCatalog _catalog;
    private string? _logicalSizeText;
    private string? _allocatedSizeText;
    private string? _modifiedText;
    private string? _extensionKey;
    private CompareInfo? _sortKeyCulture;
    private SortKey? _nameSortKey;
    private SortKey? _folderSortKey;
    private SortKey? _extensionSortKey;

    public FileResultRow(ScannedFile file, StringsCatalog catalog, int scanIndex = 0)
    {
        File = file;
        _catalog = catalog;
        ScanIndex = scanIndex;
    }

    /// <summary>The same file with text from another catalogue; sort keys do not depend on it.</summary>
    internal FileResultRow WithCatalog(StringsCatalog catalog) => new(File, catalog, ScanIndex)
    {
        _sortKeyCulture = _sortKeyCulture,
        _nameSortKey = _nameSortKey,
        _folderSortKey = _folderSortKey,
        _extensionSortKey = _extensionSortKey,
    };

    // Comparing strings by culture on every comparison is too slow for large results.
    internal SortKey NameSortKey(CompareInfo culture) => CachedKey(ref _nameSortKey, culture, Name);

    internal SortKey FolderSortKey(CompareInfo culture) => CachedKey(ref _folderSortKey, culture, RelativeFolder);

    internal SortKey ExtensionSortKey(CompareInfo culture) => CachedKey(ref _extensionSortKey, culture, ExtensionKey);

    private SortKey CachedKey(ref SortKey? key, CompareInfo culture, string value)
    {
        if (!ReferenceEquals(_sortKeyCulture, culture))
        {
            _nameSortKey = _folderSortKey = _extensionSortKey = null;
            _sortKeyCulture = culture;
        }

        return key ??= culture.GetSortKey(value);
    }

    public ScannedFile File { get; }

    /// <summary>Position in the scan result; the last tie-break when sorting.</summary>
    public int ScanIndex { get; }

    public string FullPath => File.FullPath;

    public string Name => File.Name;

    public string RelativeFolder => File.RelativePath;

    public string ExtensionKey => _extensionKey ??= File.Extension.ToLowerInvariant();

    public string ExtensionText => File.Extension.Length == 0 ? "—" : File.Extension;

    public long LogicalBytes => File.LogicalBytes;

    public string LogicalSizeText => _logicalSizeText ??= _catalog.FormatBytes(File.LogicalBytes);

    public long AllocatedSortValue => File.AllocatedBytes ?? -1;

    public string AllocatedSizeText => _allocatedSizeText ??= _catalog.FormatBytes(File.AllocatedBytes);

    public DateTimeOffset ModifiedSortValue => File.LastModifiedUtc;

    public string ModifiedText => _modifiedText ??=
        File.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", _catalog.Culture);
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
