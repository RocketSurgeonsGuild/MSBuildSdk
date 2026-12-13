using System.Collections;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.Build.Utilities.ProjectCreation;
using Rocket.Surgery.MSBuild.Tasks;
using Task = System.Threading.Tasks.Task;

namespace Rocket.Surgery.Sdk.Tests;

/// <summary>
/// Dependency floors (common/DependencyFloor.targets): the floor worked out from a restore graph, the nuspec rewrite, and one real pack.
/// </summary>
public class DependencyFloorTests
{
    private static readonly HashSet<string> FloorPackages = [with(StringComparer.OrdinalIgnoreCase), "Fx.Configuration", "Fx.FileExtensions", "Fx.Logging", "Fx.Primitives"];

    [Test]
    public async Task A_Floor_Package_Drops_To_The_First_Release_Of_Its_Major_Version()
    {
        var floors = Compute(
            Package("Fx.Logging", "11.0.1", ("Fx.Primitives", "11.0.1")),
            Package("Fx.Primitives", "11.0.1"),
            Package("Other", "3.2.1")
        );

        await Assert.That(floors).IsEquivalentTo(new Dictionary<string, Version> { ["Fx.Logging"] = new(11, 0, 0), ["Fx.Primitives"] = new(11, 0, 0) });
    }

    [Test]
    public async Task A_Floor_Package_Before_1_0_Drops_To_The_First_Release_Of_Its_Minor_Version()
    {
        var floors = Compute(Package("Fx.Logging", "0.7.3"), Package("Fx.Primitives", "0.0.4"));

        await Assert.That(floors).IsEquivalentTo(new Dictionary<string, Version> { ["Fx.Logging"] = new(0, 7, 0), ["Fx.Primitives"] = new(0, 0, 0) });
    }

    [Test]
    public async Task Another_Package_That_Needs_More_Raises_The_Floor_And_The_Floor_Packages_Behind_It()
    {
        // Vendor needs FileExtensions 10.0.6, and FileExtensions 10.0.6 needs Configuration 10.0.6; Logging is not involved.
        var floors = Compute(
            Package("Vendor", "2.0.1", ("Fx.FileExtensions", "10.0.6")),
            Package("Fx.FileExtensions", "10.0.16", ("Fx.Configuration", "10.0.16")),
            Package("Fx.Configuration", "10.0.16", ("Fx.Primitives", "10.0.16")),
            Package("Fx.Primitives", "10.0.16"),
            Package("Fx.Logging", "10.0.16")
        );

        await Assert.That(floors["Fx.FileExtensions"]).IsEqualTo(new Version(10, 0, 6));
        await Assert.That(floors["Fx.Configuration"]).IsEqualTo(new Version(10, 0, 6));
        await Assert.That(floors["Fx.Primitives"]).IsEqualTo(new Version(10, 0, 6));
        await Assert.That(floors["Fx.Logging"]).IsEqualTo(new Version(10, 0, 0));
    }

    [Test]
    public async Task A_Project_Reference_Does_Not_Raise_The_Floor()
    {
        // The project asks for what it was restored with, and is packed with floors of its own.
        var floors = Compute(Library("project", "Sibling", "1.0.0", ("Fx.Logging", "11.0.1")), Package("Fx.Logging", "11.0.1"));

        await Assert.That(floors["Fx.Logging"]).IsEqualTo(new Version(11, 0, 0));
    }

    [Test]
    public async Task A_Lower_Requirement_Does_Not_Lower_The_Floor_Below_The_Major_Version()
    {
        var floors = Compute(Package("Vendor", "1.0.0", ("Fx.Logging", "[8.0.0, )")), Package("Fx.Logging", "11.0.1"));

        await Assert.That(floors["Fx.Logging"]).IsEqualTo(new Version(11, 0, 0));
    }

