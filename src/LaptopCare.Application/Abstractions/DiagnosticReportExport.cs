namespace LaptopCare.Application.Abstractions;

public enum DiagnosticReportSaveStatus
{
    Saved,
    Cancelled,
    AccessDenied,
    WriteFailed,
    OverwriteRequired,
}

/// <summary>
/// The destination selected in the Save dialog. Overwrite consent is granted only for
/// this exact path by an explicit user confirmation; it is never inferred from the
/// destination merely existing after the dialog returns.
/// </summary>
public sealed record DiagnosticReportSaveSelection(string FilePath)
{
    public string? OverwriteConfirmedForPath { get; private init; }

    public bool HasConfirmedOverwriteForDestination =>
        !string.IsNullOrWhiteSpace(FilePath) &&
        string.Equals(OverwriteConfirmedForPath, FilePath, StringComparison.Ordinal);

    public DiagnosticReportSaveSelection ConfirmOverwrite() =>
        this with { OverwriteConfirmedForPath = FilePath };
}

/// <summary>
/// Boundary for the native Save dialog and writing the diagnostic report. The view
/// model formats a report snapshot and never talks to WPF or the file system itself.
/// </summary>
public interface IDiagnosticReportSaveBoundary
{
    /// <summary>Returns the selected target, or null when the user cancels the dialog.</summary>
    DiagnosticReportSaveSelection? ChooseTarget(
        string dialogTitle,
        string filter,
        string suggestedFileName,
        string overwriteConfirmTitle,
        string overwriteConfirmMessage);

    DiagnosticReportSaveStatus Save(DiagnosticReportSaveSelection selection, string content);
}

/// <summary>
/// Small file-system seam for the report writer so write, flush, commit and cleanup
/// failures can be tested deterministically with disposable files.
/// </summary>
public interface IDiagnosticReportFileSystem
{
    bool FileExists(string path);

    Stream CreateNewFile(string path);

    void CommitNewFile(string temporaryPath, string destinationPath);

    void ReplaceFile(string temporaryPath, string destinationPath);

    void DeleteFile(string path);
}

public sealed class DiagnosticReportDestinationExistsException : IOException
{
    public DiagnosticReportDestinationExistsException()
        : base("The destination already exists.")
    {
    }

    public DiagnosticReportDestinationExistsException(string message)
        : base(message)
    {
    }

    public DiagnosticReportDestinationExistsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
