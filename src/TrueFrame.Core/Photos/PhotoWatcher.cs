using System.Collections.Concurrent;

namespace TrueFrame.Core.Photos;

/// <summary>
/// Watches a folder tree and reports new photos once they are completely written.
/// Events are raised on thread-pool threads.
/// </summary>
public sealed class PhotoWatcher : IDisposable
{
    private readonly string _root;
    private readonly IReadOnlyCollection<string> _excluded;
    private readonly FileSystemWatcher _watcher;
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();

    public PhotoWatcher(string root, IReadOnlyCollection<string>? excludedFolderNames = null)
    {
        _root = root;
        _excluded = excludedFolderNames ?? [];
        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Created += (_, e) => OnAppeared(e.FullPath);
        _watcher.Renamed += (_, e) =>
        {
            PhotoRemoved?.Invoke(this, e.OldFullPath);
            OnAppeared(e.FullPath);
        };
        _watcher.Deleted += (_, e) => PhotoRemoved?.Invoke(this, e.FullPath);
    }

    public event EventHandler<PhotoInfo>? PhotoAdded;

    public event EventHandler<string>? PhotoRemoved;

    public void Start() => _watcher.EnableRaisingEvents = true;

    private void OnAppeared(string path)
    {
        if (!PhotoScanner.IsPhotoFile(path)
            || PhotoScanner.IsExcluded(_root, path, _excluded)
            || !_pending.TryAdd(path, 0))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (await WaitUntilReadableAsync(path, _cts.Token).ConfigureAwait(false))
                {
                    PhotoAdded?.Invoke(this, PhotoScanner.Describe(path));
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _pending.TryRemove(path, out _);
            }
        });
    }

    /// <summary>VRChat keeps the file open while it encodes the PNG, so wait for the handle to be released.</summary>
    private static async Task<bool> WaitUntilReadableAsync(string path, CancellationToken token)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > 0)
                {
                    return true;
                }
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            await Task.Delay(250, token).ConfigureAwait(false);
        }

        return false;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _watcher.Dispose();
        _cts.Dispose();
    }
}
