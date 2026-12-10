using Microsoft.UI.Dispatching;

namespace NicoKaraPrep.App.Services;

/// <summary>
/// 決まったファイル（開いている歌詞ファイル・n3proj など）の書き込みを見張り、少し落ち着いてから（ほかのアプリが書き終えてから）
/// UI スレッドで <see cref="Changed"/> を出す。ファイルごとに、そのフォルダを見る FileSystemWatcher を 1 つ持つ
/// （一時ファイルに書いてから名前を変えて保存するアプリも見つけられるよう、作成・名前の変更も見る）。
/// 中身が本当に変わったか（このアプリ自身の保存でないか）は受け取った側で確かめる。
/// ネットワークのフォルダなどで見張れないときは何もしない（画面に戻ったときの確認だけになる）。
/// </summary>
public sealed class ExternalFileWatcher : IDisposable
{
    private readonly DispatcherQueue _queue;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly DispatcherQueueTimer _settle;

    /// <summary>見張っているファイルが書き込まれた（落ち着いてから。UI スレッドで呼ぶ）。</summary>
    public event Action<IReadOnlyList<string>>? Changed;

    public ExternalFileWatcher(DispatcherQueue queue)
    {
        _queue = queue;
        _settle = queue.CreateTimer();
        _settle.Interval = TimeSpan.FromMilliseconds(700);
        _settle.IsRepeating = false;
        _settle.Tick += (_, _) => Flush();
    }

    /// <summary>見張るファイルを入れ替える（同じものはそのまま見張り続ける）。</summary>
    public void SetPaths(IEnumerable<string> paths)
    {
        var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        foreach (var path in _watchers.Keys.Where(p => !wanted.Contains(p)).ToList())
        {
            _watchers[path].Dispose();
            _watchers.Remove(path);
        }
        foreach (var path in wanted.Where(p => !_watchers.ContainsKey(p)))
        {
            if (Create(path) is { } watcher) _watchers[path] = watcher;
        }
    }

    private FileSystemWatcher? Create(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (dir is null || !Directory.Exists(dir)) return null;
            var watcher = new FileSystemWatcher(dir, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
            };
            watcher.Changed += (_, e) => Mark(path, e.FullPath);
            watcher.Created += (_, e) => Mark(path, e.FullPath);
            watcher.Renamed += (_, e) => Mark(path, e.FullPath);
            watcher.Error += (_, _) => _queue.TryEnqueue(() => Recreate(path));
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception)
        {
            return null; // 見張れないフォルダ（画面に戻ったときの確認だけになる）
        }
    }

    /// <summary>見張りが止まった（変更が多すぎた・フォルダが一時的に見えなくなった）ときに作り直し、念のため確かめてもらう。</summary>
    private void Recreate(string path)
    {
        if (!_watchers.TryGetValue(path, out var old)) return;
        old.Dispose();
        _watchers.Remove(path);
        if (Create(path) is { } watcher) _watchers[path] = watcher;
        Mark(path, path);
    }

    private void Mark(string path, string eventPath)
    {
        if (!string.Equals(Path.GetFileName(eventPath), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)) return;
        lock (_lock) _dirty.Add(path);
        _queue.TryEnqueue(() =>
        {
            // 書き込みが続いているあいだは待つ（最後の書き込みから少したってから知らせる）
            _settle.Stop();
            _settle.Start();
        });
    }

    private void Flush()
    {
        List<string> paths;
        lock (_lock)
        {
            paths = _dirty.ToList();
            _dirty.Clear();
        }
        if (paths.Count > 0) Changed?.Invoke(paths);
    }

    public void Dispose()
    {
        _settle.Stop();
        foreach (var w in _watchers.Values) w.Dispose();
        _watchers.Clear();
    }
}
