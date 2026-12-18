using LaptopCare.Core.Software;

namespace LaptopCare.Application.Abstractions;

/// <summary>
/// Read-only installed-software source. Implementations must only read supported
/// Windows uninstall registry entries, must not write the registry or uninstall
/// anything, and should isolate per-source and per-entry access failures into
/// <see cref="InstalledSoftwareReadResult.Issues"/>. Blocking calls are made on a
/// worker thread by <see cref="Services.InstalledSoftwareService"/>.
/// </summary>
public interface IInstalledSoftwareReader
{
    InstalledSoftwareReadResult Read(CancellationToken cancellationToken);
}
