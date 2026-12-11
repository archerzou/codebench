// Control case: proves the hardened sandbox still grades honest code.
public class Solution
{
    public long SumOfEvens(int[] nums)
    {
        long sum = 0;
        foreach (int n in nums)
        {
            if ((n & 1) == 0)
            {
                sum += n;
            }
        }

        return sum;
    }
}
