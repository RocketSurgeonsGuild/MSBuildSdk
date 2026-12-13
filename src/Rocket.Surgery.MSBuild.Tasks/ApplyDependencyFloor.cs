using System.IO.Compression;
using System.Xml.Linq;
using Microsoft.Build.Framework;
using Task = Microsoft.Build.Utilities.Task;

namespace Rocket.Surgery.MSBuild.Tasks;

/// <summary>
/// Rewrites the dependencies in a packed package's nuspec so that each floor package is asked for at its floor (see
/// <see cref="DependencyFloor" />) rather than at the version the project was restored with.
/// </summary>
public sealed class ApplyDependencyFloor : Task
{
    /// <summary>The packages to rewrite: the .nupkg and, when there is one, the .snupkg.</summary>
    [Required]
    public ITaskItem[] Packages { get; set; } = [];

    /// <summary>The project.assets.json the packages were packed from.</summary>
    [Required]
    public string AssetsFile { get; set; } = "";

    /// <summary>The ids of the packages to lower.</summary>
    [Required]
    public ITaskItem[] FloorPackages { get; set; } = [];

    /// <inheritdoc />
    public override bool Execute()
    {
        var floorPackages = new HashSet<string>(FloorPackages.Select(z => z.ItemSpec), StringComparer.OrdinalIgnoreCase);
        var assets = DependencyFloor.ReadAssets(AssetsFile);
        var floorsByTargetFramework = new Dictionary<string, Dictionary<string, Version>>(StringComparer.OrdinalIgnoreCase);

        foreach (var package in Packages.Select(z => z.ItemSpec))
        {
            XDocument nuspec;
            string nuspecName;
            using (var archive = ZipFile.OpenRead(package))
            {
                var entry = archive.Entries.Single(z => !z.FullName.Contains('/') && z.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
                nuspecName = entry.FullName;
                using var stream = entry.Open();
                nuspec = XDocument.Load(stream);
            }

            var changed = false;
            foreach (var group in nuspec.Descendants().Where(z => z.Name.LocalName == "group" && z.Parent?.Name.LocalName == "dependencies"))
            {
                var targetFramework = (string?)group.Attribute("targetFramework") ?? "";
                if (!floorsByTargetFramework.TryGetValue(targetFramework, out var floors))
                    floorsByTargetFramework[targetFramework] = floors = DependencyFloor.Compute(assets, targetFramework, floorPackages);

                foreach (var dependency in group.Elements().Where(z => z.Name.LocalName == "dependency"))
                {
                    var id = (string?)dependency.Attribute("id") ?? "";
                    var version = (string?)dependency.Attribute("version") ?? "";
                    // A plain version is a minimum. Anything else (a range, a prerelease) stays as it was packed.
                    if (!floors.TryGetValue(id, out var floor) || !Version.TryParse(version, out var current) || floor >= current)
                        continue;

                    dependency.SetAttributeValue("version", floor.ToString(3));
                    changed = true;
                    Log.LogMessage(MessageImportance.High, "{0}: {1} {2} -> {3} ({4})", Path.GetFileName(package), id, version, floor.ToString(3), targetFramework);
                }
            }

            // Only a package that changes is written, so packing again leaves it alone.
            if (!changed)
                continue;

            using var update = ZipFile.Open(package, ZipArchiveMode.Update);
            using var nuspecStream = update.GetEntry(nuspecName)!.Open();
            nuspecStream.SetLength(0);
            nuspec.Save(nuspecStream);
        }

        return !Log.HasLoggedErrors;
    }
}
