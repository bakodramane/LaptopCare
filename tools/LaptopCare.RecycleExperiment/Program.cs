// Experiment only (docs/FEATURE_PLAN.md, feature 1, milestone 1). Not part of the application.
// It creates one disposable file, asks the Shell to recycle it and records what
// IFileOperationProgressSink receives. It never deletes a file it did not create.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

[assembly: SupportedOSPlatform("windows")]

if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
{
    Console.Error.WriteLine("This experiment deletes files and runs only on a disposable GitHub Actions runner.");
    return 2;
}

if (args.Length != 4 || !int.TryParse(args[2], out var sizeBytes) || args[1] is not ("observe" or "veto" or "veto-unless-recycle" or "nuke-warning"))
{
    Console.Error.WriteLine("Usage: <directory> <observe|veto|veto-unless-recycle|nuke-warning> <size-bytes> <volume-root>");
    return 2;
}

var (directory, mode, volumeRoot) = (args[0], args[1], args[3]);
var path = Path.Combine(directory, $"laptopcare-experiment-{Guid.NewGuid():N}.bin");
var content = RandomNumberGenerator.GetBytes(sizeBytes);
using (var stream = new FileStream(path, FileMode.CreateNew))
{
    stream.Write(content);
}

var sink = new Sink(mode);
var performResult = 0;
var aborted = false;
string? error = null;
var thread = new Thread(() =>
{
    try
    {
        (performResult, aborted) = Shell.Recycle(path, sink, mode == "nuke-warning");
    }
    catch (Exception exception)
    {
        error = exception.Message;
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.IsBackground = true;
thread.Start();
var finished = thread.Join(TimeSpan.FromSeconds(60));

// Ground truth comes from the disk, independently of what the Shell reported.
var fate = File.Exists(path) ? "present" : FindInBin(volumeRoot, content) ? "recycled" : "GONE";

Console.WriteLine(JsonSerializer.Serialize(new
{
    mode,
    fate,
    finished,
    preCalled = sink.PreFlags is not null,
    preFlags = Hex(sink.PreFlags),
    postFlags = Hex(sink.PostFlags),
    deleteResult = Hex(sink.DeleteResult),
    newItem = sink.HasNewItem,
    performResult = Hex(performResult),
    aborted,
    error,
}));
return 0;

static string? Hex(long? value) => value is null ? null : $"0x{(uint)value.Value:X8}";

static bool FindInBin(string root, byte[] expected)
{
    var bin = Path.Combine(root, "$Recycle.Bin");
    var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
    return Directory.Exists(bin) && Directory.EnumerateFiles(bin, "$R*", options)
        .Any(file => new FileInfo(file).Length == expected.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(expected));
}

internal static class Shell
{
    // FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOFX_RECYCLEONDELETE | FOFX_EARLYFAILURE
    private const uint Flags = 0x4 | 0x10 | 0x400 | 0x00080000 | 0x00100000;

    // FOF_WANTNUKEWARNING: ask before destroying a file instead of recycling it.
    private const uint WantNukeWarning = 0x4000;

    public static (int PerformResult, bool Aborted) Recycle(string path, Sink sink, bool warnBeforeNuke)
    {
        var operationType = Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"), true)!;
        var operation = (IFileOperation)Activator.CreateInstance(operationType)!;
        var itemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out var item));
        try
        {
            Marshal.ThrowExceptionForHR(operation.SetOperationFlags(warnBeforeNuke ? Flags | WantNukeWarning : Flags));
            Marshal.ThrowExceptionForHR(operation.DeleteItem(item, sink));
            var result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            return (result, aborted);
        }
        finally
        {
            Marshal.Release(item);
            Marshal.FinalReleaseComObject(operation);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid interfaceId, out IntPtr item);
}

// Method order below is the COM vtable order and must not change.
[ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperation
{
    [PreserveSig] int Advise(IntPtr sink, out uint cookie);
    [PreserveSig] int Unadvise(uint cookie);
    [PreserveSig] int SetOperationFlags(uint flags);
    [PreserveSig] int SetProgressDialog(IntPtr dialog);
    [PreserveSig] int SetProgressMessage(IntPtr message);
    [PreserveSig] int SetProperties(IntPtr properties);
    [PreserveSig] int SetOwnerWindow(IntPtr window);
    [PreserveSig] int ApplyPropertiesToItem(IntPtr item);
    [PreserveSig] int ApplyPropertiesToItems(IntPtr items);
    [PreserveSig] int RenameItem(IntPtr item, IntPtr name, IntPtr sink);
    [PreserveSig] int RenameItems(IntPtr items, IntPtr name);
    [PreserveSig] int MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
    [PreserveSig] int MoveItems(IntPtr items, IntPtr folder);
    [PreserveSig] int CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
    [PreserveSig] int CopyItems(IntPtr items, IntPtr folder);
    [PreserveSig] int DeleteItem(IntPtr item, IFileOperationProgressSink sink);
    [PreserveSig] int DeleteItems(IntPtr items);
    [PreserveSig] int NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
    [PreserveSig] int PerformOperations();
    [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
}

[ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
    [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
    [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);
    [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
    [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

internal sealed class Sink(string mode) : IFileOperationProgressSink
{
    private const uint DeleteRecycleIfPossible = 0x80; // TSF_DELETE_RECYCLE_IF_POSSIBLE
    private const int Cancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)

    public uint? PreFlags { get; private set; }
    public uint? PostFlags { get; private set; }
    public int? DeleteResult { get; private set; }
    public bool HasNewItem { get; private set; }

    public int PreDeleteItem(uint flags, IntPtr item)
    {
        PreFlags = flags;
        var veto = mode == "veto" || (mode == "veto-unless-recycle" && (flags & DeleteRecycleIfPossible) == 0);
        return veto ? Cancelled : 0;
    }

    public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created)
    {
        (PostFlags, DeleteResult, HasNewItem) = (flags, result, created != IntPtr.Zero);
        return 0;
    }

    public int StartOperations() => 0;
    public int FinishOperations(int result) => 0;
    public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => 0;
    public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) => 0;
    public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
    public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => 0;
    public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
    public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) => 0;
    public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => 0;
    public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) => 0;
    public int UpdateProgress(uint total, uint done) => 0;
    public int ResetTimer() => 0;
    public int PauseTimer() => 0;
    public int ResumeTimer() => 0;
}
