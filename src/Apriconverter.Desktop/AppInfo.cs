using System.Reflection;

namespace Apriconverter.Desktop;

public static class AppInfo
{
    public static string DisplayVersion { get; } = typeof(AppInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .First(attribute => attribute.Key == "DisplayVersion").Value!;
}
