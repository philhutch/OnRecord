using OnRecord.LocalAi;

var baseDir = AppContext.BaseDirectory;
// Walk up to the project directory when executed via `dotnet run`.
var projectDir = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(projectDir, "cases.psv")))
{
    projectDir = Path.GetFullPath(Path.Combine(baseDir, "../../.."));
}

if (args.Length >= 2 && args[0] == "resource")
{
    await BenchmarkSuite.RunResourceBenchAsync(projectDir, args[1]);
    return 0;
}

await BenchmarkSuite.RunAllAsync(projectDir);
return 0;
