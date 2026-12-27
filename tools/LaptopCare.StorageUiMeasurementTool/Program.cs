using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using LaptopCare.Desktop;
using LaptopCare.MeasurementTool;

namespace LaptopCare.StorageUiMeasurementTool;

internal sealed record Options(int Rows, int Runs, int Edits, int IntervalMs, string? Output, string Label);

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (!TryParse(args, out var options))
        {
            Console.Error.WriteLine("Usage: [--rows N] [--runs R] [--edits E (min 30)] [--interval-ms M] [--output file.json] [--label text]");
            return 2;
        }

        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

        // Only the application resources are wanted. Abort what the App constructor queues,
        // so that App.OnStartup (real settings, mutex and main window) never runs.
        var queued = new List<DispatcherOperation>();
        DispatcherHookEventHandler capture = (_, e) => queued.Add(e.Operation);
        dispatcher.Hooks.OperationPosted += capture;
        var app = new App();
        dispatcher.Hooks.OperationPosted -= capture;
        foreach (var operation in queued)
        {
            operation.Abort();
        }

        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var exitCode = 1;
        dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                var runs = await new Harness(options).RunAsync();
                Report(options, runs);
                exitCode = 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"STORAGE_UI_MEASUREMENT_ERROR: {exception.Message}");
                Console.Error.WriteLine(exception);
            }
            finally
            {
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            }
        }));
        Dispatcher.Run();
        return exitCode;
    }

    private static bool TryParse(string[] args, out Options options)
    {
        options = new Options(50_000, 5, 40, 50, null, string.Empty);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length)
            {
                return false;
            }

            var value = args[i + 1];
            var isNumber = int.TryParse(value, CultureInfo.InvariantCulture, out var number) && number > 0;
            switch (args[i])
            {
                case "--rows" when isNumber && number >= 50: options = options with { Rows = number }; break;
                case "--runs" when isNumber: options = options with { Runs = number }; break;
                case "--edits" when isNumber && number >= 30: options = options with { Edits = number }; break;
                case "--interval-ms" when isNumber: options = options with { IntervalMs = number }; break;
                case "--output": options = options with { Output = value }; break;
                case "--label": options = options with { Label = value }; break;
                default: return false;
            }
        }

        return true;
    }

    private static string? WineVersion()
    {
        if (NativeLibrary.TryLoad("ntdll.dll", out var library) &&
            NativeLibrary.TryGetExport(library, "wine_get_version", out var export))
        {
            return Marshal.PtrToStringAnsi(Marshal.GetDelegateForFunctionPointer<WineGetVersion>(export)());
        }

        return null;
    }

    private static double Percentile(IEnumerable<double> values, double fraction)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(fraction * sorted.Length) - 1)];
    }

    private static object Delays(IReadOnlyList<double> values) =>
        new { P50 = Percentile(values, 0.5), P95 = Percentile(values, 0.95), Max = Percentile(values, 1) };

    private static void Report(Options options, List<List<ScenarioResult>> runs)
    {
        var wine = WineVersion();
        var peak = Process.GetCurrentProcess().PeakWorkingSet64;
        var host = wine is null ? "Windows (Wine not detected)" : $"WINE {wine} - NOT Windows numbers";
        Console.WriteLine();
        Console.WriteLine($"Storage UI measurement {options.Label}: rows={options.Rows} runs={options.Runs} edits={options.Edits} interval={options.IntervalMs}ms");
        Console.WriteLine($"Host: {host}; {Environment.OSVersion}; CPUs={Environment.ProcessorCount}; .NET {Environment.Version}; peak working set {peak / 1048576} MiB");
        Console.WriteLine($"{"scenario (ms to settled)",-26}{"first",9}{"min",9}{"median",9}{"max",9}{"sd",8}{"probeMax",10}{"probeP95",10}{"notif",9}{"realised",9}{"rows",8}");

        var scenarios = new List<object>();
        for (var index = 0; index < runs[0].Count; index++)
        {
            var samples = runs.Select(run => run[index]).ToArray();
            var time = MeasurementSummary.Summarize(samples.Select(s => s.Milliseconds))!;
            var probeP95 = Percentile(samples.Select(s => s.ProbeP95), 0.5);
            var first = samples[0];
            Console.WriteLine($"{first.Name,-26}{first.Milliseconds,9:F0}{time.Min,9:F0}{time.Median,9:F0}{time.Max,9:F0}{time.StandardDeviation,8:F0}{samples.Max(s => s.ProbeMax),10:F0}{probeP95,10:F0}{first.Notifications,9}{first.RealisedRows,9}{first.FinalRows,8}");
            var pooled = samples.SelectMany(s => s.InputDelays).ToArray();
            var pooledStart = samples.SelectMany(s => s.StartDelays).ToArray();
            if (pooled.Length > 0)
            {
                Console.WriteLine($"  input delay, applied: p50={Percentile(pooled, 0.5):F0} p95={Percentile(pooled, 0.95):F0} max={Percentile(pooled, 1):F0}; handler start: p50={Percentile(pooledStart, 0.5):F0} p95={Percentile(pooledStart, 0.95):F0}; per-run p95: {string.Join(", ", samples.Select(s => Percentile(s.InputDelays, 0.95).ToString("F0", CultureInfo.InvariantCulture)))}");
            }

            scenarios.Add(new
            {
                first.Name,
                Milliseconds = time,
                PooledInputDelay = pooled.Length == 0 ? null : Delays(pooled),
                PooledHandlerStartDelay = pooled.Length == 0 ? null : Delays(pooledStart),
                Runs = samples,
            });
        }

        if (options.Output is { } output)
        {
            var report = new
            {
                options.Label,
                options.Rows,
                RunCount = options.Runs,
                options.Edits,
                options.IntervalMs,
                WineDetected = wine is not null,
                WineVersion = wine,
                Os = Environment.OSVersion.ToString(),
                Environment.ProcessorCount,
                Runtime = Environment.Version.ToString(),
                PeakWorkingSet64 = peak,
                Scenarios = scenarios,
            };
            File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr WineGetVersion();
}
