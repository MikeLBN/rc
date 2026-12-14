// Version - GitHub Actions overwrites this file with the release version (VERSION file + build count, e.g. 1.0.3).
// 0.0.0 = a local development build.
using System.Reflection;

[assembly: AssemblyTitle("rc")]
[assembly: AssemblyProduct("rc")]
[assembly: AssemblyVersion("0.0.0")]
[assembly: AssemblyFileVersion("0.0.0")]

namespace Rc
{
    public static class BuildInfo
    {
        public const string Version = "0.0.0";
    }
}
