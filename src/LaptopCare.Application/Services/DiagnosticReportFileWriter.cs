using System.Security;
using System.Text;
using LaptopCare.Application.Abstractions;

namespace LaptopCare.Application.Services;

/// <summary>
/// Writes a diagnostic report as UTF-8 without BOM. It refuses to replace an existing
/// file unless the Save dialog boundary reported that overwrite was confirmed.
/// </summary>
public sealed class DiagnosticReportFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public DiagnosticReportSaveStatus Write(DiagnosticReportSaveSelection selection, string content)
    {
        if (string.IsNullOrWhiteSpace(selection.FilePath))
        {
            return DiagnosticReportSaveStatus.WriteFailed;
        }

        try
        {
            if (!selection.OverwriteConfirmed && File.Exists(selection.FilePath))
            {
                return DiagnosticReportSaveStatus.OverwriteRequired;
            }

            var mode = selection.OverwriteConfirmed ? FileMode.Create : FileMode.CreateNew;
            using var stream = new FileStream(
                selection.FilePath,
                mode,
                FileAccess.Write,
                FileShare.None);
            var bytes = Utf8NoBom.GetBytes(content);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            return DiagnosticReportSaveStatus.Saved;
        }
        catch (UnauthorizedAccessException)
        {
            return DiagnosticReportSaveStatus.AccessDenied;
        }
        catch (SecurityException)
        {
            return DiagnosticReportSaveStatus.AccessDenied;
        }
        catch (IOException)
        {
            return DiagnosticReportSaveStatus.WriteFailed;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return DiagnosticReportSaveStatus.WriteFailed;
        }
    }
}
