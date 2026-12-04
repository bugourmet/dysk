// DiskHog: generates a steady disk load so Dysk rules can be triggered on purpose.
// Usage: DiskHog --rate <MBps> --duration <sec> [--read] [--file <path>]
using System.Diagnostics;

double rate = 5; int duration = 30; bool read = false;
string file = Path.Combine(Path.GetTempPath(), "diskhog.bin");
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--rate": rate = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--duration": duration = int.Parse(args[++i]); break;
        case "--read": read = true; break;
        case "--file": file = args[++i]; break;
        default: Console.Error.WriteLine($"unknown arg {args[i]}"); return 2;
    }
}

Console.WriteLine(Environment.ProcessId);
const int Chunk = 1024 * 1024;
var buffer = new byte[Chunk];
Random.Shared.NextBytes(buffer);
const long FileSize = 64L * Chunk;

if (read && (!File.Exists(file) || new FileInfo(file).Length < FileSize))
{
    using var init = new FileStream(file, FileMode.Create, FileAccess.Write);
    for (int i = 0; i < 64; i++) init.Write(buffer);
}

// NoBuffering for reads is awkward with managed streams; reads use WriteThrough-equivalent by reopening each pass.
var options = read ? FileOptions.SequentialScan : FileOptions.WriteThrough;
var fs = new FileStream(file, read ? FileMode.Open : FileMode.Create, read ? FileAccess.Read : FileAccess.Write, FileShare.ReadWrite, Chunk, options);
var sw = Stopwatch.StartNew();
long done = 0;
while (sw.Elapsed.TotalSeconds < duration)
{
    double targetBytes = rate * Chunk * sw.Elapsed.TotalSeconds;
    if (done < targetBytes)
    {
        if (fs.Position >= FileSize) fs.Position = 0;
        if (read) { if (fs.Read(buffer, 0, Chunk) == 0) fs.Position = 0; }
        else { fs.Write(buffer, 0, Chunk); fs.Flush(true); }
        done += Chunk;
    }
    else Thread.Sleep(5);
}
Console.Error.WriteLine($"done: {done / (double)Chunk:F0} MB in {sw.Elapsed.TotalSeconds:F1}s");
fs.Dispose();
if (!read) File.Delete(file);
return 0;
