using System.Globalization;
using System.Security;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Software;
using Microsoft.Win32;

namespace LaptopCare.Windows;

/// <summary>
/// Narrow read-only registry boundary used by <see cref="WindowsInstalledSoftwareReader"/>.
/// Production opens real registry keys without write access; tests use an
/// in-memory fixture so no real registry entries are touched.
/// </summary>
internal interface IInstalledSoftwareRegistry
{
    IInstalledSoftwareRegistryKey? OpenKey(
        InstalledSoftwareScope scope,
        InstalledSoftwareRegistryView view,
        string subKeyPath);
}

internal interface IInstalledSoftwareRegistryKey : IDisposable
{
    string[] GetSubKeyNames();

    IInstalledSoftwareRegistryKey? OpenSubKey(string name);

    object? GetValue(string name);
}

/// <summary>
/// Read-only Windows installed-software inventory. It reads the standard uninstall
/// registry keys for all users and the current user in both 64-bit and 32-bit
/// views, without registry writes, uninstall execution or elevation. Missing
/// metadata is left for the application service to label as unknown; access and
/// read failures are isolated per source or entry.
/// </summary>
public sealed class WindowsInstalledSoftwareReader : IInstalledSoftwareReader
{
    internal const string UninstallSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly (InstalledSoftwareScope Scope, InstalledSoftwareRegistryView View)[] Sources =
    [
        (InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry64),
        (InstalledSoftwareScope.AllUsers, InstalledSoftwareRegistryView.Registry32),
        (InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry64),
        (InstalledSoftwareScope.CurrentUser, InstalledSoftwareRegistryView.Registry32),
    ];

    private readonly IInstalledSoftwareRegistry _registry;

    public WindowsInstalledSoftwareReader()
        : this(new WindowsInstalledSoftwareRegistry())
    {
    }

    internal WindowsInstalledSoftwareReader(IInstalledSoftwareRegistry registry)
    {
        _registry = registry;
    }

    public InstalledSoftwareReadResult Read(CancellationToken cancellationToken)
    {
        var records = new List<InstalledSoftwareRecord>();
        var issues = new List<InstalledSoftwareIssue>();

        foreach (var (scope, view) in Sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IInstalledSoftwareRegistryKey? root;
            try
            {
                root = _registry.OpenKey(scope, view, UninstallSubKeyPath);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                issues.Add(new InstalledSoftwareIssue(
                    scope,
                    view,
                    null,
                    IsAccessDenied(ex) ? InstalledSoftwareSkipReason.AccessDenied : InstalledSoftwareSkipReason.ReadFailed));
                continue;
            }

            if (root is null)
            {
                // A missing uninstall key is normal (for example no 32-bit entries).
                continue;
            }

            using (root)
            {
                string[] keyNames;
                try
                {
                    keyNames = root.GetSubKeyNames();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    issues.Add(new InstalledSoftwareIssue(
                        scope,
                        view,
                        null,
                        IsAccessDenied(ex) ? InstalledSoftwareSkipReason.AccessDenied : InstalledSoftwareSkipReason.ReadFailed));
                    continue;
                }

                foreach (var keyName in keyNames)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IInstalledSoftwareRegistryKey? entryKey;
                    try
                    {
                        entryKey = root.OpenSubKey(keyName);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        issues.Add(new InstalledSoftwareIssue(scope, view, keyName, ClassifyReadFailure(ex)));
                        continue;
                    }

                    if (entryKey is null)
                    {
                        continue;
                    }

                    using (entryKey)
                    {
                        try
                        {
                            records.Add(ReadRecord(scope, view, keyName, entryKey));
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            issues.Add(new InstalledSoftwareIssue(scope, view, keyName, ClassifyReadFailure(ex)));
                        }
                    }
                }
            }
        }

        return new InstalledSoftwareReadResult(records, issues);
    }

    private static InstalledSoftwareRecord ReadRecord(
        InstalledSoftwareScope scope,
        InstalledSoftwareRegistryView view,
        string keyName,
        IInstalledSoftwareRegistryKey key) =>
        new(
            scope,
            view,
            keyName,
            ReadString(key, "DisplayName"),
            ReadString(key, "DisplayVersion"),
            ReadString(key, "Publisher"),
            ReadString(key, "InstallDate"),
            ReadEstimatedSizeKb(key),
            ReadBoolean(key, "SystemComponent"),
            ReadString(key, "ParentKeyName"),
            ReadString(key, "ReleaseType"));

    private static string? ReadString(IInstalledSoftwareRegistryKey key, string name) =>
        key.GetValue(name) as string;

    private static bool ReadBoolean(IInstalledSoftwareRegistryKey key, string name)
    {
        var value = key.GetValue(name);
        return value switch
        {
            int number => number != 0,
            long number => number != 0,
            string text when int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number != 0,
            _ => false,
        };
    }

    private static long? ReadEstimatedSizeKb(IInstalledSoftwareRegistryKey key)
    {
        var value = key.GetValue("EstimatedSize");
        return value switch
        {
            int number when number > 0 => number,
            long number when number > 0 => number,
            string text when long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number > 0 => number,
            _ => null,
        };
    }

    private static bool IsAccessDenied(Exception exception) =>
        exception is UnauthorizedAccessException or SecurityException;

    private static InstalledSoftwareSkipReason ClassifyReadFailure(Exception exception) =>
        IsAccessDenied(exception) ? InstalledSoftwareSkipReason.AccessDenied : InstalledSoftwareSkipReason.ReadFailed;
}

/// <summary>
/// Production registry adapter. Keys are always opened read-only; this type has no
/// write or delete operations.
/// </summary>
internal sealed class WindowsInstalledSoftwareRegistry : IInstalledSoftwareRegistry
{
    public IInstalledSoftwareRegistryKey? OpenKey(
        InstalledSoftwareScope scope,
        InstalledSoftwareRegistryView view,
        string subKeyPath)
    {
        var hive = scope == InstalledSoftwareScope.CurrentUser
            ? RegistryHive.CurrentUser
            : RegistryHive.LocalMachine;
        var registryView = view == InstalledSoftwareRegistryView.Registry64
            ? RegistryView.Registry64
            : RegistryView.Registry32;

        using var baseKey = RegistryKey.OpenBaseKey(hive, registryView);
        var key = baseKey.OpenSubKey(subKeyPath, writable: false);
        return key is null ? null : new WindowsInstalledSoftwareRegistryKey(key);
    }

    private sealed class WindowsInstalledSoftwareRegistryKey : IInstalledSoftwareRegistryKey
    {
        private readonly RegistryKey _key;

        public WindowsInstalledSoftwareRegistryKey(RegistryKey key)
        {
            _key = key;
        }

        public string[] GetSubKeyNames() => _key.GetSubKeyNames();

        public IInstalledSoftwareRegistryKey? OpenSubKey(string name)
        {
            var key = _key.OpenSubKey(name, writable: false);
            return key is null ? null : new WindowsInstalledSoftwareRegistryKey(key);
        }

        public object? GetValue(string name) =>
            _key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

        public void Dispose() => _key.Dispose();
    }
}
