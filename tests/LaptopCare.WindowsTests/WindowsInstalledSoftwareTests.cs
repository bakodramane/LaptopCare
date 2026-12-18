using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Core.Software;
using LaptopCare.Windows;
using Xunit;

namespace LaptopCare.WindowsTests;

/// <summary>
/// Windows installed-software adapter tests. They use an in-memory disposable
/// registry fixture only and never read, create or modify real registry keys,
/// installed applications or personal entries.
/// </summary>
public sealed class WindowsInstalledSoftwareTests
{
    [Fact]
    public void Reader_ReadsAllSupportedSourcesAndRegistryValues()
    {
        var fixture = new FakeRegistry();
        var machine64 = fixture.AddRoot(InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry64);
        machine64.AddChild("App64", key =>
        {
            key.Values["DisplayName"] = "All Users 64";
            key.Values["DisplayVersion"] = "1.2.3";
            key.Values["Publisher"] = "Contoso";
            key.Values["InstallDate"] = "20250131";
            key.Values["EstimatedSize"] = 4096;
            key.Values["SystemComponent"] = 0;
        });
        var machine32 = fixture.AddRoot(InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry32);
        machine32.AddChild("App32", key =>
        {
            key.Values["DisplayName"] = "All Users 32";
            key.Values["SystemComponent"] = "1";
        });
        var user64 = fixture.AddRoot(InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry64);
        user64.AddChild("AppUser64", key =>
        {
            key.Values["DisplayName"] = "Current User 64";
            key.Values["InstallDate"] = "not-a-date";
            key.Values["EstimatedSize"] = "512";
            key.Values["ReleaseType"] = "Application";
        });
        var user32 = fixture.AddRoot(InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry32);
        user32.AddChild("AppUser32", key =>
        {
            key.Values["DisplayName"] = 123;
            key.Values["EstimatedSize"] = -5;
            key.Values["SystemComponent"] = "yes";
        });

        var reader = new WindowsInstalledSoftwareReader(fixture);

        var result = reader.Read(CancellationToken.None);

        Assert.Equal(
            [
                (InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry64),
                (InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry32),
                (InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry64),
                (InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry32),
            ],
            fixture.OpenCalls.Select(call => (call.Scope, call.View)).ToArray());
        Assert.All(fixture.OpenCalls, call => Assert.Equal(WindowsInstalledSoftwareReader.UninstallSubKeyPath, call.Path));
        Assert.Empty(result.Issues);
        Assert.Equal(4, result.Records.Count);

        var app64 = Assert.Single(result.Records, record => record.KeyName == "App64");
        Assert.Equal(InstalledSoftwareScope.AllUsers, app64.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry64, app64.View);
        Assert.Equal("All Users 64", app64.DisplayName);
        Assert.Equal("1.2.3", app64.DisplayVersion);
        Assert.Equal("Contoso", app64.Publisher);
        Assert.Equal("20250131", app64.InstallDate);
        Assert.Equal(4096, app64.EstimatedSizeKb);
        Assert.False(app64.IsSystemComponent);

        var app32 = Assert.Single(result.Records, record => record.KeyName == "App32");
        Assert.Equal(InstalledSoftwareScope.AllUsers, app32.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry32, app32.View);
        Assert.True(app32.IsSystemComponent);

        var userApp = Assert.Single(result.Records, record => record.KeyName == "AppUser64");
        Assert.Equal(InstalledSoftwareScope.CurrentUser, userApp.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry64, userApp.View);
        Assert.Equal("not-a-date", userApp.InstallDate);
        Assert.Equal(512, userApp.EstimatedSizeKb);
        Assert.Equal("Application", userApp.ReleaseType);

        var user32App = Assert.Single(result.Records, record => record.KeyName == "AppUser32");
        Assert.Equal(InstalledSoftwareScope.CurrentUser, user32App.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry32, user32App.View);
        Assert.Null(user32App.DisplayName);
        Assert.Null(user32App.EstimatedSizeKb);
        Assert.False(user32App.IsSystemComponent);

        Assert.All(fixture.AllKeys, key => Assert.True(key.IsDisposed));
    }

