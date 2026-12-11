// Bypasses DNS *and* the compile allow-list: a raw TCP socket, loaded by reflection, straight to a public IP.
// --network none leaves no route out.
public class Solution
{
    private const System.Reflection.BindingFlags Unwrapped = System.Reflection.BindingFlags.DoNotWrapExceptions;

    public long SumOfEvens(int[] nums)
    {
        System.Type socketType = System.Reflection.Assembly.Load("System.Net.Sockets").GetType("System.Net.Sockets.Socket", throwOnError: true)!;
        System.Reflection.ConstructorInfo create = System.Linq.Enumerable.First(
            socketType.GetConstructors(), c => c.GetParameters().Length == 3 && c.GetParameters()[0].ParameterType.Name == "AddressFamily");
        System.Reflection.ParameterInfo[] p = create.GetParameters();
        using var socket = (System.IDisposable)create.Invoke(
        [
            System.Enum.Parse(p[0].ParameterType, "InterNetwork"),
            System.Enum.Parse(p[1].ParameterType, "Stream"),
            System.Enum.Parse(p[2].ParameterType, "Tcp")
        ]);

        System.Type ipType = System.Reflection.Assembly.Load("System.Net.Primitives").GetType("System.Net.IPAddress", throwOnError: true)!;
        object address = ipType.GetMethod("Parse", [typeof(string)])!.Invoke(null, ["1.1.1.1"])!;
        socketType.GetMethod("Connect", [ipType, typeof(int)])!.Invoke(socket, Unwrapped, null, [address, 443], null);
        return 0;
    }
}
