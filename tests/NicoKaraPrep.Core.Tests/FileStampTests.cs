using NicoKaraPrep.Core.Project;

namespace NicoKaraPrep.Core.Tests;

/// <summary>ほかのアプリでの更新を見分けるファイルの指紋（FileStamp）。</summary>
public class FileStampTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nkp_stamp_" + Guid.NewGuid().ToString("N"));

    public FileStampTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void 更新時刻だけ変わっても中身が同じなら同じ_中身が変われば違う()
    {
        string path = Path.Combine(_dir, "a.rlf");
        File.WriteAllText(path, "abc");
        Assert.True(FileStamp.TryRead(path, out var first));

        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        Assert.True(FileStamp.TryRead(path, out var touched));
        Assert.NotEqual(first!.WriteTicks, touched!.WriteTicks);
        Assert.True(first.SameContent(touched));

        File.WriteAllText(path, "abd");
        Assert.True(FileStamp.TryRead(path, out var changed));
        Assert.False(first.SameContent(changed!));
    }

    [Fact]
    public void 無いファイルは読めたうえで指紋なし()
    {
        Assert.True(FileStamp.TryRead(Path.Combine(_dir, "none.n3proj"), out var stamp));
        Assert.Null(stamp);
    }

    [Fact]
    public void ほかのアプリが書き込みのために占有していると読めない()
    {
        string path = Path.Combine(_dir, "b.n3proj");
        File.WriteAllText(path, "x");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(FileStamp.TryRead(path, out _));
        }
        Assert.True(FileStamp.TryRead(path, out var stamp));
        Assert.NotNull(stamp);
    }
}