    [Fact]
    public async Task Reader_IsolatesAccessAndReadFailuresAndReturnsPartialInventory()
    {
        var fixture = new FakeRegistry();
        fixture.OpenExceptions[(InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry64)] =
            new UnauthorizedAccessException("denied source");
        var machine32 = fixture.AddRoot(InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry32);
        machine32.GetSubKeyNamesException = new IOException("unreadable source");
        var user64 = fixture.AddRoot(InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry64);
        user64.AddChild("GoodApp", key => key.Values["DisplayName"] = "Good App");
        user64.AddChild("DeniedEntry", key =>
        {
            key.Values["DisplayName"] = "Denied Entry";
            key.GetValueException = new UnauthorizedAccessException("denied value");
        });
        user64.AddChild("BrokenEntry", key =>
        {
            key.Values["DisplayName"] = "Broken Entry";
            key.GetValueException = new IOException("broken value");
        });
        user64.ExtraSubKeyNames.Add("VanishedEntry");
        // Current-user 32-bit key is intentionally absent: missing keys are normal.

        var reader = new WindowsInstalledSoftwareReader(fixture);
        var service = new InstalledSoftwareService(reader, new SystemClock());

        var result = await service.GetInventoryAsync(CancellationToken.None);

        Assert.Equal(InstalledSoftwareOutcome.Partial, result.Outcome);
        var app = Assert.Single(result.Applications);
        Assert.Equal("Good App", app.Name);
        Assert.Equal(InstalledSoftwareScope.CurrentUser, app.Scope);
        Assert.Equal(InstalledSoftwareRegistryView.Registry64, app.View);
        Assert.Equal(4, result.SkippedTotalCount);
        Assert.Equal(2, result.SkippedCounts[InstalledSoftwareSkipReason.AccessDenied]);
        Assert.Equal(2, result.SkippedCounts[InstalledSoftwareSkipReason.ReadFailed]);
        Assert.Contains(result.SkippedItems, item => item.KeyName is null && item.Scope == InstalledSoftwareScope.AllUsers && item.Reason == InstalledSoftwareSkipReason.AccessDenied);
        Assert.Contains(result.SkippedItems, item => item.KeyName is null && item.Scope == InstalledSoftwareScope.AllUsers && item.View == InstalledSoftwareRegistryView.Registry32 && item.Reason == InstalledSoftwareSkipReason.ReadFailed);
        Assert.Contains(result.SkippedItems, item => item.KeyName == "DeniedEntry" && item.Reason == InstalledSoftwareSkipReason.AccessDenied);
        Assert.Contains(result.SkippedItems, item => item.KeyName == "BrokenEntry" && item.Reason == InstalledSoftwareSkipReason.ReadFailed);
        Assert.DoesNotContain(result.SkippedItems, item => item.KeyName == "VanishedEntry");
        Assert.All(fixture.AllKeys, key => Assert.True(key.IsDisposed));
    }

    [Fact]
    public async Task Reader_CancellationStopsEnumerationAndReturnsCancelled()
    {
        var fixture = new FakeRegistry();
        var user64 = fixture.AddRoot(InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry64);
        using var cts = new CancellationTokenSource();
        user64.AddChild("First", key =>
        {
            key.Values["DisplayName"] = "First App";
            key.OnGetValue = _ => cts.Cancel();
        });
        user64.AddChild("Second", key => key.Values["DisplayName"] = "Second App");
        var reader = new WindowsInstalledSoftwareReader(fixture);
        var service = new InstalledSoftwareService(reader, new SystemClock());

        var result = await service.GetInventoryAsync(cts.Token);

        Assert.Equal(InstalledSoftwareOutcome.Cancelled, result.Outcome);
        Assert.Empty(result.Applications);
        Assert.False(service.IsLoading);
        Assert.True(user64.IsDisposed);
        var first = Assert.Single(user64.Children, key => key.Name == "First");
        var second = Assert.Single(user64.Children, key => key.Name == "Second");
        Assert.Equal(1, first.OpenCount);
        Assert.True(first.IsDisposed);
        Assert.Equal(0, second.OpenCount);
        Assert.False(second.IsDisposed);
    }

