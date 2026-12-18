using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using Microsoft.Win32;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// Desktop implementation of the diagnostic report save boundary. The native Save
/// dialog prompts before replacing an existing file; the writer also refuses an
/// unconfirmed overwrite as a second guard.
/// </summary>
public sealed class WindowsDiagnosticReportSaveBoundary : IDiagnosticReportSaveBoundary
{
    private readonly DiagnosticReportFileWriter _writer = new();

    public DiagnosticReportSaveSelection? ChooseTarget(
        string dialogTitle,
        string filter,
        string suggestedFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = dialogTitle,
            Filter = filter,
            FileName = suggestedFileName,
            DefaultExt = ".txt",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = true,
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return null;
        }

        return new DiagnosticReportSaveSelection(dialog.FileName, File.Exists(dialog.FileName));
    }

    public DiagnosticReportSaveStatus Save(DiagnosticReportSaveSelection selection, string content) =>
        _writer.Write(selection, content);
}
