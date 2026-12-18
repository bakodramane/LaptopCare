using System.Security;
using System.Text;
using LaptopCare.Application.Abstractions;

namespace LaptopCare.Application.Services;

/// <summary>
/// Writes a diagnostic report as UTF-8 without BOM to a temporary file in the
/// destination directory, flushes and closes it, then commits it to the destination.
/// An existing destination is replaced only when overwrite consent is tied to that
/// exact selected path. A new destination never overwrites a file that appears later.
/// </summary>
public sealed class DiagnosticReportFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly IDiagnosticReportFileSystem _fileSystem;

    public DiagnosticReportFileWriter()
        : this(new PhysicalDiagnosticReportFileSystem())
    {
    }

    public DiagnosticReportFileWriter(IDiagnosticReportFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    public DiagnosticReportSaveStatus Write(DiagnosticReportSaveSelection selection, string content)
    {
        if (IsInvalidRequest(selection, content))
        {
            return DiagnosticReportSaveStatus.WriteFailed;
        }

        string? temporaryPath = null;
        var temporaryFileCreated = false;
        var committed = false;
        try
        {
            var destinationPath = selection.FilePath;
            var directory = Path.GetDirectoryName(destinationPath);
            var fileName = Path.GetFileName(destinationPath);
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
            {
                return DiagnosticReportSaveStatus.WriteFailed;
            }

            var overwriteConfirmed = selection.HasConfirmedOverwriteForDestination;
            var destinationExists = _fileSystem.FileExists(destinationPath);
            if (destinationExists && !overwriteConfirmed)
            {
                return DiagnosticReportSaveStatus.OverwriteRequired;
            }

            if (!destinationExists && overwriteConfirmed)
            {
                // Overwrite consent was for an existing destination that is no longer there.
                return DiagnosticReportSaveStatus.WriteFailed;
            }

            var bytes = Utf8NoBom.GetBytes(content);
            temporaryPath = Path.Combine(directory, $".lc-report-{Guid.NewGuid():N}.tmp");

            using (var stream = _fileSystem.CreateNewFile(temporaryPath))
            {
                temporaryFileCreated = true;
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
                if (stream is FileStream fileStream)
                {
                    fileStream.Flush(flushToDisk: true);
                }
            }

            if (overwriteConfirmed)
            {
                if (!_fileSystem.FileExists(destinationPath))
                {
                    // The confirmed target disappeared after the temporary file was written.
                    return DiagnosticReportSaveStatus.WriteFailed;
                }

                _fileSystem.ReplaceFile(temporaryPath, destinationPath);
            }
            else
            {
                _fileSystem.CommitNewFile(temporaryPath, destinationPath);
            }

            committed = true;
            return DiagnosticReportSaveStatus.Saved;
        }
        catch (DiagnosticReportDestinationExistsException)
        {
            return DiagnosticReportSaveStatus.OverwriteRequired;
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
        finally
        {
            if (temporaryFileCreated && !committed)
            {
                CleanUpTemporaryFile(temporaryPath);
            }
        }
    }

    private static bool IsInvalidRequest(DiagnosticReportSaveSelection? selection, string? content) =>
        selection is null || string.IsNullOrWhiteSpace(selection.FilePath) || content is null;

    private void CleanUpTemporaryFile(string? temporaryPath)
    {
        if (temporaryPath is null)
        {
            return;
        }

        try
        {
            if (_fileSystem.FileExists(temporaryPath))
            {
                _fileSystem.DeleteFile(temporaryPath);
            }
        }
        catch (Exception)
        {
            // Cleanup failure never turns a failed save into a success. Only the exact
            // temporary file created by this operation is considered for deletion.
        }
    }
}
