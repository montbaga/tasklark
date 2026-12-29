using System.Xml.Linq;
using Tasklark.Models;
using Tasklark.Win;

namespace Tasklark.Tests;

public class StoreTests
{
    private static string Root
    {
        get
        {
            var folder = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(folder, "Tasklark.slnx"))) folder = Path.GetDirectoryName(folder)!;
            return folder;
        }
    }

    [Fact]
    public void ThisOneIsNotFromTheStore()
    {
        Assert.False(StorePackage.IsHere);
        Assert.Null(StorePackage.Data);
        Assert.Null(StorePackage.Command);
        Assert.False(StorePackage.IsOutOfReach(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "nobody", "mcp.json")));
    }

    /// <summary>The app asks Windows for these names, so the package has to have the same.</summary>
    [Fact]
    public void ThePackageHasTheNamesTheAppAsksFor()
    {
        var manifest = XDocument.Load(Path.Combine(Root, "store", "AppxManifest.xml"));
        string? Of(string element, string attribute) => (string?)manifest.Descendants().Single(e => e.Name.LocalName == element).Attribute(attribute);
        Assert.Equal(StorePackage.StartTask, Of("StartupTask", "TaskId"));
        Assert.Equal("false", Of("StartupTask", "Enabled"));
        Assert.Equal(StorePackage.Alias, Of("ExecutionAlias", "Alias"));
        // A number of 0 in front is refused by the Store.
        Assert.Equal("{version}", Of("Identity", "Version"));
    }

    [Fact]
    public void WhatCameAlongIsNeitherDownloadedNorDeleted()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tasklark-tests", Guid.NewGuid().ToString("n"));
        var (root, shipped) = (Path.Combine(folder, "data"), Path.Combine(folder, "app"));
        ModelFile runtime = new("run", "g", "Runtime", "https://example.invalid/r", "", 9, "runtime/r1", "MIT", "zip", "runtime/r1/run.exe"), model = new("m", "g", "Model", "https://example.invalid/m", "", 3, "models/m", "MIT", null, null);
        var program = Path.Combine(shipped, "runtime", "r1", "run.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, "x");
        var store = new ModelStore(root, [runtime, model], shipped);
        Assert.Equal(program, store.PathOfId("run"));
        Assert.Equal(3, store.MissingBytes("g"));
        Assert.StartsWith(root, store.PathOfId("m"));
        store.Remove("g");
        Assert.True(File.Exists(program));
    }
}
