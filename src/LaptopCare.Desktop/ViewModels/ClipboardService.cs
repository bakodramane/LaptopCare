using System.Windows;

namespace LaptopCare.Desktop.ViewModels;

public interface IClipboard
{
    void SetText(string text);
}

public sealed class SystemClipboard : IClipboard
{
    public void SetText(string text) => Clipboard.SetText(text);
}
