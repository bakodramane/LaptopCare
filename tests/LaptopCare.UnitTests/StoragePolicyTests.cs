using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class StoragePolicyTests
{
    private static StorageRootProbe ValidProbe => new(
        Exists: true,
        IsDirectory: true,
        LocationKind: StorageLocationKind.FixedDrive,
        IsReparsePoint: false,
        IsOfflinePlaceholder: false,
        IsProtectedLocation: false);

    [Theory]
    [InlineData("C:\\Users\\Test\\", "C:\\Users\\Test")]
    [InlineData("c:/Users/Test/./Docs/../Pictures", "C:\\Users\\Test\\Pictures")]
    [InlineData("C:\\", "C:\\")]
    [InlineData("C:\\a\\..\\..\\b", "C:\\b")]
    [InlineData("\"D:\\Data Folder\"", "D:\\Data Folder")]
    public void WindowsPath_NormalizesLocalDrivePaths(string input, string expected)
    {
        Assert.True(WindowsPath.TryNormalizeLocalPath(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null, FolderScopeRejectionReason.EmptyPath)]
    [InlineData("   ", FolderScopeRejectionReason.EmptyPath)]
    [InlineData("Users\\Test", FolderScopeRejectionReason.RelativePath)]
    [InlineData("C:Users\\Test", FolderScopeRejectionReason.RelativePath)]
    [InlineData("\\\\server\\share\\folder", FolderScopeRejectionReason.NetworkOrDevicePath)]
    [InlineData("//server/share", FolderScopeRejectionReason.NetworkOrDevicePath)]
    [InlineData("\\\\?\\C:\\folder", FolderScopeRejectionReason.NetworkOrDevicePath)]
    [InlineData("\\\\.\\C:\\folder", FolderScopeRejectionReason.NetworkOrDevicePath)]
    [InlineData("C:\\bad<name", FolderScopeRejectionReason.InvalidPath)]
    [InlineData("C:\\bad:name", FolderScopeRejectionReason.InvalidPath)]
    [InlineData("C:\\a\0b", FolderScopeRejectionReason.InvalidPath)]
    public void WindowsPath_RejectsNonLocalOrInvalidPaths(string? input, FolderScopeRejectionReason expectedReason)
    {
        Assert.False(WindowsPath.TryNormalizeLocalPath(input, out var normalized, out var reason));
        Assert.Equal(expectedReason, reason);
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void WindowsPath_AcceptsLongPathsAndHelpersAreCaseInsensitive()
    {
        var longPath = "C:\\" + string.Join('\\', Enumerable.Repeat(new string('a', 100), 4));
        Assert.True(WindowsPath.TryNormalizeLocalPath(longPath, out var normalized));
        Assert.Equal(longPath, normalized);
        Assert.True(normalized.Length > 260);

        Assert.True(WindowsPath.IsUnderOrEqual("c:\\users\\test\\sub", "C:\\Users\\Test"));
        Assert.False(WindowsPath.IsUnderOrEqual("C:\\Users\\Test2", "C:\\Users\\Test"));
        Assert.True(WindowsPath.IsUnderOrEqual("C:\\anything", "C:\\"));
        Assert.Equal("sub\\file.txt", WindowsPath.GetRelativePath("C:\\Users\\Test", "C:\\Users\\Test\\sub\\file.txt"));
        Assert.Equal("C:\\Users\\Test\\sub", WindowsPath.GetParent("C:\\Users\\Test\\sub\\file.txt"));
        Assert.Equal("C:\\Users\\Test", WindowsPath.GetParent("C:\\Users\\Test\\sub"));
        Assert.Null(WindowsPath.GetParent("C:\\"));
        Assert.Equal("file.txt", WindowsPath.GetName("C:\\Users\\Test\\file.txt"));
        Assert.Equal(".txt", WindowsPath.GetExtension("file.txt"));
        Assert.Equal(string.Empty, WindowsPath.GetExtension("file"));
        Assert.Equal(string.Empty, WindowsPath.GetExtension(".hidden"));
        Assert.Equal("C:\\Users\\Test\\file.txt", WindowsPath.Combine("C:\\Users\\Test", "file.txt"));
        Assert.Equal("C:\\file.txt", WindowsPath.Combine("C:\\", "file.txt"));
        Assert.Equal("\\\\?\\C:\\Users", WindowsPath.ToExtendedPath("C:\\Users"));
        Assert.Equal("C:\\Users", WindowsPath.StripExtendedPrefix("\\\\?\\C:\\Users"));
    }

    [Fact]
    public void FolderScopePolicy_AcceptsValidLocalFolderAndNormalizesPath()
    {
        var result = FolderScopePolicy.Validate("c:\\Users\\Test\\Docs\\", ValidProbe);

        Assert.True(result.IsValid);
        Assert.Equal("C:\\Users\\Test\\Docs", result.NormalizedPath);
        Assert.Equal(FolderScopeRejectionReason.None, result.Reason);
    }

    [Theory]
    [InlineData(StorageLocationKind.Network, true, true, false, false, false, FolderScopeRejectionReason.NetworkOrDevicePath)]
    [InlineData(StorageLocationKind.Removable, true, true, false, false, false, FolderScopeRejectionReason.NotFixedDrive)]
    [InlineData(StorageLocationKind.Other, true, true, false, false, false, FolderScopeRejectionReason.NotFixedDrive)]
    [InlineData(StorageLocationKind.Missing, false, false, false, false, false, FolderScopeRejectionReason.NotFound)]
    [InlineData(StorageLocationKind.FixedDrive, false, false, false, false, false, FolderScopeRejectionReason.NotFound)]
    [InlineData(StorageLocationKind.FixedDrive, true, false, false, false, false, FolderScopeRejectionReason.NotDirectory)]
    [InlineData(StorageLocationKind.FixedDrive, true, true, false, true, false, FolderScopeRejectionReason.ProtectedLocation)]
    [InlineData(StorageLocationKind.FixedDrive, true, true, true, false, false, FolderScopeRejectionReason.ReparsePoint)]
    [InlineData(StorageLocationKind.FixedDrive, true, true, false, false, true, FolderScopeRejectionReason.OfflinePlaceholder)]
    public void FolderScopePolicy_RejectsUnsafeRoots(
        StorageLocationKind locationKind,
        bool exists,
        bool isDirectory,
        bool isReparsePoint,
        bool isProtected,
        bool isOffline,
        FolderScopeRejectionReason expectedReason)
    {
        var probe = new StorageRootProbe(exists, isDirectory, locationKind, isReparsePoint, isOffline, isProtected);

        var result = FolderScopePolicy.Validate("C:\\Users\\Test\\Docs", probe);

        Assert.False(result.IsValid);
        Assert.Equal(expectedReason, result.Reason);
    }

    [Fact]
    public void FolderScopePolicy_RejectsNetworkBeforeProbe()
    {
        var result = FolderScopePolicy.Validate("\\\\server\\share", ValidProbe);

        Assert.False(result.IsValid);
        Assert.Equal(FolderScopeRejectionReason.NetworkOrDevicePath, result.Reason);
    }

    [Fact]
    public void FolderScopePolicy_RejectsUnverifiedTraversal()
    {
        var result = FolderScopePolicy.Validate("C:\\Users\\Test\\Docs", ValidProbe with { IsTraversalVerified = false });

        Assert.False(result.IsValid);
        Assert.Equal(FolderScopeRejectionReason.TraversalNotVerified, result.Reason);
    }

    [Fact]
    public void FolderScopePolicy_ValidatesExclusionsAgainstSelectedRoot()
    {
        var valid = FolderScopePolicy.ValidateWithExclusions(
            "C:\\Scope",
            ValidProbe,
            ["node_modules", "cache\\temp", "C:\\Scope\\logs"]);

        Assert.True(valid.IsValid);
        Assert.Equal(["node_modules", "cache\\temp", "logs"], valid.Exclusions.Entries);
        Assert.True(valid.Exclusions.IsExcluded("C:\\Scope\\a\\node_modules", "node_modules"));
        Assert.True(valid.Exclusions.IsExcluded("C:\\Scope\\cache\\temp\\x.bin", "x.bin"));
        Assert.True(valid.Exclusions.IsExcluded("C:\\Scope\\logs\\a.txt", "a.txt"));
        Assert.False(valid.Exclusions.IsExcluded("C:\\Scope\\logbook\\a.txt", "logbook"));

        var outside = FolderScopePolicy.ValidateWithExclusions(
            "C:\\Scope",
            ValidProbe,
            ["C:\\Other\\folder"]);
        Assert.False(outside.IsValid);
        Assert.Equal(FolderScopeRejectionReason.InvalidExclusion, outside.Reason);
        Assert.Equal("C:\\Other\\folder", outside.InvalidExclusion);

        var escaping = FolderScopePolicy.ValidateWithExclusions("C:\\Scope", ValidProbe, ["..\\secret"]);
        Assert.False(escaping.IsValid);
        Assert.Equal(FolderScopeRejectionReason.InvalidExclusion, escaping.Reason);

        var network = FolderScopePolicy.ValidateWithExclusions("C:\\Scope", ValidProbe, ["\\\\server\\share"]);
        Assert.False(network.IsValid);
        Assert.Equal(FolderScopeRejectionReason.InvalidExclusion, network.Reason);
    }

    [Fact]
    public void ExclusionSet_MatchesNamesAnywhereAndPathsByPrefix()
    {
        Assert.True(StorageExclusionSet.TryCreate(
            "C:\\Scope",
            ["node_modules; cache\\temp\r\nC:\\Scope\\logs", "node_modules"],
            out var exclusions,
            out var invalid));
        Assert.Null(invalid);
        Assert.Equal(["node_modules", "cache\\temp", "logs"], exclusions.Entries);

        Assert.True(exclusions.IsExcluded("C:\\Scope\\deep\\node_modules", "node_modules"));
        Assert.True(exclusions.IsExcluded("C:\\Scope\\cache\\temp", "temp"));
        Assert.True(exclusions.IsExcluded("C:\\Scope\\cache\\temp\\file.dat", "file.dat"));
        Assert.True(exclusions.IsExcluded("C:\\Scope\\logs\\file.txt", "file.txt"));
        Assert.False(exclusions.IsExcluded("C:\\Scope\\cache\\temporary", "temporary"));
        Assert.False(exclusions.IsExcluded("C:\\Scope\\logs2\\file.txt", "file.txt"));
        Assert.False(StorageExclusionSet.Empty.IsExcluded("C:\\Scope\\a.txt", "a.txt"));
    }

    [Fact]
    public async Task FolderScopeService_MapsInspectionFailuresAndHonoursCancellation()
    {
        var root = "C:\\Scope";
        var fake = new FakeStorageFileSystem { RootProbe = ValidProbe };
        var service = new FolderScopeService(fake);

        var valid = await service.ValidateAsync(root, [], CancellationToken.None);
        Assert.True(valid.IsValid);
        Assert.Equal(1, fake.InspectRootCallCount);

        var malformed = await service.ValidateAsync("relative\\path", [], CancellationToken.None);
        Assert.False(malformed.IsValid);
        Assert.Equal(FolderScopeRejectionReason.RelativePath, malformed.Reason);
        Assert.Equal(1, fake.InspectRootCallCount);

        fake.InspectRootHandler = (_, _) => throw new UnauthorizedAccessException();
        var inaccessible = await service.ValidateAsync(root, [], CancellationToken.None);
        Assert.False(inaccessible.IsValid);
        Assert.Equal(FolderScopeRejectionReason.Inaccessible, inaccessible.Reason);

        fake.InspectRootHandler = (_, _) => throw new IOException("gone");
        var failed = await service.ValidateAsync(root, [], CancellationToken.None);
        Assert.False(failed.IsValid);
        Assert.Equal(FolderScopeRejectionReason.Inaccessible, failed.Reason);

        fake.InspectRootHandler = null;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ValidateAsync(root, [], cts.Token));
    }

    [Fact]
    public void StorageFileFilter_MatchesSizeExtensionAndModificationRange()
    {
        var files = new[]
        {
            MakeFile("small.txt", 100, "2026-01-01T00:00:00Z"),
            MakeFile("medium.JPG", 10_000, "2026-02-01T00:00:00Z"),
            MakeFile("large.zip", 50_000, "2026-03-01T00:00:00Z"),
            MakeFile("noext", 10_000, "2026-02-15T00:00:00Z"),
        };

        var bySize = new StorageFileFilter(MinimumLogicalBytes: 10_000, MaximumLogicalBytes: 50_000);
        Assert.Equal(["medium.JPG", "large.zip", "noext"], bySize.Apply(files).Select(file => file.Name));

        var byExtension = new StorageFileFilter(Extensions: new HashSet<string> { ".jpg", ".zip" });
        Assert.Equal(["medium.JPG", "large.zip"], byExtension.Apply(files).Select(file => file.Name));

        var byDate = new StorageFileFilter(
            ModifiedFromUtc: DateTimeOffset.Parse("2026-02-01T00:00:00Z"),
            ModifiedBeforeUtc: DateTimeOffset.Parse("2026-03-01T00:00:00Z"));
        Assert.Equal(["medium.JPG", "noext"], byDate.Apply(files).Select(file => file.Name));

        var combined = new StorageFileFilter(
            MinimumLogicalBytes: 10_000,
            MaximumLogicalBytes: 20_000,
            Extensions: new HashSet<string> { ".jpg" },
            ModifiedFromUtc: DateTimeOffset.Parse("2026-01-15T00:00:00Z"),
            ModifiedBeforeUtc: DateTimeOffset.Parse("2026-03-01T00:00:00Z"));
        Assert.Equal(["medium.JPG"], combined.Apply(files).Select(file => file.Name));
        Assert.Equal(files.Length, StorageFileFilter.All.Apply(files).Count);
    }

    private static ScannedFile MakeFile(string name, long logicalBytes, string modifiedUtc) =>
        new(
            $"C:\\Scope\\{name}",
            string.Empty,
            name,
            WindowsPath.GetExtension(name),
            logicalBytes,
            logicalBytes,
            DateTimeOffset.Parse(modifiedUtc),
            null);
}
