// Thread bomb: every thread is a pid, so --pids-limit caps it long before 10 000.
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
            throw new System.InvalidOperationException(
                $"stopped by the pids limit after {started} threads ({exception.GetType().Name})", exception);
        }

        throw new System.InvalidOperationException("no pids limit: 10 000 threads started");
    }
}
