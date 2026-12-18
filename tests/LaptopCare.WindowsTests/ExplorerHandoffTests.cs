using System.Threading;
using System.Windows.Threading;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

/// <summary>
/// Deterministic WPF view-model tests for the asynchronous Explorer handoff.
/// They use a gated fake presenter and never open Explorer or modify user files.
/// </summary>
public sealed class ExplorerHandoffTests
{
    [Fact]
    public void PendingExplorerHandoff_OldCompletionDoesNotRestoreStatusAfterScopeOrResultsChange()
    {
        RunOnSta(() =>
        {
            var exclusions = CreateHarness();
            exclusions.Storage.SelectedDuplicateFile = exclusions.CopyRow;
            var pending = StartPending(exclusions, exclusions.CopyPath, out var gate, out _);
            exclusions.Storage.ExclusionsText = "skip.txt";
            PumpDispatcher();
            Assert.False(exclusions.Storage.HasDuplicateResult);
            AssertNoExplorerPresentation(exclusions);
            gate.SetResult(LaunchResult.Opened());
            WaitWithDispatcher(pending, "stale exclusions completion");
            AssertNoExplorerPresentation(exclusions);
            Assert.False(exclusions.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));

            var folder = CreateHarness();
            folder.Storage.SelectedDuplicateFile = folder.CopyRow;
            pending = StartPending(folder, folder.CopyPath, out gate, out _);
            folder.Picker.NextFolder = "C:\\Users\\Test\\Other";
            WaitWithDispatcher(folder.Storage.PickFolderAsync(), "folder change");
            AssertNoExplorerPresentation(folder);
            gate.SetResult(LaunchResult.Unavailable(ErrorCategory.NotFound));
            WaitWithDispatcher(pending, "stale folder completion");
            AssertNoExplorerPresentation(folder);

            var results = CreateHarness();
            results.ReportRow.IsProposedCandidate = true;
            results.Storage.SelectedDuplicateFile = results.CopyRow;
            pending = StartPending(results, results.CopyPath, out gate, out _);
            WaitWithDispatcher(results.Storage.FindDuplicatesAsync(), "new discovery");
            Assert.True(results.Storage.HasDuplicateResult);
            AssertNoExplorerPresentation(results);
            gate.SetResult(LaunchResult.Failed(ErrorCategory.LaunchFailed));
            WaitWithDispatcher(pending, "stale discovery completion");
            AssertNoExplorerPresentation(results);
            Assert.Empty(results.Activity.Records);
        });
    }

    [Fact]
    public void PendingExplorerHandoff_FocusChangeAndOverlapKeepSubmittedCopy()
    {
        RunOnSta(() =>
        {
            var harness = CreateHarness();
            harness.ReportRow.IsProposedCandidate = true;
            var proposalSummaryBefore = harness.Storage.DuplicatePlanSummaryText;
            harness.Storage.SelectedDuplicateFile = harness.CopyRow;
            var pending = StartPending(harness, harness.CopyPath, out var gate, out var token);

            harness.Storage.SelectedDuplicateFile = harness.ReportRow;
            Assert.Contains(harness.ReportPath, harness.Storage.DuplicateExplorerTargetText);
            Assert.Contains(
                "marked as a proposed",
                harness.Storage.DuplicateExplorerTargetText,
                StringComparison.OrdinalIgnoreCase);
            Assert.False(harness.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));

            WaitWithDispatcher(harness.Storage.ShowDuplicateInExplorerAsync(), "overlapping duplicate handoff");
            Assert.Single(harness.Presenter.Calls);
            harness.Storage.SelectedFile = harness.Storage.FileRows.First();
            WaitWithDispatcher(harness.Storage.ShowInExplorerAsync(), "overlapping scan handoff");
            Assert.Single(harness.Presenter.Calls);
            Assert.Equal(harness.CopyPath, harness.Presenter.Calls[0]);
            Assert.False(token.CanBeCanceled);

            gate.SetResult(LaunchResult.Opened());
            WaitWithDispatcher(pending, "delayed duplicate success");
            var expected = harness.Localization.Current.FolderDuplicateExplorerSuccess(harness.CopyPath);
            Assert.Equal(expected, harness.Storage.ExplorerStatusText);
            Assert.Contains(harness.CopyPath, harness.Storage.ExplorerStatusText);
            Assert.DoesNotContain(harness.ReportPath, harness.Storage.ExplorerStatusText);
            Assert.DoesNotContain("currently selected", harness.Storage.ExplorerStatusText, StringComparison.OrdinalIgnoreCase);
            Assert.True(harness.Storage.HasDuplicateExplorerStatus);
            Assert.False(harness.Storage.HasScanExplorerStatus);
            Assert.Equal(proposalSummaryBefore, harness.Storage.DuplicatePlanSummaryText);
            Assert.True(harness.ReportRow.IsProposedCandidate);
            Assert.False(harness.CopyRow.IsProposedCandidate);
            Assert.True(harness.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));
            Assert.Empty(harness.Activity.Records);
        });
    }

    [Fact]
    public void PendingExplorerHandoff_DelayedFailureAfterFocusChangeReportsFailureAndPreservesProposals()
    {
        RunOnSta(() =>
        {
            var harness = CreateHarness();
            harness.ReportRow.IsProposedCandidate = true;
            var proposalSummaryBefore = harness.Storage.DuplicatePlanSummaryText;
            harness.Storage.SelectedDuplicateFile = harness.CopyRow;
            var pending = StartPending(harness, harness.CopyPath, out var gate, out _);

            harness.Storage.SelectedDuplicateFile = harness.ReportRow;
            gate.SetResult(LaunchResult.Unavailable(ErrorCategory.NotFound));
            WaitWithDispatcher(pending, "delayed duplicate failure");

            Assert.Equal(
                harness.Localization.Current.FolderExplorerFailure(ErrorCategory.NotFound),
                harness.Storage.ExplorerStatusText);
            Assert.True(harness.Storage.HasDuplicateExplorerStatus);
            Assert.False(harness.Storage.HasScanExplorerStatus);
            Assert.True(harness.Storage.HasDuplicateExplorerFailure);
            Assert.Equal(
                harness.Localization.Current.FolderExplorerFailureGuidance(ErrorCategory.NotFound),
                harness.Storage.ExplorerFailureGuidanceText);
            Assert.Equal(proposalSummaryBefore, harness.Storage.DuplicatePlanSummaryText);
            Assert.True(harness.ReportRow.IsProposedCandidate);
            Assert.False(harness.CopyRow.IsProposedCandidate);
            Assert.True(harness.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));
            Assert.Empty(harness.Activity.Records);
        });
    }

    [Fact]
    public void PendingExplorerHandoff_DisposedBeforeCompletionDoesNotUpdateStateOrReenableCommands()
    {
        RunOnSta(() =>
        {
            var harness = CreateHarness();
            harness.Storage.SelectedFile = harness.Storage.FileRows.First();
            harness.Storage.SelectedDuplicateFile = harness.CopyRow;
            var pending = StartPending(harness, harness.CopyPath, out var gate, out var token);
            var changesAfterDispose = new List<string?>();
            harness.Storage.PropertyChanged += (_, args) => changesAfterDispose.Add(args.PropertyName);

            harness.Storage.Dispose();
            changesAfterDispose.Clear();
            gate.SetResult(LaunchResult.Opened());
            WaitWithDispatcher(pending, "completion after dispose");

            AssertNoExplorerPresentation(harness);
            Assert.False(harness.Storage.ShowDuplicateInExplorerCommand.CanExecute(null));
            Assert.False(harness.Storage.ShowInExplorerCommand.CanExecute(null));
            Assert.Empty(changesAfterDispose);
            Assert.False(token.CanBeCanceled);
            Assert.Empty(harness.Activity.Records);
        });
    }

    private static Task StartPending(
        Harness harness,
        string expectedPath,
        out TaskCompletionSource<LaunchResult> gate,
        out CancellationToken observedToken)
    {
        var completion = new TaskCompletionSource<LaunchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        harness.Presenter.Handler = (_, cancellationToken) =>
        {
            token = cancellationToken;
            return completion.Task;
        };
        var pending = harness.Storage.ShowDuplicateInExplorerAsync();
        Assert.Equal(expectedPath, Assert.Single(harness.Presenter.Calls));
        Assert.False(harness.Storage.HasExplorerStatus);
        gate = completion;
        observedToken = token;
        return pending;
    }

    private static void AssertNoExplorerPresentation(Harness harness)
    {
        Assert.False(harness.Storage.HasExplorerStatus);
        Assert.False(harness.Storage.HasScanExplorerStatus);
        Assert.False(harness.Storage.HasDuplicateExplorerStatus);
        Assert.False(harness.Storage.HasDuplicateExplorerFailure);
        Assert.Equal(string.Empty, harness.Storage.ExplorerStatusText);
        Assert.Equal(string.Empty, harness.Storage.ExplorerFailureGuidanceText);
    }

    private static Harness CreateHarness()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clock = new FakeClock();
        var activity = new InMemoryActivityStore();
        var actions = new MaintenanceActionService(new FakePlatformLauncher(), activity, clock);
        var fileSystem = new FakeStorageFileSystem
        {
            RootProbe = new StorageRootProbe(true, true, StorageLocationKind.FixedDrive, false, false, false),
        };
        var root = "C:\\Users\\Test\\Documents";
        var reportPath = WindowsPath.Combine(root, "report.txt");
        var copyPath = WindowsPath.Combine(root, "copy.txt");
        var content = Enumerable.Repeat((byte)7, 1234).ToArray();
        fileSystem.AddFolder(root);
        fileSystem.AddFile(reportPath, 1234, 4096, identity: new FileIdentity(1, 0, 1));
        fileSystem.AddFile(copyPath, 1234, 4096, identity: new FileIdentity(1, 0, 2));
        fileSystem.SetContent(reportPath, content);
        fileSystem.SetContent(copyPath, content.ToArray());
        var scope = new FolderScopeService(fileSystem);
        var analysis = new StorageAnalysisService(fileSystem, clock);
        var discovery = new DuplicateDiscoveryService(
            fileSystem,
            analysis,
            fileSystem,
            new FakeFileHashProvider(),
            clock);
        var revalidation = new DuplicateProposalRevalidationService(
            fileSystem,
            analysis,
            fileSystem,
            clock);
        var picker = new FakeFolderPicker { NextFolder = root };
        var presenter = new FakeFolderPresenter();
        var storage = new StorageViewModel(
            localization,
            actions,
            () => { },
            scope,
            analysis,
            discovery,
            revalidation,
            picker,
            presenter);
        WaitWithDispatcher(storage.PickFolderAsync(), "folder pick");
        WaitWithDispatcher(storage.FindDuplicatesAsync(), "duplicate discovery");
        Assert.True(storage.HasDuplicateResult);
        Assert.False(storage.HasExplorerStatus);
        var reportRow = Assert.Single(storage.DuplicateRows, row => row.FullPath == reportPath);
        var copyRow = Assert.Single(storage.DuplicateRows, row => row.FullPath == copyPath);
        return new Harness(
            storage,
            activity,
            localization,
            presenter,
            picker,
            reportPath,
            copyPath,
            reportRow,
            copyRow);
    }

    private static void RunOnSta(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                test();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "The Explorer handoff test timed out.");
        Assert.Null(failure);
    }

    private static void WaitWithDispatcher(Task task, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            PumpDispatcher();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, $"{description} timed out.");
        task.GetAwaiter().GetResult();
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed record Harness(
        StorageViewModel Storage,
        InMemoryActivityStore Activity,
        LocalizationService Localization,
        FakeFolderPresenter Presenter,
        FakeFolderPicker Picker,
        string ReportPath,
        string CopyPath,
        DuplicateMemberRow ReportRow,
        DuplicateMemberRow CopyRow);
}
