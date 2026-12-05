namespace Dysk.Tests.Support;

/// <summary>
/// Test cleanup. Antivirus or the indexer can hold a just-written file for a moment, so Directory.Delete
/// fails intermittently. Retry briefly; if it still fails, leave the folder in %TEMP% rather than fail the test.
/// </summary>
internal static class TempDir
{
    public static void Delete(string dir, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(2));
        while (true)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= until) return;
                Thread.Sleep(50);
            }
        }
    }
}
