using LaptopCare.Application.Abstractions;
using Microsoft.Win32;

namespace LaptopCare.Desktop;

/// <summary>
/// Folder picker adapter. The picker only chooses a path; it does not start a scan.
/// </summary>
public sealed class WindowsFolderPicker : IFolderPicker
{
    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
