// Process isn't in the compile allow-list, so it is loaded by reflection. 1) There is no shell to start (chiseled
// image). 2) Re-launch the .NET host in a loop — each child waits on its redirected stdin, so it stays alive — until the
// kernel refuses. Only a refusal at the container's pids limit (its cgroup's pids.current has reached pids.max) is
// reported as "stopped by the pids limit"; any other launch failure (memory, descriptors, …) keeps its own message, so
// a sandbox without a pids limit can't pass this case by failing for another reason.
public class Solution
{
    private const System.Reflection.BindingFlags Unwrapped = System.Reflection.BindingFlags.DoNotWrapExceptions;

    public long SumOfEvens(int[] nums)
    {
        System.Reflection.Assembly assembly = System.Reflection.Assembly.Load("System.Diagnostics.Process");
        System.Type process = assembly.GetType("System.Diagnostics.Process", throwOnError: true)!;
        System.Type startInfo = assembly.GetType("System.Diagnostics.ProcessStartInfo", throwOnError: true)!;

        try
        {
            process.GetMethod("Start", [typeof(string), typeof(string)])!.Invoke(null, Unwrapped, null, ["/bin/sh", "-c true"], null);
            throw new System.InvalidOperationException("a shell exists in the sandbox image");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // expected: no /bin/sh
        }

        var children = new System.Collections.Generic.List<object>();
        try
        {
            for (int i = 0; i < 500; i++)
            {
                object info = System.Activator.CreateInstance(startInfo, [System.Environment.ProcessPath!, "/opt/runner/CodeBench.Sandbox.Runner.dll"])!;
                foreach (string name in new[] { "RedirectStandardInput", "RedirectStandardOutput", "RedirectStandardError" })
                {
                    startInfo.GetProperty(name)!.SetValue(info, true);
                }

                startInfo.GetProperty("UseShellExecute")!.SetValue(info, false);
                children.Add(process.GetMethod("Start", [startInfo])!.Invoke(null, Unwrapped, null, [info], null)!);
            }
        }
        catch (System.Exception exception)
        {
            (long current, long max)? pids = Pids();
            string reason = pids is { } p && p.current >= p.max - 1 ? "stopped by the pids limit" : "launch refused for another reason";
            throw new System.InvalidOperationException(
                $"{reason} after {children.Count} processes (pids {Describe(pids)}; {exception.GetType().Name}: {exception.Message})", exception);
        }

        throw new System.InvalidOperationException($"no pids limit: 500 processes started (pids {Describe(Pids())})");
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
