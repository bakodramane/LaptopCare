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
/// One confirmed duplicate member. A group has no original or recommended copy.
/// </summary>
public sealed class DuplicateMemberRow
{
    public DuplicateMemberRow(DuplicateGroup group, ScannedFile file, StringsCatalog catalog)
    {
        File = file;
        GroupIndex = group.Index;
        GroupText = group.Index.ToString(catalog.Culture);
        FullPath = file.FullPath;
        SizeText = catalog.FormatBytes(file.LogicalBytes);
        StatusText = catalog.FolderDuplicateComparisonText(group.ComparisonStatus);
    }

    public ScannedFile File { get; }

    public int GroupIndex { get; }

    public string GroupText { get; }

    public string FullPath { get; }

    public string SizeText { get; }

    public string StatusText { get; }
}
