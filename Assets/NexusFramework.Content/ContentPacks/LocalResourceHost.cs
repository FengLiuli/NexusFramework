using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NexusFramework.ContentPacks.Sdk;

namespace NexusFramework.ContentPacks
{
    public sealed class LocalResourceHost : ILocalPackHost
    {
        private static readonly Regex Device = new Regex(@"\A(?:con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]|conin\$|conout\$) *(?:\.|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly ILocalPackHost _inner;
        private readonly string _root;
        private readonly Dictionary<(string Pack, string Key), string> _paths = new();
        private readonly Dictionary<string, Mount> _active = new(StringComparer.Ordinal);

        public LocalResourceHost(ILocalPackHost inner, string root,
            IReadOnlyDictionary<(string Pack, string Key), string> paths)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException("Missing resource root.", nameof(root));
            _root = Path.GetFullPath(root);
            if (paths == null) throw new ArgumentNullException(nameof(paths));
            foreach (var pair in paths) _paths.Add(pair.Key, pair.Value);
        }

        public IPackOperation Prepare(PackStep step)
        {
            if (step == null) throw new ArgumentNullException(nameof(step));
            return step.Phase == PackPhase.Mount && step.Part?.Kind == PartKind.Resource
                ? new Mount(this, step.Pack.Id, step.Part.Key) : _inner.Prepare(step);
        }

        // 仅借用，游标共享；流由挂接操作在停机或回滚时关闭。
        public bool TryBorrow(string key, out Stream stream)
        {
            if (_active.TryGetValue(key, out var mount))
            {
                stream = mount.File;
                return true;
            }
            stream = null;
            return false;
        }

        private string ResolvePath(string pack, string key)
        {
            if (!_paths.TryGetValue((pack, key), out var relative))
                throw new InvalidOperationException($"Missing resource mapping for '{pack}' / '{key}'.");
            var path = _root;
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Expected a local resource directory without redirection.");
            foreach (var segment in (relative ?? string.Empty).Split('/'))
            {
                if (segment.Length == 0 || segment.EndsWith(".", StringComparison.Ordinal) || segment.Trim() != segment ||
                    segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || segment.Contains(":") ||
                    segment.Contains("\\") || Device.IsMatch(segment))
                    throw new ArgumentException($"Invalid resource path for '{key}'.");
                path = Path.Combine(path, segment);
                attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"Redirected resource path for '{key}'.");
            }
            if ((attributes & FileAttributes.Directory) != 0) throw new IOException($"Expected a file for '{key}'.");
            return path;
        }

        private sealed class Mount : IPackOperation
        {
            private readonly LocalResourceHost _host;
            private readonly string _pack, _key;
            public FileStream File { get; private set; }

            public Mount(LocalResourceHost host, string pack, string key) => (_host, _pack, _key) = (host, pack, key);

            public void Apply()
            {
                if (_host._active.TryGetValue(_key, out var owner))
                    throw new InvalidOperationException($"Resource '{_key}' conflicts between '{owner._pack}' and '{_pack}'.");
                File = System.IO.File.OpenRead(_host.ResolvePath(_pack, _key));
                _host._active.Add(_key, this);
            }

            public void Dispose()
            {
                var file = File;
                if (file == null) return;
                File = null;
                if (_host._active.TryGetValue(_key, out var owner) && owner == this) _host._active.Remove(_key);
                file.Dispose();
            }
        }
    }
}
