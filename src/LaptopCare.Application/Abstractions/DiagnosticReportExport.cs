namespace LaptopCare.Application.Abstractions;

public enum DiagnosticReportSaveStatus
{
    Saved,
    Cancelled,
    AccessDenied,
    WriteFailed,
    OverwriteRequired,
}

public sealed record DiagnosticReportSaveSelection(string FilePath, bool OverwriteConfirmed);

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
        string suggestedFileName);

    DiagnosticReportSaveStatus Save(DiagnosticReportSaveSelection selection, string content);
}
