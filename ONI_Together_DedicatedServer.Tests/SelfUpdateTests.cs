using System;
using ONI_Together_DedicatedServer;
using Xunit;

public class SelfUpdateTests
{
    [Fact]
    public void Release_tags_compare_as_versions()
    {
        Assert.Equal(new Version(0, 8, 1, 1), SelfUpdate.ParseTag("v0.8.1_1"));
        Assert.True(SelfUpdate.ParseTag("v0.8.1_1") > SelfUpdate.ParseTag("v0.8.1"));
        Assert.True(SelfUpdate.ParseTag("v0.9") > SelfUpdate.ParseTag("v0.8.2"));
        Assert.True(SelfUpdate.ParseTag("v0.10") > SelfUpdate.ParseTag("v0.9.1"));
    }

    [Fact]
    public void Development_builds_have_no_version()
    {
        Assert.Null(SelfUpdate.ParseTag("dev"));
        Assert.Null(SelfUpdate.ParseTag(null));
        Assert.Equal("dev", SelfUpdate.CurrentTag);
    }

    [Fact]
    public void The_checksum_is_found_for_the_exact_file()
    {
        string sums = "AAA  ONI_Together_DedicatedServer-linux-x64.zip\nbbb *ONI_Together_DedicatedServer-win-x64.zip\r\n";
        Assert.Equal("aaa", SelfUpdate.FindHash(sums, SelfUpdate.AssetName("linux-x64")));
        Assert.Equal("bbb", SelfUpdate.FindHash(sums, SelfUpdate.AssetName("win-x64")));
        Assert.Null(SelfUpdate.FindHash(sums, SelfUpdate.AssetName("osx-arm64")));
    }
}
