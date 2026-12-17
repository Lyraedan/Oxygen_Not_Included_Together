using System;
using System.IO;
using ONI_Together_DedicatedServer.ONI;
using Xunit;

public class SaveFileTests
{
    [Fact]
    public void FromFile_loads_and_reports_size()
    {
        string dir = NewTemp();
        string file = Path.Combine(dir, "test.sav");
        byte[] data = { 1, 2, 3, 4, 5 };
        File.WriteAllBytes(file, data);
        try
        {
            var sf = SaveFile.FromFile(file);
            Assert.Equal("test.sav", sf.Name);
            Assert.Equal(data, sf.Data);
        }
        finally { Clean(dir); }
    }

    [Fact]
    public void FromFile_rejects_missing()
    {
        Assert.Throws<FileNotFoundException>(() => SaveFile.FromFile(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid().ToString("N") + ".sav")));
    }

    [Fact]
    public void FromFile_rejects_empty_path()
    {
        Assert.Throws<ArgumentException>(() => SaveFile.FromFile(""));
    }

    private static string NewTemp()
    {
        string d = Path.Combine(Path.GetTempPath(), "oni-sf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    private static void Clean(string d) { try { Directory.Delete(d, true); } catch { } }
}
