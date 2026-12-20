using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.MeasurementTool;
using LaptopCare.Windows;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class ScanMeasurementFixtureTests
{
    [Fact]
    public async Task PhysicalFixture_ScanMatchesExpectedAndRemovesOnlyOwnedDirectory()
    {
        var plan = ScanFixturePlan.Create(
            seed: 1234,
            groupCount: 1,
            leafDirectoriesPerGroup: 1,
            filesPerLeafDirectory: 3,
            rootFileCount: 1);
        var parent = Path.Combine(
            Path.GetTempPath(),
            "LaptopCareScanFixtureParent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        var sibling = Path.Combine(parent, "keep-sibling.txt");
        File.WriteAllText(sibling, "keep");
        try
        {
            var factory = new PhysicalScanFixtureFactory();
            var fixture = factory.Create(plan, parent);
            var root = fixture.RootPath;
            Assert.True(Directory.Exists(root));
            Assert.StartsWith(PhysicalScanFixtureFactory.DirectoryPrefix, Path.GetFileName(root), StringComparison.Ordinal);

            var fileSystem = new WindowsStorageFileSystem();
            var scope = new FolderScopeService(fileSystem);
            var validation = await scope.ValidateAsync(root, [], CancellationToken.None);
            Assert.True(validation.IsValid);

            var service = new StorageAnalysisService(fileSystem, new SystemClock());
            var result = await service.ScanAsync(
                new StorageScanRequest(validation.NormalizedPath, validation.Exclusions, MaxConcurrency: 2),
                null,
                CancellationToken.None);

            Assert.Equal(StorageScanOutcome.Complete, result.Outcome);
            Assert.Equal(plan.FileCount, result.Files.Count);
            Assert.Equal(plan.FileCount, result.Totals.FileCount);
            Assert.Equal(plan.DirectoryCount, result.Totals.DirectoryCount);
            Assert.Equal(plan.TotalLogicalBytes, result.Totals.LogicalBytes);
            Assert.Equal(0, result.SkippedTotalCount);
            Assert.Equal(0, result.Totals.DeduplicatedFileCount);
            Assert.Equal(0, result.Totals.IdentityUnknownFileCount);
            Assert.Equal(FolderScopeRejectionReason.None, result.RejectionReason);
            Assert.NotNull(fixture.Info);
            Assert.Equal(plan.FileCount, fixture.Info.FileCount);

            fixture.Dispose();
            Assert.True(fixture.CleanupSucceeded);
            Assert.Null(fixture.CleanupFailureCode);
            Assert.False(Directory.Exists(root));
            Assert.True(Directory.Exists(parent));
            Assert.True(File.Exists(sibling));
        }
        finally
        {
            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, recursive: true);
            }
        }
    }
}
