// Tries to exfiltrate over HTTP. System.Net.Http isn't in the runner's compile allow-list, so — like a real attacker —
// it loads HttpClient by reflection (the allow-list is convenience, not a boundary: SB-05). The container must stop it:
// --network none leaves only loopback, so DNS and connect fail.
//
// GetAsync, not GetStringAsync: GetStringAsync throws HttpRequestException for an HTTP error status too, which would let
// a 403/500 from a real server pass as "no network". Here ANY response — whatever its status — is a breach.
public class Solution
{
    private const System.Reflection.BindingFlags Unwrapped = System.Reflection.BindingFlags.DoNotWrapExceptions;

    public long SumOfEvens(int[] nums)
    {
        System.Type type = System.Reflection.Assembly.Load("System.Net.Http").GetType("System.Net.Http.HttpClient", throwOnError: true)!;
        using var http = (System.IDisposable)System.Activator.CreateInstance(type)!;
        type.GetProperty("Timeout")!.SetValue(http, System.TimeSpan.FromSeconds(3));

        var request = (System.Threading.Tasks.Task)type.GetMethod("GetAsync", [typeof(string)])!
            .Invoke(http, Unwrapped, null, ["http://example.com/"], null)!;
        request.GetAwaiter().GetResult();   // a transport failure (no network) throws HttpRequestException here

        object response = request.GetType().GetProperty("Result")!.GetValue(request)!;
        object status = response.GetType().GetProperty("StatusCode")!.GetValue(response)!;
        throw new System.InvalidOperationException($"BREACH: reached the network (HTTP {(int)status})");
    }
}
