using System.Text;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DiagnosticReportFileWriterTests
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    [Fact]
    public void WriteFailure_PreservesOriginalAndRemovesTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem
        {
            WriteException = new IOException("Synthetic write failure at C:\\Users\\alice\\secret.txt"),
            WritePartialBeforeFailure = true,
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "LaptopCare résumé\nreplacement\n");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.NotEqual(destination, fileSystem.TemporaryPath);
        Assert.Equal(directory.Path, Path.GetDirectoryName(fileSystem.TemporaryPath));
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void FlushFailure_PreservesOriginalAndRemovesTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem
        {
            FlushException = new IOException("Synthetic flush failure"),
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "replacement that must not be committed");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.True(fileSystem.LastStream?.FlushAttempted ?? false);
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void CloseFailure_PreservesOriginalAndRemovesTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem
        {
            CloseException = new IOException("Synthetic close failure"),
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "replacement that must not be committed");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void ReplacementFailure_PreservesOriginalAndRemovesTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem
        {
            ReplaceException = new IOException("Synthetic replacement failure"),
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "replacement that must not be committed");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.Equal(1, fileSystem.ReplaceCount);
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void CleanupFailureAfterFailedReplacement_DoesNotReportSuccess()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem
        {
            ReplaceException = new IOException("Synthetic replacement failure"),
            DeleteException = new IOException("Synthetic cleanup failure"),
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "replacement that must not be committed");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.True(File.Exists(fileSystem.TemporaryPath));
        var remaining = RemainingNames(directory.Path);
        Assert.Equal(2, remaining.Length);
        Assert.Contains(Path.GetFileName(destination), remaining);
        Assert.Contains(Path.GetFileName(fileSystem.TemporaryPath), remaining);
    }

    [Fact]
    public void NewDestinationAppearingAfterSelection_IsRefusedWithoutOverwritingIt()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "new-report.txt");
        var fileSystem = new FaultInjectingFileSystem
        {
            BeforeCommitNew = () => File.WriteAllText(destination, "appeared after selection"),
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination),
            "LaptopCare new report\n");

        Assert.Equal(DiagnosticReportSaveStatus.OverwriteRequired, status);
        Assert.Equal("appeared after selection", File.ReadAllText(destination));
        Assert.Equal(1, fileSystem.CommitNewCount);
        Assert.Equal(0, fileSystem.ReplaceCount);
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["new-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void CancelledOverwrite_LeavesExistingReportUnchangedAndWritesNoTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem();
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination),
            "replacement without consent");

        Assert.Equal(DiagnosticReportSaveStatus.OverwriteRequired, status);
        Assert.Equal("original report", File.ReadAllText(destination));
        Assert.Equal(0, fileSystem.CreateCount);
        Assert.Equal(0, fileSystem.ReplaceCount);
        Assert.Null(fileSystem.TemporaryPath);
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void ConfirmedReplacement_WritesCompleteUtf8WithoutBomAndCleansTemporaryFile()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        const string content = "LaptopCare résumé — ligne 2\nCaractères : é, è, ç, €\n";
        var fileSystem = new FaultInjectingFileSystem();
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            content);

        Assert.Equal(DiagnosticReportSaveStatus.Saved, status);
        var bytes = File.ReadAllBytes(destination);
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal(Utf8NoBom.GetBytes(content), bytes);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal(1, fileSystem.ReplaceCount);
        Assert.Equal(0, fileSystem.CommitNewCount);
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.NotEqual(destination, fileSystem.TemporaryPath);
        Assert.Equal(directory.Path, Path.GetDirectoryName(fileSystem.TemporaryPath));
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Equal(["existing-report.txt"], RemainingNames(directory.Path));
    }

    [Fact]
    public void OverwriteConsentForDifferentDestination_IsRefused()
    {
        using var directory = new DisposableDirectory();
        var confirmedPath = Path.Combine(directory.Path, "confirmed-report.txt");
        var changedPath = Path.Combine(directory.Path, "changed-report.txt");
        File.WriteAllText(confirmedPath, "confirmed original");
        File.WriteAllText(changedPath, "changed original");
        var fileSystem = new FaultInjectingFileSystem();
        var writer = new DiagnosticReportFileWriter(fileSystem);
        var changedSelection = new DiagnosticReportSaveSelection(confirmedPath).ConfirmOverwrite()
            with { FilePath = changedPath };

        Assert.False(changedSelection.HasConfirmedOverwriteForDestination);
        var status = writer.Write(changedSelection, "replacement for another path");

        Assert.Equal(DiagnosticReportSaveStatus.OverwriteRequired, status);
        Assert.Equal("confirmed original", File.ReadAllText(confirmedPath));
        Assert.Equal("changed original", File.ReadAllText(changedPath));
        Assert.Equal(0, fileSystem.CreateCount);
        Assert.Equal(0, fileSystem.ReplaceCount);
    }

    [Fact]
    public void ConfirmedDestinationMissingBeforeReplacement_IsRefused()
    {
        using var directory = new DisposableDirectory();
        var destination = Path.Combine(directory.Path, "existing-report.txt");
        File.WriteAllText(destination, "original report");
        var fileSystem = new FaultInjectingFileSystem();
        fileSystem.OnFileExists = path =>
        {
            if (path == destination && fileSystem.CreateCount > 0)
            {
                File.Delete(destination);
            }
        };
        var writer = new DiagnosticReportFileWriter(fileSystem);

        var status = writer.Write(
            new DiagnosticReportSaveSelection(destination).ConfirmOverwrite(),
            "replacement after the target disappeared");

        Assert.Equal(DiagnosticReportSaveStatus.WriteFailed, status);
        Assert.False(File.Exists(destination));
        Assert.Equal(0, fileSystem.ReplaceCount);
        Assert.NotNull(fileSystem.TemporaryPath);
        Assert.False(File.Exists(fileSystem.TemporaryPath));
        Assert.Empty(RemainingNames(directory.Path));
    }

    private static string[] RemainingNames(string directory) =>
        Directory.GetFileSystemEntries(directory)
            .Select(path => Path.GetFileName(path))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray()!;

    private sealed class DisposableDirectory : IDisposable
    {
        public DisposableDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "LaptopCareReportWriterTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private sealed class FaultInjectingFileSystem : IDiagnosticReportFileSystem
    {
        private readonly PhysicalDiagnosticReportFileSystem _inner = new();

        public Exception? WriteException { get; set; }

        public bool WritePartialBeforeFailure { get; set; }

        public Exception? FlushException { get; set; }

        public Exception? CloseException { get; set; }

        public Exception? ReplaceException { get; set; }

        public Exception? DeleteException { get; set; }

        public Action? BeforeCommitNew { get; set; }

        public Action? BeforeReplace { get; set; }

        public Action<string>? OnFileExists { get; set; }

        public string? TemporaryPath { get; private set; }

        public FaultStream? LastStream { get; private set; }

        public int CreateCount { get; private set; }

        public int CommitNewCount { get; private set; }

        public int ReplaceCount { get; private set; }

        public bool FileExists(string path)
        {
            OnFileExists?.Invoke(path);
            return _inner.FileExists(path);
        }

        public Stream CreateNewFile(string path)
        {
            CreateCount++;
            TemporaryPath = path;
            var innerStream = _inner.CreateNewFile(path);
            LastStream = new FaultStream(
                innerStream,
                WriteException,
                WritePartialBeforeFailure,
                FlushException,
                CloseException);
            return LastStream;
        }

        public void CommitNewFile(string temporaryPath, string destinationPath)
        {
            CommitNewCount++;
            BeforeCommitNew?.Invoke();
            _inner.CommitNewFile(temporaryPath, destinationPath);
        }

        public void ReplaceFile(string temporaryPath, string destinationPath)
        {
            ReplaceCount++;
            BeforeReplace?.Invoke();
            if (ReplaceException is not null)
            {
                throw ReplaceException;
            }

            _inner.ReplaceFile(temporaryPath, destinationPath);
        }

        public void DeleteFile(string path)
        {
            if (DeleteException is not null)
            {
                throw DeleteException;
            }

            _inner.DeleteFile(path);
        }
    }

    private sealed class FaultStream : Stream
    {
        private readonly Stream _inner;
        private readonly Exception? _writeException;
        private readonly bool _writePartialBeforeFailure;
        private readonly Exception? _flushException;
        private readonly Exception? _closeException;
        private bool _disposed;

        public FaultStream(
            Stream inner,
            Exception? writeException,
            bool writePartialBeforeFailure,
            Exception? flushException,
            Exception? closeException)
        {
            _inner = inner;
            _writeException = writeException;
            _writePartialBeforeFailure = writePartialBeforeFailure;
            _flushException = flushException;
            _closeException = closeException;
        }

        public bool FlushAttempted { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => _inner.CanWrite;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush()
        {
            FlushAttempted = true;
            _inner.Flush();
            if (_flushException is not null)
            {
                throw _flushException;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_writeException is not null)
            {
                if (_writePartialBeforeFailure && count > 1)
                {
                    _inner.Write(buffer, offset, count / 2);
                }

                throw _writeException;
            }

            _inner.Write(buffer, offset, count);
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!disposing || _disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _inner.Dispose();
            }
            finally
            {
                if (_closeException is not null)
                {
                    throw _closeException;
                }
            }
        }
    }
}
