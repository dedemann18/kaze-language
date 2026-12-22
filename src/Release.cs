using System.Reflection;

// The numeric version controls updates. Use the same name for all patches of a minor release.
[assembly: AssemblyVersion(Release.Number + ".0")]
[assembly: AssemblyFileVersion(Release.Number + ".0")]
[assembly: AssemblyInformationalVersion(Release.Label)]
static class Release {
    public const string Number = "0.12.0";
    public const string Name = "Gust";
    public const string Label = Number + " " + Name;
    public const string Title = "Kaze " + Label;
}

