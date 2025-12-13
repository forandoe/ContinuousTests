using System;
using System.Collections.Generic;
using System.IO;

namespace FSWatcher
{
    /// <summary>
    /// Lightweight wrapper around <see cref="FileSystemWatcher"/> replicating the legacy FSWatcher API.
    /// </summary>
    public sealed class Watcher : IDisposable
    {
        private readonly FileSystemWatcher _watcher;
        private readonly Action<string> _directoryCreated;
        private readonly Action<string> _directoryDeleted;
        private readonly Action<string> _fileCreated;
        private readonly Action<string> _fileChanged;
        private readonly Action<string> _fileDeleted;
        private readonly Dictionary<string, bool> _knownEntries = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public Watcher(
            string path,
            Action<string> directoryCreated,
            Action<string> directoryDeleted,
            Action<string> fileCreated,
            Action<string> fileChanged,
            Action<string> fileDeleted)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Path must be provided", nameof(path));

            _directoryCreated = directoryCreated;
            _directoryDeleted = directoryDeleted;
            _fileCreated = fileCreated;
            _fileChanged = fileChanged;
            _fileDeleted = fileDeleted;

            _watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = false
            };

            _watcher.Created += OnCreated;
            _watcher.Changed += OnChanged;
            _watcher.Deleted += OnDeleted;
            _watcher.Renamed += OnRenamed;
        }

        public void Watch()
        {
            ThrowIfDisposed();
            _watcher.EnableRaisingEvents = true;
        }

        public void StopWatching()
        {
            if (_disposed)
                return;

            _watcher.EnableRaisingEvents = false;
        }

        private void OnCreated(object sender, FileSystemEventArgs e)
        {
            ProcessCreate(e.FullPath);
        }

        private void OnChanged(object sender, FileSystemEventArgs e)
        {
            if (IsDirectory(e.FullPath))
                _directoryCreated?.Invoke(e.FullPath);
            else
                _fileChanged?.Invoke(e.FullPath);
        }

        private void OnDeleted(object sender, FileSystemEventArgs e)
        {
            ProcessDelete(e.FullPath);
        }

        private void OnRenamed(object sender, RenamedEventArgs e)
        {
            ProcessDelete(e.OldFullPath);
            ProcessCreate(e.FullPath);
        }

        private void ProcessCreate(string fullPath)
        {
            var isDirectory = IsDirectory(fullPath);
            lock (_knownEntries)
            {
                _knownEntries[fullPath] = isDirectory;
            }

            if (isDirectory)
                _directoryCreated?.Invoke(fullPath);
            else
                _fileCreated?.Invoke(fullPath);
        }

        private void ProcessDelete(string fullPath)
        {
            bool isDirectory;
            lock (_knownEntries)
            {
                if (_knownEntries.TryGetValue(fullPath, out var known))
                {
                    isDirectory = known;
                    _knownEntries.Remove(fullPath);
                }
                else
                {
                    isDirectory = GuessDirectoryFromPath(fullPath);
                }
            }

            if (isDirectory)
                _directoryDeleted?.Invoke(fullPath);
            else
                _fileDeleted?.Invoke(fullPath);
        }

        private static bool GuessDirectoryFromPath(string fullPath)
        {
            return string.IsNullOrEmpty(Path.GetExtension(fullPath));
        }

        private static bool IsDirectory(string fullPath)
        {
            try
            {
                if (Directory.Exists(fullPath))
                    return true;
                if (File.Exists(fullPath))
                    return false;

                var attributes = File.GetAttributes(fullPath);
                return (attributes & FileAttributes.Directory) != 0;
            }
            catch
            {
                return GuessDirectoryFromPath(fullPath);
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _watcher.Created -= OnCreated;
            _watcher.Changed -= OnChanged;
            _watcher.Deleted -= OnDeleted;
            _watcher.Renamed -= OnRenamed;
            _watcher.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(Watcher));
        }
    }
}