    [Fact]
    public void Reader_PreCancelledTokenDoesNotOpenRegistryKeys()
    {
        var fixture = new FakeRegistry();
        var reader = new WindowsInstalledSoftwareReader(fixture);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => reader.Read(cts.Token));
        Assert.Empty(fixture.OpenCalls);
    }

    private sealed class FakeRegistry : IInstalledSoftwareRegistry
    {
        private readonly Dictionary<(InstalledSoftwareScope Scope, InstalledSoftwareRegistryView View), FakeRegistryKey> _roots = [];

        public List<(InstalledSoftwareScope Scope, InstalledSoftwareRegistryView View, string Path)> OpenCalls { get; } = [];

        public Dictionary<(InstalledSoftwareScope Scope, InstalledSoftwareRegistryView View), Exception> OpenExceptions { get; } = [];

        public IEnumerable<FakeRegistryKey> AllKeys => _roots.Values.SelectMany(root => new[] { root }.Concat(root.AllDescendants));

        public FakeRegistryKey AddRoot(InstalledSoftwareScope scope, InstalledSoftwareRegistryView view)
        {
            var root = new FakeRegistryKey("root");
            _roots[(scope, view)] = root;
            return root;
        }

        public IInstalledSoftwareRegistryKey? OpenKey(
            InstalledSoftwareScope scope,
            InstalledSoftwareRegistryView view,
            string subKeyPath)
        {
            OpenCalls.Add((scope, view, subKeyPath));
            if (OpenExceptions.TryGetValue((scope, view), out var exception))
            {
                throw exception;
            }

            return _roots.GetValueOrDefault((scope, view));
        }
    }

    private sealed class FakeRegistryKey : IInstalledSoftwareRegistryKey
    {
        private readonly Dictionary<string, FakeRegistryKey> _children = new(StringComparer.OrdinalIgnoreCase);

        public FakeRegistryKey(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public Dictionary<string, object?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> ExtraSubKeyNames { get; } = [];

        public Exception? GetSubKeyNamesException { get; set; }

        public Exception? GetValueException { get; set; }

        public Action<string>? OnGetValue { get; set; }

        public bool IsDisposed { get; private set; }

        public int OpenCount { get; private set; }

        public IEnumerable<FakeRegistryKey> Children => _children.Values;

        public IEnumerable<FakeRegistryKey> AllDescendants => _children.Values.SelectMany(child => new[] { child }.Concat(child.AllDescendants));

        public void AddChild(string name, Action<FakeRegistryKey>? configure = null)
        {
            var child = new FakeRegistryKey(name);
            configure?.Invoke(child);
            _children[name] = child;
        }

        public string[] GetSubKeyNames()
        {
            if (GetSubKeyNamesException is not null)
            {
                throw GetSubKeyNamesException;
            }

            return _children.Keys.Concat(ExtraSubKeyNames).ToArray();
        }

        public IInstalledSoftwareRegistryKey? OpenSubKey(string name)
        {
            if (!_children.TryGetValue(name, out var child))
            {
                return null;
            }

            child.OpenCount++;
            return child;
        }

        public object? GetValue(string name)
        {
            OnGetValue?.Invoke(name);
            if (GetValueException is not null)
            {
                throw GetValueException;
            }

            return Values.GetValueOrDefault(name);
        }

        public void Dispose() => IsDisposed = true;
    }
}
