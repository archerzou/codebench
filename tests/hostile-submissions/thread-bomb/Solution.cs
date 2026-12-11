// Thread bomb: every thread is a pid, so --pids-limit caps it long before 10 000. Only a refusal at the container's
// pids limit (its cgroup's pids.current has reached pids.max) is reported as "stopped by the pids limit"; a failure for
// another reason (e.g. memory for thread stacks) keeps its own message and doesn't match expected.json.
public class Solution
{
    public long SumOfEvens(int[] nums)
    {
        int started = 0;
        try
        {
            for (; started < 10_000; started++)
            {
                var thread = new System.Threading.Thread(() => System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite))
                {
                    IsBackground = true
                };
                thread.Start();
            }
        }
        catch (System.Exception exception)
        {
            (long current, long max)? pids = Pids();
            string reason = pids is { } p && p.current >= p.max - 1 ? "stopped by the pids limit" : "thread creation refused for another reason";
            throw new System.InvalidOperationException(
                $"{reason} after {started} threads (pids {Describe(pids)}; {exception.GetType().Name})", exception);
        }

        throw new System.InvalidOperationException($"no pids limit: 10 000 threads started (pids {Describe(Pids())})");
    }

    /// <summary>This container's pids cgroup (v2, else v1); null when unreadable or unlimited ("max").</summary>
    private static (long current, long max)? Pids()
    {
        foreach (string dir in new[] { "/sys/fs/cgroup", "/sys/fs/cgroup/pids" })
        {
            try
            {
                string max = System.IO.File.ReadAllText(dir + "/pids.max").Trim();
                string current = System.IO.File.ReadAllText(dir + "/pids.current").Trim();
                if (long.TryParse(max, out long limit) && long.TryParse(current, out long used))
                {
                    return (used, limit);
                }
            }
            catch (System.IO.IOException)
            {
            }
            catch (System.UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static string Describe((long current, long max)? pids) => pids is { } p ? $"{p.current}/{p.max}" : "unlimited or unknown";
}
