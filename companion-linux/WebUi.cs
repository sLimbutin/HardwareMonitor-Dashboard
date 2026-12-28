// Serves the embedded local web dashboard for the Linux companion.
using System.Reflection;

namespace HardwareMonitor;

public static class WebUi
{
    public static string Build(string version, string defaultLayoutJson)
    {
        string html = ReadResource("webui.html");
        string safeJson = (defaultLayoutJson ?? "{}").Replace("<", "\\u003c");
        return html
            .Replace("__VERSION__", version ?? "2.0.0-beta")
            .Replace("__DEFAULT_LAYOUT__", safeJson);
    }

    public static string DefaultLayoutJson()
    {
        return ReadResource("layout-linux.json");
    }

    private static string ReadResource(string name)
    {
        try
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using Stream s = asm.GetManifestResourceStream(name);
            if (s == null) return name == "layout-linux.json" ? "{}" : "";
            using var reader = new StreamReader(s);
            return reader.ReadToEnd();
        }
        catch { return name == "layout-linux.json" ? "{}" : ""; }
    }
}
