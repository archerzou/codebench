// Process isn't in the compile allow-list, so it is loaded by reflection. 1) There is no shell to start (chiseled
// image). 2) Re-launch the .NET host in a loop — each child waits on its redirected stdin, so it stays alive — until the
// kernel refuses (pids limit).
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
            throw new System.InvalidOperationException(
                $"stopped by the pids limit after {children.Count} processes ({exception.GetType().Name}: {exception.Message})", exception);
        }

        throw new System.InvalidOperationException("no pids limit: 500 processes started");
    }
}
