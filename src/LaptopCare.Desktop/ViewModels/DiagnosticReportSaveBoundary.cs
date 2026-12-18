using System.IO;
using System.Windows;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using Microsoft.Win32;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// Desktop implementation of the diagnostic report save boundary. The native Save
/// dialog selects the destination. If that destination exists when the dialog returns,
/// an explicit localized confirmation grants overwrite consent for that exact path;
/// declining leaves the selection unconfirmed and the writer refuses the overwrite.
/// </summary>
public sealed class WindowsDiagnosticReportSaveBoundary : IDiagnosticReportSaveBoundary
{
    private readonly DiagnosticReportFileWriter _writer = new();

    public DiagnosticReportSaveSelection? ChooseTarget(
        string dialogTitle,
        string filter,
        string suggestedFileName,
        string overwriteConfirmTitle,
        string overwriteConfirmMessage)
    {
        var dialog = new SaveFileDialog
        {
            Title = dialogTitle,
            Filter = filter,
            FileName = suggestedFileName,
            DefaultExt = ".txt",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = false,
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return null;
        }

        var selection = new DiagnosticReportSaveSelection(dialog.FileName);
        if (!File.Exists(selection.FilePath))
        {
            return selection;
        }

        var owner = System.Windows.Application.Current?.MainWindow;
        var choice = owner is null
            ? MessageBox.Show(
                overwriteConfirmMessage,
                overwriteConfirmTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No)
            : MessageBox.Show(
                owner,
                overwriteConfirmMessage,
                overwriteConfirmTitle,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

        return choice == MessageBoxResult.Yes
            ? selection.ConfirmOverwrite()
            : selection;
    }

    public DiagnosticReportSaveStatus Save(DiagnosticReportSaveSelection selection, string content) =>
        _writer.Write(selection, content);
}
