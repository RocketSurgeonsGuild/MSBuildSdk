using System.Runtime.Serialization.Json;
using System.Xml;
using System.Xml.Linq;

namespace Rocket.Surgery.MSBuild.Tasks;

/// <summary>
/// Works out, from a project's restore graph, the lowest version of each floor package that a package built from that project can
/// ask for.
/// </summary>
/// <remarks>
/// A floor package starts at the first release of its major version (11.0.1 becomes 11.0.0), or of its minor version while it is
/// still 0.x (0.7.3 becomes 0.7.0). It cannot always stay there: if
/// another dependency asks for 10.0.6 of it, a package asking for 10.0.0 would be a downgrade (NU1605) in every application that
/// references it. So the floor is raised to the highest minimum any package outside the list asks for, and a floor package
/// raised that way raises the floor packages it depends on with it.
/// </remarks>
internal static class DependencyFloor
{
    /// <summary>Reads project.assets.json.</summary>
    /// <remarks>
    /// As XML, because netstandard2.0 has no System.Text.Json: a property whose name is not a valid XML name ("Tomlyn/2.10.1")
    /// becomes an element with the name in its "item" attribute, see <see cref="Key" />.
    /// </remarks>
    public static XElement ReadAssets(string path)
    {
        using var reader = JsonReaderWriterFactory.CreateJsonReader(File.ReadAllBytes(path), XmlDictionaryReaderQuotas.Max);
        return XElement.Load(reader);
    }

    /// <summary>The floor of every floor package in the restore graph of one target framework.</summary>
    public static Dictionary<string, Version> Compute(XElement assets, string targetFramework, ISet<string> floorPackages)
    {
        var floors = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
        var shortName = ShortFrameworkName(targetFramework);
        var target = assets.Element("targets")?.Elements().FirstOrDefault(z => string.Equals(ShortFrameworkName(Key(z)), shortName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
            return floors;

        var libraries = target.Elements().Select(z => new Library(z)).ToList();

        // Every floor package in the graph starts at its first release, whether or not the project references it directly: one that only
        // arrives through another floor package, or through a project reference (packed with floors of its own), is at its floor too.
        var resolved = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in libraries)
        {
            if (library is not { Type: "package", Version: { } version } || !floorPackages.Contains(library.Id))
                continue;
            resolved[library.Id] = version;
            // Before 1.0 the minor version is the breaking one, so 0.7.3 drops to 0.7.0 rather than 0.0.0.
            floors[library.Id] = version.Major == 0 ? new(0, version.Minor, 0) : new(version.Major, 0, 0);
        }

        // What every other package asks for is taken as written. A project reference is skipped: what it asks for is the version it
        // was restored with, and what it really needs is the rest of this same graph.
        foreach (var library in libraries.Where(z => z.Type == "package" && !floors.ContainsKey(z.Id)))
        {
            foreach (var (id, minimum) in library.Dependencies)
            {
                if (floors.ContainsKey(id))
                    Raise(floors, id, minimum);
            }
        }

        // A floor package raised above that raises the floor packages it depends on: they version together, so one that asks for
        // its own version of another is taken to do the same at any version.
        bool raised;
        do
        {
            raised = false;
            foreach (var library in libraries)
            {
                if (library.Type != "package" || !floors.ContainsKey(library.Id))
                    continue;

                foreach (var (id, minimum) in library.Dependencies)
                {
                    if (floors.ContainsKey(id))
                        raised |= Raise(floors, id, minimum == resolved[library.Id] ? floors[library.Id] : minimum);
                }
            }
        } while (raised);

        return floors;
    }

    /// <summary>
    /// The short name of a target framework ("netstandard2.0", "net472", "net10.0"), which is how the assets file names its targets. A
    /// nuspec writes the frameworks before .NET 5 the long way (".NETStandard2.0", ".NETFramework4.7.2", ".NETCoreApp3.1"), and the
    /// assets file of an older SDK writes all of them as ".NETStandard,Version=v2.0".
    /// </summary>
    internal static string ShortFrameworkName(string targetFramework)
    {
        var name = targetFramework.Trim().Replace(",Version=v", "");
        if (name.StartsWith(NetStandard, StringComparison.OrdinalIgnoreCase))
        {
            var version = name[NetStandard.Length..];
            return "netstandard" + version;
        }

        if (name.StartsWith(NetFramework, StringComparison.OrdinalIgnoreCase))
        {
            var version = name[NetFramework.Length..].Replace(".", "");
            return "net" + version;
        }

        if (name.StartsWith(NetCoreApp, StringComparison.OrdinalIgnoreCase))
        {
            // .NETCoreApp is "netcoreapp3.1" up to 3.1 and "net5.0" from there on.
            var version = name[NetCoreApp.Length..];
            return ( Version.TryParse(version, out var parsed) && parsed.Major >= 5 ? "net" : "netcoreapp" ) + version;
        }

        return name;
    }

    private const string NetStandard = ".NETStandard";
    private const string NetFramework = ".NETFramework";
    private const string NetCoreApp = ".NETCoreApp";

    private static bool Raise(Dictionary<string, Version> floors, string id, Version? minimum)
    {
        if (minimum is null || minimum <= floors[id])
            return false;
        floors[id] = minimum;
        return true;
    }

    private static string Key(XElement element) => (string?)element.Attribute("item") ?? element.Name.LocalName;

    /// <summary>The minimum of "10.0.6", "[10.0.6, )" or "[10.0.6]". A prerelease counts as its release, which can only raise a floor.</summary>
    private static Version? ParseMinimum(string? range)
    {
        var text = ( range ?? "" ).TrimStart('[', '(').Split(',', ']', ')')[0].Split('-', '+')[0].Trim();
        return Version.TryParse(text, out var version) ? new(version.Major, version.Minor, Math.Max(version.Build, 0)) : null;
    }

    private sealed class Library
    {
        public Library(XElement element)
        {
            var name = Key(element).Split('/');
            Id = name[0];
            Version = name.Length > 1 ? ParseMinimum(name[1]) : null;
            Type = (string?)element.Element("type");
            Dependencies = element.Element("dependencies")?.Elements().Select(z => (Key(z), ParseMinimum(z.Value))).ToList() ?? [];
        }

        public string Id { get; }
        public Version? Version { get; }
        public string? Type { get; }
        public List<(string Id, Version? Minimum)> Dependencies { get; }
    }
}
