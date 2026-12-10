using System.Reflection;
using System.Runtime.Loader;

namespace CodeBench.Sandbox.Runner.Compilation;

/// <summary>
/// A <b>collectible</b> load context per compiled assembly (2.7.3, SB-05): the reference solution is loaded, run and
/// unloaded before the submission is even compiled, and the submission lives in a context of its own. Framework
/// assemblies resolve from the default context (<see cref="Load"/> returns null).
/// </summary>
internal sealed class SubmissionLoadContext(string name) : AssemblyLoadContext(name, isCollectible: true)
{
    public Assembly LoadImage(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var stream = new MemoryStream(image, writable: false);
        return LoadFromStream(stream);
    }

    protected override Assembly? Load(AssemblyName assemblyName) => null;
}
