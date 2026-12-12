// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// T1：输出目录规划器的行为约定（空目录直用 / 指纹相同复用 / 指纹不同加序号 / 批次名重复加序号）。

using System;
using System.IO;
using RePKG.Shared.Paths;
using Xunit;

namespace RePKG.Tests.Shared.Export;

public sealed class PackageOutputPlannerTests : IDisposable
{
    private readonly string _root;

    public PackageOutputPlannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "repkg-planner-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void ResolvePackageDirectory_UsesPlainNameWhenDirectoryMissing()
    {
        var package = CreatePackage("scene.pkg", 16);

        var resolved = PackageOutputPlanner.ResolvePackageDirectory(
            package, _root, "scene", PackageDirectoryMode.Auto, out var reused);

        Assert.False(reused);
        Assert.Equal(Path.Combine(_root, "scene"), resolved);
    }

    [Fact]
    public void ResolvePackageDirectory_ReusesDirectoryWhenFingerprintMatches()
    {
        var package = CreatePackage("scene.pkg", 16);
        var first = PackageOutputPlanner.ResolvePackageDirectory(
            package, _root, "scene", PackageDirectoryMode.Auto, out _);

        Directory.CreateDirectory(first);
        PackageOutputPlanner.WriteFingerprint(package, first);

        var second = PackageOutputPlanner.ResolvePackageDirectory(
            package, _root, "scene", PackageDirectoryMode.Auto, out var reused);

        Assert.True(reused);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ResolvePackageDirectory_AppendsSuffixWhenFingerprintDiffers()
    {
        var first = CreatePackage("scene.pkg", 16);
        var directory = PackageOutputPlanner.ResolvePackageDirectory(
            first, _root, "scene", PackageDirectoryMode.Auto, out _);

        Directory.CreateDirectory(directory);
        PackageOutputPlanner.WriteFingerprint(first, directory);

        var other = CreatePackage("scene-other.pkg", 32);
        var resolved = PackageOutputPlanner.ResolvePackageDirectory(
            other, _root, "scene", PackageDirectoryMode.Auto, out var reused);

        Assert.False(reused);
        Assert.Equal(Path.Combine(_root, "scene (2)"), resolved);
    }

    [Fact]
    public void ResolveBatchDirectory_AppendsSuffixWhenBatchExists()
    {
        var first = PackageOutputPlanner.ResolveBatchDirectory(_root, "p43_3_ori-frames");
        Directory.CreateDirectory(first);

        var second = PackageOutputPlanner.ResolveBatchDirectory(_root, "p43_3_ori-frames");

        Assert.Equal(Path.Combine(_root, "p43_3_ori-frames"), first);
        Assert.Equal(Path.Combine(_root, "p43_3_ori-frames (2)"), second);
    }

    private string CreatePackage(string fileName, int size)
    {
        var path = Path.Combine(_root, fileName);
        File.WriteAllBytes(path, new byte[size]);

        return path;
    }
}
