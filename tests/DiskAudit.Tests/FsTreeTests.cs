using DiskAudit.Models;
using Xunit;

namespace DiskAudit.Tests;

public class FsTreeTests
{
    private static FsNode Dir(string name, FsNode? parent = null)
    {
        var d = new FsNode(name, true, null);
        parent?.AddChild(d);
        return d;
    }

    private static FsNode File(string name, long size, FsNode parent)
    {
        var f = new FsNode(name, false, null) { Size = size };
        parent.AddChild(f);
        return f;
    }

    [Fact]
    public void FinalizeTree_SumsSizesAndCountsFiles()
    {
        var root = Dir(@"C:\");
        var a = Dir("a", root);
        File("x.bin", 100, a);
        File("y.bin", 300, a);
        File("z.bin", 50, root);

        var (files, dirs) = FsTree.FinalizeTree(root);

        Assert.Equal(450, root.Size);
        Assert.Equal(400, a.Size);
        Assert.Equal(3, root.FileCount);
        Assert.Equal(3, files);
        Assert.Equal(2, dirs);
    }

    [Fact]
    public void FinalizeTree_SortsChildrenBySizeDescending()
    {
        var root = Dir(@"C:\");
        File("small", 1, root);
        File("big", 1000, root);
        File("mid", 10, root);

        FsTree.FinalizeTree(root);

        Assert.Equal(new[] { "big", "mid", "small" }, root.Children!.Select(c => c.Name).ToArray());
    }

    [Fact]
    public void FullPath_JoinsNamesWithBackslash()
    {
        var root = Dir(@"C:\");
        var users = Dir("Users", root);
        var f = File("a.txt", 1, users);

        Assert.Equal(@"C:\Users\a.txt", f.FullPath);
    }

    [Fact]
    public void Find_MatchesWildcardSegmentsCaseInsensitively()
    {
        var root = Dir(@"C:\");
        var chrome = Dir("Chrome", Dir("Google", Dir("Local", root)));
        var profile1 = Dir("Profile 1", Dir("User Data", chrome));
        var cache = Dir("Cache", profile1);
        FsTree.FinalizeTree(root);

        var found = FsTree.Find(root, @"c:\local\google\chrome\user data\*\cache");

        Assert.Single(found);
        Assert.Same(cache, found[0]);
    }

    [Fact]
    public void Find_ReturnsEmptyForOtherDrive()
    {
        var root = Dir(@"C:\");
        Assert.Empty(FsTree.Find(root, @"D:\Temp"));
    }

    [Fact]
    public void Extension_IsLowercaseAndEmptyForDotfiles()
    {
        var root = Dir(@"C:\");
        Assert.Equal(".iso", File("Win.ISO", 1, root).Extension);
        Assert.Equal("", File(".gitignore", 1, root).Extension);
        Assert.Equal("", File("README", 1, root).Extension);
    }
}