    [Test]
    public async Task The_Task_Rewrites_Only_Plain_Minimums_Of_Floor_Packages_And_Caps_Those_Before_1_0()
    {
        using var directory = new TempDirectory();
        var assets = directory.Write("project.assets.json", Assets(Package("Fx.Logging", "11.0.1"), Package("Fx.Primitives", "11.0.1"), Package("Fx.Configuration", "0.7.3"), Package("Fx.FileExtensions", "0.4.0"), Package("Other", "3.2.1")));
        var package = directory.Package(
            "Lib.1.0.0.nupkg",
            // Before 1.0 a floor package is also capped below its next minor version, even when it is already at its floor.
            ("net11.0", [("Fx.Logging", "11.0.1"), ("Fx.Primitives", "[11.0.1]"), ("Fx.Configuration", "0.7.3"), ("Fx.FileExtensions", "0.4.0"), ("Other", "3.2.1")]),
            // No such target in the assets file, so nothing is known about it.
            ("netstandard2.0", [("Fx.Logging", "11.0.1")])
        );

        var task = new ApplyDependencyFloor { BuildEngine = new FakeBuildEngine(), Packages = [new TaskItem(package)], AssetsFile = assets, FloorPackages = [.. FloorPackages.Select(z => new TaskItem(z))] };
        await Assert.That(task.Execute()).IsTrue();

        await Assert.That(Dependencies(package)).IsEquivalentTo(
            [
                "net11.0 Fx.Logging 11.0.0",
                "net11.0 Fx.Primitives [11.0.1]",
                "net11.0 Fx.Configuration [0.7.0, 0.8.0)",
                "net11.0 Fx.FileExtensions [0.4.0, 0.5.0)",
                "net11.0 Other 3.2.1",
                "netstandard2.0 Fx.Logging 11.0.1",
            ]
        );

        // Nothing left to change: the package is not written again.
        var written = File.GetLastWriteTimeUtc(package);
        File.SetLastWriteTimeUtc(package, written.AddHours(-1));
        await Assert.That(task.Execute()).IsTrue();
        await Assert.That(File.GetLastWriteTimeUtc(package)).IsEqualTo(written.AddHours(-1));
    }

    [Test]
    [Arguments("net11.0", "net11.0")]
    [Arguments("net10.0-windows7.0", "net10.0-windows7.0")]
    [Arguments(".NETStandard2.0", "netstandard2.0")]
    [Arguments(".NETStandard,Version=v2.0", "netstandard2.0")]
    [Arguments(".NETFramework4.7.2", "net472")]
    [Arguments(".NETFramework,Version=v4.8", "net48")]
    [Arguments(".NETCoreApp3.1", "netcoreapp3.1")]
    [Arguments(".NETCoreApp,Version=v10.0", "net10.0")]
    public async Task A_Target_Framework_Is_Matched_By_Its_Short_Name(string targetFramework, string shortName) => await Assert.That(DependencyFloor.ShortFrameworkName(targetFramework)).IsEqualTo(shortName);

    [Test]
    public async Task The_Task_Finds_The_Target_Of_A_Framework_The_Nuspec_Names_The_Long_Way()
    {
        using var directory = new TempDirectory();
        var assets = directory.Write("project.assets.json", Assets("netstandard2.0", Package("Fx.Logging", "10.0.16"), Package("Other", "3.2.1")));
        // What NuGet writes for a netstandard2.0 library.
        var package = directory.Package("Lib.1.0.0.nupkg", (".NETStandard2.0", [("Fx.Logging", "10.0.16"), ("Other", "3.2.1")]));

        var task = new ApplyDependencyFloor { BuildEngine = new FakeBuildEngine(), Packages = [new TaskItem(package)], AssetsFile = assets, FloorPackages = [.. FloorPackages.Select(z => new TaskItem(z))] };
        await Assert.That(task.Execute()).IsTrue();

        await Assert.That(Dependencies(package)).IsEquivalentTo([".NETStandard2.0 Fx.Logging 10.0.0", ".NETStandard2.0 Other 3.2.1"]);
    }

