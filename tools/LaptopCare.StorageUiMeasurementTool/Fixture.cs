using LaptopCare.UnitTests.Fakes;
using LaptopCare.Core.Storage;

namespace LaptopCare.StorageUiMeasurementTool;

/// <summary>Deterministic synthetic in-memory tree. No real file system access.</summary>
internal static class Fixture
{
    public const string Root = @"C:\Fixture";
    private const int FolderCount = 300;
    private static readonly string[] Extensions = [".jpg", ".PNG", ".Log", ".txt", ".pdf", ".MP4", ".zip", ".csv"];

    public static (FakeStorageFileSystem Files, int DuplicateFiles) Create(int rows)
    {
        var files = new FakeStorageFileSystem();
        var random = new Random(12345);
        files.AddFolder(Root);
        for (var folder = 0; folder < FolderCount; folder++)
        {
            files.AddFolder($@"{Root}\folder-{folder:D3}");
        }

        // About 10% of files are duplicates in groups of five. Their sizes stay below
        // the smallest unique size, so content is only needed for them.
        var duplicates = rows / 10 / 5 * 5;
        var uniqueSizes = new HashSet<long>();
        byte[] content = [];
        for (var i = 0; i < rows; i++)
        {
            long size;
            if (i < duplicates)
            {
                size = 100 + (i / 5);
                if (i % 5 == 0)
                {
                    content = new byte[size];
                    Array.Fill(content, (byte)(i / 5));
                }
            }
            else
            {
                size = (long)Math.Pow(2, 14 + (16 * random.NextDouble()));
                while (!uniqueSizes.Add(size))
                {
                    size++;
                }
            }

            var path = $@"{Root}\folder-{random.Next(FolderCount):D3}\file-{random.Next(1_000_000):D6}-{i:D6}{Extensions[random.Next(Extensions.Length)]}";
            var modified = new DateTimeOffset(2019, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(random.Next(220_000_000));
            files.AddFile(path, size, modified: modified, identity: new FileIdentity(1, 0, (ulong)i + 1));
            if (i < duplicates)
            {
                files.SetContent(path, content);
            }
        }

        return (files, duplicates);
    }
}
