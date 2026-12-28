using LaptopCare.PackageTool;

try
{
    if (args.Length == 0)
    {
        PrintUsage();
        return 2;
    }

    var command = args[0];
    var options = ParseOptions(args.Skip(1).ToArray());

    switch (command)
    {
        case "package":
        {
            var request = new PackageRequest(
                Required(options, "publish-dir"),
                Required(options, "repo-root"),
                Required(options, "output-dir"),
                Required(options, "stage-dir"),
                Required(options, "nuget-packages"),
                Required(options, "assets-file"),
                Required(options, "version"),
                Required(options, "commit"),
                Required(options, "rid"),
                Required(options, "configuration"),
                Required(options, "sdk-version"));
            var result = PortablePackage.Build(request);
            Console.WriteLine($"Package created: {result.ZipPath}");
            Console.WriteLine($"Package checksum file: {result.ZipChecksumPath}");
            Console.WriteLine($"SBOM: {PortablePackage.SbomFileName} (CycloneDX {PortablePackage.SbomSpecVersion})");
            Console.WriteLine($"ZIP SHA-256: {result.ZipSha256}");
            Console.WriteLine($"Payload files: {result.PayloadFileCount}");
            Console.WriteLine($"Total files: {result.TotalFileCount}");
            Console.WriteLine("Fresh extraction verification: passed");
            return 0;
        }
        case "verify-dir":
        {
            var result = PortablePackage.VerifyDirectory(Required(options, "package-dir"));
            Console.WriteLine($"Directory verification: passed ({result.PayloadFileCount} payload files, {result.TotalFileCount} total; SBOM verified)");
            return 0;
        }
        case "verify-zip":
        {
            var result = PortablePackage.VerifyZip(
                Required(options, "zip"),
                Required(options, "checksum-file"));
            Console.WriteLine($"ZIP checksum and fresh extraction verification: passed ({result.PayloadFileCount} payload files, {result.TotalFileCount} total; SBOM verified)");
            return 0;
        }
        case "installer-checksum":
        {
            var result = PortablePackage.WriteInstallerChecksum(
                Required(options, "installer"),
                Required(options, "output-dir"));
            Console.WriteLine($"Installer checksum file created: {result.ChecksumPath}");
            Console.WriteLine($"Installer SHA-256: {result.Sha256}");
            return 0;
        }
        case "verify-installer":
        {
            var sha256 = PortablePackage.VerifyInstaller(
                Required(options, "installer"),
                Required(options, "checksum-file"));
            Console.WriteLine($"Installer checksum verification: passed ({sha256})");
            return 0;
        }
        case "verify-installed":
        {
            var result = PortablePackage.VerifyInstalled(Required(options, "install-dir"));
            Console.WriteLine($"Installed payload verification: passed ({result.PayloadFileCount} package files, {result.TotalFileCount} total; SBOM verified)");
            return 0;
        }
        case "candidate-record":
        {
            var request = new CandidateRecordRequest(
                Required(options, "zip"),
                Required(options, "zip-checksum"),
                Required(options, "installer"),
                Required(options, "installer-checksum"),
                Required(options, "manifest"),
                Required(options, "audit-summary"),
                Required(options, "installer-report"),
                Required(options, "standard-account-report"),
                Required(options, "startup-report"),
                Required(options, "scan-report"),
                Required(options, "portable-trx"),
                Required(options, "windows-trx"),
                Required(options, "manual-checks"),
                Required(options, "commit"),
                Required(options, "version"),
                Required(options, "run-url"),
                Required(options, "run-number"),
                Required(options, "run-attempt"),
                Required(options, "event"),
                Required(options, "ref"),
                Required(options, "runner-os"),
                Required(options, "output"));
            CandidateRecord.Write(request);
            Console.WriteLine($"Candidate record written: {request.OutputPath}");
            return 0;
        }
        default:
            Console.Error.WriteLine($"error: unknown command '{command}'");
            PrintUsage();
            return 2;
    }
}
catch (PackageException exception)
{
    Console.Error.WriteLine($"error: {exception.Message}");
    return 1;
}

static Dictionary<string, string> ParseOptions(string[] arguments)
{
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var index = 0; index < arguments.Length; index += 2)
    {
        if (!arguments[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= arguments.Length)
        {
            throw new PackageException($"Invalid argument: {arguments[index]}");
        }

        var name = arguments[index][2..];
        if (!options.TryAdd(name, arguments[index + 1]))
        {
            throw new PackageException($"Duplicate option: --{name}");
        }
    }

    return options;
}

static string Required(Dictionary<string, string> options, string name)
{
    if (!options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
    {
        throw new PackageException($"Missing required option --{name}.");
    }

    return value;
}

static void PrintUsage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  LaptopCare.PackageTool package --publish-dir <dir> --repo-root <dir> --output-dir <dir> --stage-dir <dir> --nuget-packages <dir> --assets-file <project.assets.json> --version <version> --commit <40-char-sha> --rid win-x64 --configuration Release --sdk-version <version>");
    Console.Error.WriteLine("  LaptopCare.PackageTool verify-dir --package-dir <dir>");
    Console.Error.WriteLine("  LaptopCare.PackageTool verify-zip --zip <zip> --checksum-file <zip.sha256>");
    Console.Error.WriteLine("  LaptopCare.PackageTool installer-checksum --installer <installer.exe> --output-dir <dir>");
    Console.Error.WriteLine("  LaptopCare.PackageTool verify-installer --installer <installer.exe> --checksum-file <installer.exe.sha256>");
    Console.Error.WriteLine("  LaptopCare.PackageTool verify-installed --install-dir <dir>");
    Console.Error.WriteLine("  LaptopCare.PackageTool candidate-record --zip <file> --zip-checksum <file> --installer <file> --installer-checksum <file> --manifest <file> --audit-summary <file> --installer-report <file> --standard-account-report <file> --startup-report <file> --scan-report <file> --portable-trx <file> --windows-trx <file> --manual-checks <file> --commit <value> --version <value> --run-url <value> --run-number <value> --run-attempt <value> --event <value> --ref <value> --runner-os <value> --output <file>");
}
