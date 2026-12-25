// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Globalization;
    using UnityEditor;
    using UnityEngine;

    /// <summary>
    /// Names a sprite of a sheet by its place in the image file, because sheets are sliced and sorted again.
    /// </summary>
    /// <remarks>
    /// Unity gives sprite rectangles in pixels of the imported texture. Those change with Max Size and with the
    /// platform, so the text holds pixels of the file, and how many of them make one imported pixel.
    /// </remarks>
    internal static class SpriteSheetRegion
    {
        private const char Separator = ',';
        private const int RectParts = 4;
        private const int Parts = RectParts + 2;
        private const float ExactTolerance = 0.01f;

        /// <summary>Describes a rectangle of the imported texture of a sheet.</summary>
        internal static string Describe(string sheetPath, Rect rect)
        {
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(sheetPath);
            if (
                imported == null
                || AssetImporter.GetAtPath(sheetPath) is not TextureImporter importer
            )
            {
                return Describe(rect, Vector2.one);
            }

            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            return Describe(
                rect,
                new Vector2((float)width / imported.width, (float)height / imported.height)
            );
        }

        /// <summary>Describes a rectangle whose every pixel stands for this many pixels of the file.</summary>
        internal static string Describe(Rect rect, Vector2 scale)
        {
            return FormattableString.Invariant(
                $"{rect.x * scale.x:R},{rect.y * scale.y:R},{rect.width * scale.x:R},{rect.height * scale.y:R},{scale.x:R},{scale.y:R}"
            );
        }

        /// <summary>
        /// Whether two descriptions name the same sprite. A smaller import rounds a rectangle to its larger
        /// pixels, so a difference of less than one such pixel does not count.
        /// </summary>
        internal static bool IsSame(string first, string second)
        {
            Span<float> firstParts = stackalloc float[Parts];
            Span<float> secondParts = stackalloc float[Parts];
            if (!TryParse(first, firstParts) || !TryParse(second, secondParts))
            {
                return string.Equals(first, second, StringComparison.Ordinal);
            }

            for (int i = 0; i < RectParts; ++i)
            {
                int axis = RectParts + i % 2;
                float scale = Mathf.Max(firstParts[axis], secondParts[axis]);
                float tolerance = 1f < scale ? scale : ExactTolerance;
                if (tolerance <= Mathf.Abs(firstParts[i] - secondParts[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryParse(string region, Span<float> parts)
        {
            if (string.IsNullOrWhiteSpace(region))
            {
                return false;
            }

            string[] texts = region.Split(Separator);
            if (texts.Length != Parts)
            {
                return false;
            }

            for (int i = 0; i < Parts; ++i)
            {
                if (
                    !float.TryParse(
                        texts[i],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out float part
                    )
                    || float.IsNaN(part)
                    || float.IsInfinity(part)
                )
                {
                    return false;
                }
                parts[i] = part;
            }

            return true;
        }
    }
#endif
}
