// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation.Continuous
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using System.Text;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    internal static class ValidationSuppressionFile
    {
        private const string ConflictMessage =
            "The suppression file changed since this action. Reload it before editing again.";

        /// <summary>Applies a suppression edit and returns its conditional undo, if changed.</summary>
        internal static bool TryChange(
            string path,
            string id,
            ValidationFinding? finding,
            bool suppress,
            out Func<string> undo,
            out string failure
        )
        {
            bool previousExists;
            string previous;
            try
            {
                previous = File.ReadAllText(path);
                previousExists = true;
            }
            catch (FileNotFoundException)
            {
                previous = string.Empty;
                previousExists = false;
            }
            catch (Exception error)
            {
                undo = null;
                failure = "Could not save suppression: " + error.Message;
                return false;
            }

            string updated;
            if (finding.HasValue)
            {
                updated = WithSuppression(previous, finding.Value, suppress);
            }
            else
            {
                updated = WithoutSuppression(previous, id);
            }

            if (string.Equals(previous, updated, StringComparison.Ordinal))
            {
                undo = null;
                failure = null;
                return true;
            }
            if (
                !DurableFile.TryCompareThenReplaceAllText(
                    path,
                    previousExists,
                    previous,
                    updated,
                    out bool exchanged,
                    out Exception writeError
                )
            )
            {
                undo = null;
                failure = "Could not save suppression: " + writeError.Message;
                return false;
            }
            if (!exchanged)
            {
                undo = null;
                failure = ConflictMessage;
                return false;
            }

            undo = () =>
                TryUndoChange(path, previousExists, updated, previous, out string undoFailure)
                    ? null
                    : undoFailure;
            failure = null;
            return true;
        }

        internal static string WithSuppression(
            string original,
            ValidationFinding finding,
            bool suppress
        )
        {
            string text = original ?? string.Empty;
            if (!suppress)
            {
                return WithoutSuppression(text, finding.Id);
            }
            if (ContainsSuppression(text, finding.Id))
            {
                return text;
            }
            return text
                + (text.EndsWith("\n", StringComparison.Ordinal) ? string.Empty : "\n")
                + ValidationSuppressions.Render(new[] { finding });
        }

        private static bool ContainsSuppression(string text, string id)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            ReadOnlySpan<char> remaining = text.AsSpan();
            ReadOnlySpan<char> idSpan = id.AsSpan();
            while (!remaining.IsEmpty)
            {
                int newline = remaining.IndexOf('\n');
                ReadOnlySpan<char> line = newline < 0 ? remaining : remaining.Slice(0, newline);
                remaining = newline < 0 ? ReadOnlySpan<char>.Empty : remaining.Slice(newline + 1);
                if (0 <= newline && !line.IsEmpty && line[line.Length - 1] == '\r')
                {
                    line = line.Slice(0, line.Length - 1);
                }
                ReadOnlySpan<char> trimmed = line.Trim();
                if (
                    trimmed.IsEmpty
                    || trimmed[0] == '#'
                    || !trimmed.Equals(idSpan, StringComparison.Ordinal)
                )
                {
                    continue;
                }
                return true;
            }
            return false;
        }

        private static string WithoutSuppression(string text, string id)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(id))
            {
                return text ?? string.Empty;
            }

            ReadOnlySpan<char> textSpan = text.AsSpan();
            ReadOnlySpan<char> idSpan = id.AsSpan();
            bool removed = false;
            ReadOnlySpan<char> scan = textSpan;
            while (!scan.IsEmpty)
            {
                int newline = scan.IndexOf('\n');
                ReadOnlySpan<char> line = newline < 0 ? scan : scan.Slice(0, newline);
                scan = newline < 0 ? ReadOnlySpan<char>.Empty : scan.Slice(newline + 1);
                if (0 <= newline && !line.IsEmpty && line[line.Length - 1] == '\r')
                {
                    line = line.Slice(0, line.Length - 1);
                }
                if (line.Trim().Equals(idSpan, StringComparison.Ordinal))
                {
                    removed = true;
                    break;
                }
            }
            if (!removed)
            {
                return text;
            }

            using PooledResource<StringBuilder> remainingLease = Buffers.StringBuilder.Get(
                out StringBuilder remainingText
            );
            ReadOnlySpan<char> remaining = textSpan;
            while (!remaining.IsEmpty)
            {
                int newline = remaining.IndexOf('\n');
                ReadOnlySpan<char> line = newline < 0 ? remaining : remaining.Slice(0, newline);
                bool hasNewline = 0 <= newline;
                bool carriageReturn = hasNewline && !line.IsEmpty && line[line.Length - 1] == '\r';
                remaining = hasNewline ? remaining.Slice(newline + 1) : ReadOnlySpan<char>.Empty;
                if (carriageReturn)
                {
                    line = line.Slice(0, line.Length - 1);
                }
                if (!line.Trim().Equals(idSpan, StringComparison.Ordinal))
                {
                    remainingText.Append(line);
                    if (hasNewline)
                    {
                        if (carriageReturn)
                        {
                            remainingText.Append('\r');
                        }
                        remainingText.Append('\n');
                    }
                }
            }
            return remainingText.ToString();
        }

        private static bool TryUndoChange(
            string path,
            bool previousExists,
            string updated,
            string previous,
            out string failure
        )
        {
            bool undone;
            Exception undoError;
            if (previousExists)
            {
                if (
                    !DurableFile.TryCompareThenReplaceAllText(
                        path,
                        true,
                        updated,
                        previous,
                        out undone,
                        out undoError
                    )
                )
                {
                    failure = "Could not undo suppression: " + undoError.Message;
                    return false;
                }
            }
            else
            {
                if (
                    !DurableFile.TryCompareThenDeleteAllText(
                        path,
                        true,
                        updated,
                        out undone,
                        out undoError
                    )
                )
                {
                    failure = "Could not undo suppression: " + undoError.Message;
                    return false;
                }
            }
            if (!undone)
            {
                failure = ConflictMessage;
                return false;
            }
            failure = null;
            return true;
        }
    }
#endif
}
