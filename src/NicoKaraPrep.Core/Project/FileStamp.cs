using System.Security.Cryptography;

namespace NicoKaraPrep.Core.Project;

/// <summary>
/// ファイルの中身の指紋（サイズ・更新時刻・中身のハッシュ）。ほかのアプリでの更新を見分けるのに使う
/// （このアプリが読んだ・書いたときの指紋と比べる。更新時刻だけ変わって中身が同じなら更新とみなさない）。
/// </summary>
public sealed record FileStamp(long Length, long WriteTicks, string Hash)
{
    /// <summary>中身が同じか（更新時刻は比べない）。</summary>
    public bool SameContent(FileStamp other) => Length == other.Length && Hash == other.Hash;

    /// <summary>
    /// ファイルの指紋を取る。ファイルが無ければ stamp = null で true、ほかのアプリが書き込み中などで読めなければ false。
    /// </summary>
    public static bool TryRead(string path, out FileStamp? stamp)
    {
        stamp = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return true;
            string hash;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                hash = Convert.ToHexString(SHA256.HashData(stream));
            }
            info.Refresh();
            stamp = new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks, hash);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
