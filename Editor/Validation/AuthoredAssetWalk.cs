// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Reads each directory under a root once, whichever links lead to it.</summary>
    internal sealed class AuthoredAssetWalk
    {
        private readonly string _root;
        private readonly IReadOnlyList<string> _extensions;
        private readonly bool _stopAtFirstError;
        private readonly List<string> _matches = new();
        private readonly HashSet<string> _visited = new(StringComparer.Ordinal);
        private readonly Stack<(string Path, string RealPath)> _pending = new();
        private readonly SortedSet<string> _links = new(StringComparer.Ordinal);
        private string _realRoot;
        private string _failure;

        private AuthoredAssetWalk(
            string root,
            IReadOnlyList<string> extensions,
            bool stopAtFirstError
        )
        {
            _root = root;
            _extensions = extensions;
            _stopAtFirstError = stopAtFirstError;
        }

        /// <summary>Lists the matching files in ordinal order, with forward slashes.</summary>
        /// <param name="root">The directory to walk.</param>
        /// <param name="extensions">The extensions to accept, leading dot included.</param>
        /// <param name="stopAtFirstError">Whether to stop at the first directory that cannot be read.</param>
        /// <param name="failure">Receives the first path that failed and the reason, or null.</param>
        internal static List<string> Run(
            string root,
            IReadOnlyList<string> extensions,
            bool stopAtFirstError,
            out string failure
        )
        {
            AuthoredAssetWalk walk = new(root, extensions, stopAtFirstError);
            walk.ReadEverything();
            walk._matches.Sort(StringComparer.Ordinal);
            failure = walk._failure;
            return walk._matches;
        }

        private static bool IsLink(string path, bool whenUnreadable)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                return whenUnreadable;
            }
        }

        /// <remarks>
        /// Links wait until every plain directory is read, so a file is listed by its own path when the
        /// root holds it. A tree without links makes no native call.
        /// </remarks>
        private void ReadEverything()
        {
            _pending.Push((_root, null));
            while (_failure == null || !_stopAtFirstError)
            {
                if (_pending.TryPop(out (string Path, string RealPath) directory))
                {
                    Read(directory.Path, directory.RealPath);
                }
                else if (0 < _links.Count)
                {
                    string link = _links.Min;
                    _links.Remove(link);
                    Follow(link);
                }
                else
                {
                    return;
                }
            }
        }

        /// <remarks>
        /// A folder that the root holds is read by its own path, also when a link reaches it first.
        /// </remarks>
        private void Follow(string link)
        {
            try
            {
                _realRoot ??= RealDirectoryPath.Resolve(_root);
                string realPath = RealDirectoryPath.Resolve(link);
                bool isInsideRoot = RealDirectoryPath.IsSameOrBelow(realPath, _realRoot);
                _pending.Push((isInsideRoot ? KeyOf(link, realPath) : link, realPath));
            }
            catch (Exception exception)
            {
                Fail(_realRoot == null ? _root : link, exception);
            }
        }

        /// <remarks>
        /// Off Windows a link is listed as a file when its target is missing or cannot be examined. The
        /// second kind may hide a folder. The first holds nothing, and editors use such links as locks.
        /// </remarks>
        private bool IsReadableFile(string file)
        {
            if (
                !RealDirectoryPath.UnreadableLinksLookLikeFiles
                || !IsLink(file, whenUnreadable: true)
            )
            {
                return true;
            }

            try
            {
                RealDirectoryPath.Resolve(file);
                return true;
            }
            catch (FileNotFoundException)
            {
                // A plain file that cannot be found by its name stays listed, so its reader reports it.
                return !IsLink(file, whenUnreadable: false);
            }
            catch (Exception exception)
            {
                Fail(file, exception);
                return false;
            }
        }

        private void Read(string directory, string realPath)
        {
            if (!_visited.Add(KeyOf(directory, realPath)))
            {
                return;
            }

            try
            {
                foreach (string child in Directory.EnumerateDirectories(directory))
                {
                    // An unreadable folder is resolved, and reported, by itself.
                    if (IsLink(child, whenUnreadable: true))
                    {
                        _links.Add(child);
                        continue;
                    }

                    string realChild =
                        realPath == null ? null : Path.Combine(realPath, Path.GetFileName(child));
                    _pending.Push((child, realChild));
                }

                foreach (string file in Directory.EnumerateFiles(directory))
                {
                    if (
                        IsReadableFile(file)
                        && AuthoredAssetYaml.HasAcceptedExtension(file, _extensions)
                    )
                    {
                        _matches.Add(file.SanitizePath());
                    }
                }
            }
            catch (Exception exception)
            {
                Fail(directory, exception);
            }
        }

        /// <remarks>
        /// A directory reached without a link is known by its path under the root, so a real path
        /// below the root is written the same way.
        /// </remarks>
        private string KeyOf(string directory, string realPath)
        {
            if (realPath == null)
            {
                return directory;
            }

            if (!RealDirectoryPath.IsSameOrBelow(realPath, _realRoot))
            {
                return realPath;
            }

            string relative = realPath
                .Substring(_realRoot.Length)
                .TrimStart(Path.DirectorySeparatorChar);
            return relative.Length == 0 ? _root : Path.Combine(_root, relative);
        }

        private void Fail(string path, Exception exception)
        {
            _failure ??= $"Could not read '{path.SanitizePath()}': {exception.Message}";
        }
    }
#endif
}
