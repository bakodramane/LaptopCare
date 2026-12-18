using LaptopCare.Application.Abstractions;

namespace LaptopCare.Application.Services;

/// <summary>
/// Default file-system operations for report saving. Temporary files are committed
/// with File.Move in the same directory: a non-overwriting move for a new target and
/// an overwriting move only after explicit overwrite consent for the same path.
/// </summary>
public sealed class PhysicalDiagnosticReportFileSystem : IDiagnosticReportFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public Stream CreateNewFile(string path) =>
        new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

    public void CommitNewFile(string temporaryPath, string destinationPath)
    {
        if (File.Exists(destinationPath) || Directory.Exists(destinationPath))
        {
            throw new DiagnosticReportDestinationExistsException();
        }

        try
        {
            File.Move(temporaryPath, destinationPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(destinationPath) || Directory.Exists(destinationPath))
        {
            throw new DiagnosticReportDestinationExistsException();
        }
    }

    public void ReplaceFile(string temporaryPath, string destinationPath) =>
        File.Move(temporaryPath, destinationPath, overwrite: true);

    public void DeleteFile(string path) => File.Delete(path);
}
