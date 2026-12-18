using LaptopCare.Core.Localization;
using LaptopCare.Core.Software;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// One installed application row. Unknown metadata is labelled explicitly and the
/// registry size estimate is never presented as guaranteed free space.
/// </summary>
public sealed class InstalledSoftwareRow
{
    public InstalledSoftwareRow(InstalledApplication application, StringsCatalog catalog)
    {
        Application = application;
        Name = application.Name;
        VersionText = application.Version ?? catalog.CommonUnknown;
        PublisherText = application.Publisher ?? catalog.CommonUnknown;
        InstalledText = application.InstallDate is { } date
            ? date.ToString("yyyy-MM-dd", catalog.Culture)
            : catalog.CommonUnknown;
        EstimatedSizeText = application.EstimatedSizeBytes is { } size
            ? catalog.FormatBytes(size)
            : catalog.CommonUnknown;
        ScopeText = catalog.InstalledSoftwareScopeText(application.Scope);
        ViewText = catalog.InstalledSoftwareViewText(application.View);
    }

    public InstalledApplication Application { get; }

    public string Name { get; }

    public string VersionText { get; }

    public string PublisherText { get; }

    public string InstalledText { get; }

    public string EstimatedSizeText { get; }

    public string ScopeText { get; }

    public string ViewText { get; }

    public string VersionSortValue => Application.Version ?? string.Empty;

    public string PublisherSortValue => Application.Publisher ?? string.Empty;

    public DateOnly InstalledSortValue => Application.InstallDate ?? DateOnly.MinValue;

    public long EstimatedSizeSortValue => Application.EstimatedSizeBytes ?? -1;

    public int ScopeSortValue => (int)Application.Scope;

    public int ViewSortValue => (int)Application.View;
}
