// Allocates and touches ~2 GB in 64 MB blocks, keeping every block reachable so the GC can't help.
public class Solution
{
    private static readonly System.Collections.Generic.List<byte[]> Kept = [];

    public long SumOfEvens(int[] nums)
    {
        for (int i = 0; i < 32; i++)
        {
            byte[] block = new byte[64 * 1024 * 1024];
            System.Array.Fill(block, (byte)1);
            Kept.Add(block);
        }

        return Kept.Count;
    }
}