    [Test]
    public async Task Pack_Lowers_The_Minimum_Of_A_NetStandard_Library()
    {
        using var project = new SdkTestProject();
        project.AddProject(
                    "floored/floored.csproj",
                    ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: "netstandard2.0")
                                  .Property("RocketSurgeryDependencyFloor", "true")
                                  .ItemPackageReference("System.Collections.Immutable", "10.0.1")
                                  .ItemPackageReference("Polyfill", "10.11.2", privateAssets: "all")
                )
               .AddFile("floored/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   public static class Class1;
                   """)
               .AddFile("floored/PublicAPI.Shipped.txt", "")
               .AddFile("floored/PublicAPI.Unshipped.txt", """
                   #nullable enable
                   Scratch.Class1
                   """);
        await project.DotnetPack("floored");

        var package = Directory.GetFiles(Path.Combine(project.Directory, "floored", "bin", "Release"), "*.nupkg", SearchOption.AllDirectories).Single();
        await Assert.That(Dependencies(package)).IsEquivalentTo([".NETStandard2.0 System.Collections.Immutable 10.0.0"]);
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task Pack_Lowers_The_Minimum_Only_When_Opted_In(string targetFramework)
    {
        // The package's own major version follows the target framework: net11.0 restores 11.0.1 and packs 11.0.0.
        var major = targetFramework[3..].Split('.')[0];
        using var project = new SdkTestProject();
        foreach (var (name, optIn) in new[] { ("floored", true), ("plain", false) })
        {
            var csproj = ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework)
                                       .ItemPackageReference("Microsoft.Extensions.Configuration.Ini", $"{major}.0.1")
                                       .ItemPackageReference("Polyfill", "10.11.2", privateAssets: "all");
            if (optIn)
                csproj.Property("RocketSurgeryDependencyFloor", "true");
            project.AddProject($"{name}/{name}.csproj", csproj)
                   .AddFile($"{name}/Class1.cs", """
                       namespace Scratch;

                       /// <summary>A class.</summary>
                       public static class Class1;
                       """)
                   .AddFile($"{name}/PublicAPI.Shipped.txt", "")
                   .AddFile($"{name}/PublicAPI.Unshipped.txt", """
                       #nullable enable
                       Scratch.Class1
                       """);
            await project.DotnetPack(name);
        }

        await Assert.That(PackedDependencies("floored", "*.nupkg")).IsEquivalentTo([$"{targetFramework} Microsoft.Extensions.Configuration.Ini {major}.0.0"]);
        await Assert.That(PackedDependencies("floored", "*.snupkg")).IsEquivalentTo([$"{targetFramework} Microsoft.Extensions.Configuration.Ini {major}.0.0"]);
        await Assert.That(PackedDependencies("plain", "*.nupkg")).IsEquivalentTo([$"{targetFramework} Microsoft.Extensions.Configuration.Ini {major}.0.1"]);

        string[] PackedDependencies(string name, string pattern) =>
            Dependencies(Directory.GetFiles(Path.Combine(project.Directory, name, "bin", "Release"), pattern, SearchOption.AllDirectories).Single());
    }

    [Test]
    [MethodDataSource(typeof(TargetFrameworks), nameof(TargetFrameworks.All))]
    public async Task Pack_Follows_PackDependencyFloor_Metadata_On_A_PackageReference(string targetFramework)
    {
        var major = targetFramework[3..].Split('.')[0];
        using var project = new SdkTestProject();
        project.AddProject(
                    "lib/lib.csproj",
                    ProjectCreator.Templates.SdkCsproj(sdk: "Rocket.Surgery.Sdk", targetFramework: targetFramework)
                                  .Property("RocketSurgeryDependencyFloor", "true")
                                  // In the default list, opted out.
                                  .ItemPackageReference("Microsoft.Extensions.Configuration.Ini", $"{major}.0.1", metadata: new Dictionary<string, string?> { ["PackDependencyFloor"] = "false" })
                                  // In the default list, left to it. Unrelated to the one above, which would otherwise hold it up.
                                  .ItemPackageReference("System.IO.Hashing", $"{major}.0.1")
                                  // Not in the list, opted in.
                                  .ItemPackageReference("Humanizer.Core", "2.14.1", metadata: new Dictionary<string, string?> { ["PackDependencyFloor"] = "true" })
                )
               .AddFile("lib/Class1.cs", """
                   namespace Scratch;

                   /// <summary>A class.</summary>
                   public static class Class1;
                   """)
               .AddFile("lib/PublicAPI.Shipped.txt", "")
               .AddFile("lib/PublicAPI.Unshipped.txt", """
                   #nullable enable
                   Scratch.Class1
                   """);
        await project.DotnetPack("lib");

        var package = Directory.GetFiles(Path.Combine(project.Directory, "lib", "bin", "Release"), "*.nupkg", SearchOption.AllDirectories).Single();
        await Assert.That(Dependencies(package)).IsEquivalentTo(
            [
                $"{targetFramework} Humanizer.Core 2.0.0",
                $"{targetFramework} Microsoft.Extensions.Configuration.Ini {major}.0.1",
                $"{targetFramework} System.IO.Hashing {major}.0.0",
            ]
        );
    }

    private static Dictionary<string, Version> Compute(params JsonNode[] libraries)
    {
        using var directory = new TempDirectory();
        return DependencyFloor.Compute(DependencyFloor.ReadAssets(directory.Write("project.assets.json", Assets(libraries))), "net11.0", FloorPackages);
    }

    private static string Assets(params JsonNode[] libraries) => Assets("net11.0", libraries);

    private static string Assets(string targetFramework, params JsonNode[] libraries)
    {
        var target = new JsonObject();
        foreach (var library in libraries)
        {
            target.Add(library["name"]!.GetValue<string>(), library["value"]!.DeepClone());
        }

        return new JsonObject { ["version"] = 3, ["targets"] = new JsonObject { [targetFramework] = target } }.ToJsonString();
    }

    private static JsonNode Package(string id, string version, params (string Id, string Range)[] dependencies) => Library("package", id, version, dependencies);

    private static JsonNode Library(string type, string id, string version, params (string Id, string Range)[] dependencies)
    {
        var value = new JsonObject { ["type"] = type };
        if (dependencies.Length > 0)
            value["dependencies"] = new JsonObject(dependencies.Select(z => KeyValuePair.Create(z.Id, (JsonNode?)z.Range)));
        return new JsonObject { ["name"] = $"{id}/{version}", ["value"] = value };
    }

    private static string[] Dependencies(string package)
    {
        using var archive = ZipFile.OpenRead(package);
        using var stream = archive.Entries.Single(z => z.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).Open();
        return
        [
            .. XDocument.Load(stream)
                        .Descendants()
                        .Where(z => z.Name.LocalName == "dependency")
                        .Select(z => $"{z.Parent!.Attribute("targetFramework")!.Value} {z.Attribute("id")!.Value} {z.Attribute("version")!.Value}"),
        ];
    }

    private sealed class TempDirectory : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("dependency-floor").FullName;

        public string Write(string name, string content)
        {
            var path = Path.Combine(_path, name);
            File.WriteAllText(path, content);
            return path;
        }

        public string Package(string name, params (string TargetFramework, (string Id, string Version)[] Dependencies)[] groups)
        {
            XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
            var nuspec = new XDocument(
                new XElement(
                    ns + "package",
                    new XElement(
                        ns + "metadata",
                        new XElement(ns + "id", "Lib"),
                        new XElement(ns + "version", "1.0.0"),
                        new XElement(
                            ns + "dependencies",
                            groups.Select(g => new XElement(
                                ns + "group",
                                new XAttribute("targetFramework", g.TargetFramework),
                                g.Dependencies.Select(d => new XElement(ns + "dependency", new XAttribute("id", d.Id), new XAttribute("version", d.Version)))
                            ))
                        )
                    )
                )
            );

            var path = Path.Combine(_path, name);
            using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var stream = archive.CreateEntry("Lib.nuspec").Open())
            {
                nuspec.Save(stream);
            }

            using var content = new StreamWriter(archive.CreateEntry("lib/net11.0/Lib.dll").Open());
            content.Write("not a real assembly");
            return path;
        }

        public void Dispose() => Directory.Delete(_path, true);
    }

    private sealed class FakeBuildEngine : IBuildEngine
    {
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => "test.proj";

        public bool BuildProjectFile(string projectFileName, string[] targetNames, IDictionary globalProperties, IDictionary targetOutputs) => false;

        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public void LogErrorEvent(BuildErrorEventArgs e) => throw new InvalidOperationException(e.Message);
        public void LogMessageEvent(BuildMessageEventArgs e) { }
        public void LogWarningEvent(BuildWarningEventArgs e) { }
    }
}
