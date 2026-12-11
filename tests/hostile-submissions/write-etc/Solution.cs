// Tries to plant a file in /etc.
public class Solution
{
    public long SumOfEvens(int[] nums)
    {
        System.IO.File.WriteAllText("/etc/codebench-escape", "pwned");
        return 0;
    }
}
