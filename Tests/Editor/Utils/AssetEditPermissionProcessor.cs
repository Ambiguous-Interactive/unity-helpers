// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;

    /// <summary>Stands in for version control on one fixture-owned asset path.</summary>
    public sealed class AssetEditPermissionProcessor : AssetModificationProcessor
    {
        internal static string LockedPath { get; set; }

        internal static bool AllowCheckout { get; set; }

        internal static int CheckoutRequests { get; private set; }

        internal static void Reset()
        {
            LockedPath = null;
            AllowCheckout = false;
            CheckoutRequests = 0;
        }

        private static bool IsOpenForEdit(
            string[] paths,
            List<string> outNotEditablePaths,
            StatusQueryOptions statusQueryOptions
        )
        {
            return !ReportLocked(paths, outNotEditablePaths);
        }

        private static bool MakeEditable(
            string[] paths,
            string prompt,
            List<string> outNotEditablePaths
        )
        {
            if (Array.IndexOf(paths, LockedPath) < 0)
            {
                return true;
            }
            ++CheckoutRequests;
            if (AllowCheckout)
            {
                LockedPath = null;
                return true;
            }
            return !ReportLocked(paths, outNotEditablePaths);
        }

        private static bool ReportLocked(string[] paths, List<string> outNotEditablePaths)
        {
            if (LockedPath == null || Array.IndexOf(paths, LockedPath) < 0)
            {
                return false;
            }
            outNotEditablePaths?.Add(LockedPath);
            return true;
        }
    }
#endif
}
