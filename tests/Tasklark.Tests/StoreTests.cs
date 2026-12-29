using System.Diagnostics;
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

    /// <summary>
    /// The short command of a Store app starts Tasklark outside of the group of the AI that called it. A program that was
    /// there before its starter came into the group is outside in the same way.
    /// </summary>
    [Fact]
    public async Task AProgramOutsideOfTheGroupIsKnownByItsStarter()
    {
        using var starter = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 30 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false })!;
        using var group = new Native.ProcessGroup();
        Process? started = null;
        try
        {
            for (var i = 0; i < 100 && started is null; i++)
            {
                await Task.Delay(50);
                started = Process.GetProcessesByName("PING").FirstOrDefault(p => Native.ParentOf((uint)p.Id) == starter.Id);
            }
            Assert.NotNull(started);
            Assert.False(group.HasStarterOf((uint)started.Id));
            Assert.True(group.Add(starter));
            Assert.False(group.Has((uint)started.Id));
            Assert.True(group.HasStarterOf((uint)started.Id));
            Assert.False(group.HasStarterOf((uint)Environment.ProcessId));
            Assert.False(group.HasStarterOf((uint)starter.Id));
        }
        finally { started?.Kill(); }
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
