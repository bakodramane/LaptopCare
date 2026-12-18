using LaptopCare.Desktop.ViewModels;

namespace LaptopCare.WindowsTests;

internal sealed class FakeClipboard : IClipboard
{
    public List<string> Texts { get; } = [];

    public Exception? Failure { get; set; }

    public void SetText(string text)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Texts.Add(text);
    }
}
