// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;
using System.Text.Json;
using Files.Platform.Abstractions.FileOperations;
using Files.Platform.Posix.FileOperations;

// Service-level copy benchmark: copies one source path a number of times with
// PosixFileOperationsService.CopyAsync (what the app's copy/paste calls) and prints one JSON
// record per run on stdout. The first copy is an unmeasured warmup (JIT and page cache); fixture
// seeding, run bookkeeping and reporting live in scripts/linux/benchmark-copy.py
// (docs/linux-port/investigations/copy-benchmarks.md).

if (args.Length % 2 != 0)
{
	Console.Error.WriteLine("Expected --flag value pairs: --source --destination-root --runs");
	return 2;
}

string? source = null;
string? destinationRoot = null;
var runs = 3;

for (var i = 0; i < args.Length; i += 2)
{
	switch (args[i])
	{
		case "--source": source = args[i + 1]; break;
		case "--destination-root": destinationRoot = args[i + 1]; break;
		case "--runs": runs = int.Parse(args[i + 1]); break;
		default:
			Console.Error.WriteLine($"Unknown argument '{args[i]}'.");
			return 2;
	}
}

if (source is null || destinationRoot is null)
{
	Console.Error.WriteLine("--source and --destination-root are required.");
	return 2;
}

var service = new PosixFileOperationsService();

// Warmup: not reported; it settles JIT and the page cache so the measured runs are comparable.
if (!await TryCopy(source, destinationRoot, 0, service))
	return 1;

for (var run = 1; run <= runs; run++)
{
	if (!await TryCopy(source, destinationRoot, run, service))
		return 1;
}

return 0;

static async Task<bool> TryCopy(string source, string destinationRoot, int run, PosixFileOperationsService service)
{
	var destination = Path.Combine(destinationRoot, run == 0 ? "warmup" : $"dest-{run:00}");
	if (Directory.Exists(destination))
		Directory.Delete(destination, true);
	Directory.CreateDirectory(destination);

	var stopwatch = Stopwatch.StartNew();
	var results = await service.CopyAsync([source], destination, new FileOperationOptions());
	stopwatch.Stop();

	if (results.Count == 0 || !results.All(result => result.Succeeded))
	{
		Console.Error.WriteLine($"copy failed: {string.Join(", ", results.Select(result => result.Status.ToString()))}");
		return false;
	}

	if (run > 0)
	{
		Console.WriteLine(JsonSerializer.Serialize(new
		{
			run,
			seconds = Math.Round(stopwatch.Elapsed.TotalSeconds, 3),
			status = results[0].Status.ToString(),
		}));
		Console.Out.Flush();
	}

	Directory.Delete(destination, true);
	return true;
}
