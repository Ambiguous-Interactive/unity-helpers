// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Where an assembly's subtype tag manifest lives, what it currently says, and whether what
    /// assignment produces differs from it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately free of Unity, like <see cref="WProtoSubtypeTagPlan"/> beside it, and for the
    /// same reason: three of the four defects this file exists to prevent are decided here, and a
    /// rule that can only be exercised by launching an editor is a rule nothing exercises.
    /// <see cref="WProtoSubtypeTagAssigner"/> supplies the editor half -- <c>TypeCache</c>, the
    /// asmdef lookup and the file system -- and everything else is names, text and numbers.
    /// </para>
    /// <para>
    /// The reading half is what makes retirement possible at all. An entry names its subtype as a
    /// string, so an entry whose type has been deleted still parses, still holds its number, and
    /// still reaches the planner -- where it is retired. Filtering such an entry out (which is what
    /// resolving a <c>typeof</c> did) silently freed its number for the next subtype to take.
    /// </para>
    /// </remarks>
    public static class WProtoSubtypeTagManifestFile
    {
        /// <summary>The file each assembly's manifest is written to.</summary>
        public const string FileName = "WProtoSubtypeTags.cs";

        private const string AssetsRoot = "Assets";
        private const string RootPrefix = "global::";

        private static readonly Regex UsingPattern = new Regex(
            @"\G\s*using\s+[\w.]+\s*;",
            RegexOptions.CultureInvariant
        );

        private static readonly Regex EntryPattern = new Regex(
            @"\G\s*\[\s*assembly\s*:\s*(?:[\w.:]+\.)?WProto(Retired)?SubtypeTag(?:Attribute)?\s*"
                + @"\(\s*""([^""\\]+)""\s*,\s*typeof\s*\(\s*((?:global::)?[\w.]+)\s*\)\s*,"
                + @"\s*([0-9]+)\s*\)\s*\]",
            RegexOptions.CultureInvariant
        );

        /// <summary>
        /// The directory a predefined (asmdef-less) assembly's manifest has to live in.
        /// </summary>
        /// <param name="assemblyName">The compiled assembly's name.</param>
        /// <returns>The project-relative directory, or <c>null</c> when there is no safe one.</returns>
        /// <remarks>
        /// Unity's four predefined assemblies are compiled from four DISJOINT sets of directories,
        /// so one path cannot serve them. Writing every one of them to <c>Assets/</c> put
        /// <c>Assembly-CSharp</c> and <c>Assembly-CSharp-Editor</c> in the same file, which compiles
        /// into the runtime assembly only: the editor assembly never saw its own entries, so a
        /// tag-less editor declaration could not be repaired, and whichever assembly ran last
        /// overwrote the other's numbers.
        /// </remarks>
        public static string DirectoryForPredefinedAssembly(string assemblyName)
        {
            if (string.Equals(assemblyName, "Assembly-CSharp", StringComparison.Ordinal))
            {
                return AssetsRoot;
            }

            if (string.Equals(assemblyName, "Assembly-CSharp-Editor", StringComparison.Ordinal))
            {
                return AssetsRoot + "/Editor";
            }

            if (string.Equals(assemblyName, "Assembly-CSharp-firstpass", StringComparison.Ordinal))
            {
                return AssetsRoot + "/Plugins";
            }

            if (
                string.Equals(
                    assemblyName,
                    "Assembly-CSharp-Editor-firstpass",
                    StringComparison.Ordinal
                )
            )
            {
                return AssetsRoot + "/Plugins/Editor";
            }

            return null;
        }

        /// <summary>
        /// The unnumbered declarations that belong to assemblies the player actually contains.
        /// </summary>
        /// <param name="unnumbered">Every unnumbered declaration, by assembly name.</param>
        /// <param name="shipped">The assemblies the player contains.</param>
        /// <returns>The matching entries, ordered by assembly name; never <c>null</c>.</returns>
        /// <remarks>
        /// <para>
        /// The build gate's whole decision, kept here rather than inside the
        /// <c>IPreprocessBuildWithReport</c> because that type cannot be constructed outside a
        /// Unity build and so cannot be tested. Both directions matter and they fail in opposite
        /// ways: too narrow ships a player whose first save throws, too broad refuses every build
        /// over a declaration in an editor-only or test assembly that the player never contains.
        /// </para>
        /// </remarks>
        public static List<KeyValuePair<string, List<string>>> ShippedUnnumbered(
            IReadOnlyDictionary<string, List<string>> unnumbered,
            ICollection<string> shipped
        )
        {
            List<KeyValuePair<string, List<string>>> matching =
                new List<KeyValuePair<string, List<string>>>();
            if (unnumbered == null || shipped == null)
            {
                return matching;
            }

            foreach (
                KeyValuePair<
                    string,
                    List<string>
                > pair in unnumbered.AsValueDictionaryEnumerableRequired()
            )
            {
                if (pair.Key != null && shipped.Contains(pair.Key))
                {
                    matching.Add(pair);
                }
            }

            matching.Sort(CompareByAssemblyName);
            return matching;
        }

        /// <summary>Describes bases with more than one extending assembly in the requested project scope.</summary>
        /// <param name="owners">Extending assembly names for each assembly-qualified base identity.</param>
        /// <param name="shipped">Player assembly names, or null to survey the entire editor project.</param>
        /// <returns>Deterministically ordered replacement conflicts.</returns>
        public static List<string> ReplacementConflicts(
            IReadOnlyDictionary<string, List<string>> owners,
            ISet<string> shipped
        )
        {
            List<string> conflicts = new List<string>();
            if (owners == null)
            {
                return conflicts;
            }
            foreach (
                KeyValuePair<
                    string,
                    List<string>
                > pair in owners.AsValueDictionaryEnumerableRequired()
            )
            {
                List<string> included = new List<string>();
                if (pair.Value == null)
                {
                    continue;
                }
                foreach (string assembly in pair.Value)
                {
                    if (
                        (shipped == null || shipped.Contains(assembly))
                        && !included.Contains(assembly)
                    )
                    {
                        included.Add(assembly);
                    }
                }
                if (included.Count < 2)
                {
                    continue;
                }
                included.Sort(StringComparer.Ordinal);
                conflicts.Add(
                    "Multiple WallstopProto replacement chains for '"
                        + pair.Key
                        + "' in assemblies "
                        + string.Join(", ", included)
                        + ". Move all extensions of this base into one assembly."
                );
            }
            conflicts.Sort(StringComparer.Ordinal);
            return conflicts;
        }

        /// <summary>
        /// The shallowest directory whose <c>.asmdef</c> could take
        /// <paramref name="assemblyName"/>'s manifest directory away from it.
        /// </summary>
        /// <param name="assemblyName">The predefined assembly being placed.</param>
        /// <returns>The floor for the ancestor walk, or <c>null</c> when there is none.</returns>
        /// <remarks>
        /// <para>
        /// An <c>.asmdef</c> claims its own folder and everything under it, so the search for one
        /// has to walk upwards -- but not without limit. Unity compiles <c>Assets/Plugins</c> (and
        /// <c>Standard Assets</c>, <c>Pro Standard Assets</c>) into the firstpass assemblies in an
        /// earlier phase, so an <c>.asmdef</c> sitting at <c>Assets</c> does NOT take them. Walking
        /// past the firstpass root reported that outer <c>.asmdef</c> as the claimant and refused a
        /// firstpass manifest whose scripts still compile into the firstpass assembly.
        /// </para>
        /// <para>
        /// The two non-firstpass assemblies have no such root, so their floor is
        /// <c>Assets</c> itself.
        /// </para>
        /// </remarks>
        public static string ClaimFloorForPredefinedAssembly(string assemblyName)
        {
            if (
                string.Equals(assemblyName, "Assembly-CSharp-firstpass", StringComparison.Ordinal)
                || string.Equals(
                    assemblyName,
                    "Assembly-CSharp-Editor-firstpass",
                    StringComparison.Ordinal
                )
            )
            {
                return AssetsRoot + "/Plugins";
            }

            if (
                string.Equals(assemblyName, "Assembly-CSharp", StringComparison.Ordinal)
                || string.Equals(assemblyName, "Assembly-CSharp-Editor", StringComparison.Ordinal)
            )
            {
                return AssetsRoot;
            }

            return null;
        }

        /// <summary>
        /// Every predefined assembly this tool knows how to place a manifest for.
        /// </summary>
        /// <returns>The assembly names, in a fixed order.</returns>
        public static IReadOnlyList<string> PredefinedAssemblyNames()
        {
            return new[]
            {
                "Assembly-CSharp",
                "Assembly-CSharp-Editor",
                "Assembly-CSharp-firstpass",
                "Assembly-CSharp-Editor-firstpass",
            };
        }

        /// <summary>
        /// Which predefined assembly a project-relative asset directory compiles into.
        /// </summary>
        /// <param name="directory">The project-relative directory, using either slash.</param>
        /// <returns>The assembly name, or <c>null</c> when the directory is not under Assets.</returns>
        /// <remarks>
        /// Unity's own rule, restated so it can be checked rather than assumed: anything under
        /// <c>Plugins</c>, <c>Standard Assets</c> or <c>Pro Standard Assets</c> at the top of
        /// <c>Assets</c> is a first-pass assembly, and anything with an <c>Editor</c> directory
        /// anywhere in its path is an editor assembly. A path that does not round-trip through
        /// <see cref="DirectoryForPredefinedAssembly"/> is a manifest compiled into an assembly it
        /// does not describe, which is the defect this pair exists to make testable.
        /// </remarks>
        public static string PredefinedAssemblyForDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return null;
            }

            string[] segments = directory.SanitizePath().Trim('/').Split('/');
            if (
                segments.Length == 0
                || !string.Equals(segments[0], AssetsRoot, StringComparison.Ordinal)
            )
            {
                return null;
            }

            bool firstPass =
                1 < segments.Length
                && (
                    string.Equals(segments[1], "Plugins", StringComparison.Ordinal)
                    || string.Equals(segments[1], "Standard Assets", StringComparison.Ordinal)
                    || string.Equals(segments[1], "Pro Standard Assets", StringComparison.Ordinal)
                );

            bool editor = false;
            int segmentsLength = segments.Length;
            for (int index = 1; index < segmentsLength; ++index)
            {
                if (string.Equals(segments[index], "Editor", StringComparison.Ordinal))
                {
                    editor = true;
                    break;
                }
            }

            if (editor)
            {
                return firstPass ? "Assembly-CSharp-Editor-firstpass" : "Assembly-CSharp-Editor";
            }

            return firstPass ? "Assembly-CSharp-firstpass" : "Assembly-CSharp";
        }

        /// <summary>
        /// The <c>.asmdef</c> that would take a file written into a directory, if one would.
        /// </summary>
        /// <param name="directory">The project-relative directory, using either slash; blank directories have no owner.</param>
        /// <param name="assemblyDefinitionPaths">
        /// Every <c>.asmdef</c> path worth considering; only the ones at or above
        /// <paramref name="directory"/> can claim it, so the rest are ignored.
        /// </param>
        /// <returns>The claiming <c>.asmdef</c> path, or <c>null</c> when none claims it.</returns>
        /// <remarks>
        /// <para>
        /// Unity assigns a script to the NEAREST ancestor <c>.asmdef</c> and only falls back to a
        /// predefined assembly when there is none, so
        /// <see cref="DirectoryForPredefinedAssembly"/> naming a path is not the same as that path
        /// compiling into the assembly it names. A project with an <c>.asmdef</c> in
        /// <c>Assets/Editor</c> -- or anywhere above it -- gets a manifest compiled into THAT
        /// assembly: the generator never sees the entries, <c>WPROTO041</c> keeps firing, and every
        /// later pass reads the on-disk file as already current, so assignment never recovers.
        /// Refusing is the only outcome that stays recoverable.
        /// </para>
        /// <para>
        /// The nearest claimant wins, matching Unity, and ties inside one directory are broken in
        /// ordinal order so two runs name the same file.
        /// </para>
        /// </remarks>
        public static string AssemblyDefinitionClaiming(
            string directory,
            IReadOnlyList<string> assemblyDefinitionPaths
        )
        {
            if (string.IsNullOrWhiteSpace(directory) || assemblyDefinitionPaths == null)
            {
                return null;
            }

            string target = Normalize(directory);
            if (string.IsNullOrWhiteSpace(target))
            {
                return null;
            }

            string claimant = null;
            int deepest = -1;
            foreach (string path in assemblyDefinitionPaths.AsValueEnumerableRequired())
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                string normalized = Normalize(path);
                int separator = normalized.LastIndexOf('/');
                string owner = separator < 0 ? string.Empty : normalized.Substring(0, separator);
                if (!Claims(owner, target))
                {
                    continue;
                }

                int depth = Depth(owner);
                if (depth < deepest)
                {
                    continue;
                }

                if (depth == deepest && 0 <= string.CompareOrdinal(normalized, claimant))
                {
                    continue;
                }

                deepest = depth;
                claimant = normalized;
            }

            return claimant;
        }

        /// <summary>
        /// The message shown when an <c>.asmdef</c> owns the only directory a predefined assembly's
        /// manifest could go in.
        /// </summary>
        /// <param name="assemblyName">The predefined assembly that could not be served.</param>
        /// <param name="directory">The directory its manifest would have gone in.</param>
        /// <param name="assemblyDefinitionPath">The <c>.asmdef</c> that takes that directory.</param>
        /// <returns>The failure text, naming the offending <c>.asmdef</c> and what to do.</returns>
        public static string DescribeClaimedPredefinedDirectory(
            string assemblyName,
            string directory,
            string assemblyDefinitionPath
        )
        {
            return "The manifest for '"
                + assemblyName
                + "' can only live in '"
                + directory
                + "', but '"
                + assemblyDefinitionPath
                + "' compiles that directory into its own assembly, so the file would never be read "
                + "by '"
                + assemblyName
                + "' -- WPROTO041 would keep firing and every later pass would read the file as "
                + "already current. Nothing was written. Move '"
                + assemblyDefinitionPath
                + "' so no .asmdef sits at or above '"
                + directory
                + "', give the unnumbered types an .asmdef of their own, or add the "
                + "[assembly: WProtoSubtypeTag] entries to '"
                + assemblyName
                + "' by hand.";
        }

        /// <summary>
        /// The message shown when an assembly's manifest has nowhere safe to go.
        /// </summary>
        /// <param name="assemblyName">The assembly that could not be placed.</param>
        /// <returns>The failure text, naming what to do about it.</returns>
        public static string DescribeUnplaceableAssembly(string assemblyName)
        {
            return "Could not decide where to write the manifest for '"
                + assemblyName
                + "'. It has no .asmdef to sit beside and is not one of Unity's predefined "
                + "assemblies ("
                + string.Join(", ", (string[])PredefinedAssemblyNames())
                + "), so any path chosen for it would compile into a different assembly and its "
                + "entries would never be read. Give those types an .asmdef, or add the "
                + "[assembly: WProtoSubtypeTag] entries to that assembly by hand.";
        }

        /// <summary>
        /// The message shown when a predefined assembly's directory cannot be created.
        /// </summary>
        /// <param name="assemblyName">The assembly that could not be placed.</param>
        /// <param name="directory">The directory its manifest belongs in.</param>
        /// <param name="parent">The parent that does not exist.</param>
        /// <returns>The failure text.</returns>
        public static string DescribeMissingDirectory(
            string assemblyName,
            string directory,
            string parent
        )
        {
            return "The manifest for '"
                + assemblyName
                + "' belongs in '"
                + directory
                + "', which does not exist and cannot be created because '"
                + parent
                + "' does not exist either. Writing it anywhere else would compile it into a "
                + "different assembly, where its entries would never be read. Create '"
                + parent
                + "' first, or give those types an .asmdef.";
        }

        /// <summary>
        /// Reads the field numbers an assembly's manifest currently assigns.
        /// </summary>
        /// <param name="assembly">The compiled assembly carrying the manifest.</param>
        /// <returns>One entry per usable <c>[assembly: WProtoSubtypeTag]</c>; never <c>null</c>.</returns>
        /// <remarks>
        /// An entry naming a type that no longer exists is KEPT, which is the whole point of the
        /// string key. It reaches the planner as an existing entry with no matching declaration and
        /// is retired there. Dropping it instead freed its number, and the next subtype added took
        /// the number every payload written before the deletion still means the old type by.
        /// </remarks>
        public static List<WProtoSubtypeTagPlan.Entry> ReadAssigned(Assembly assembly)
        {
            List<WProtoSubtypeTagPlan.Entry> entries = new List<WProtoSubtypeTagPlan.Entry>();
            if (assembly == null)
            {
                return entries;
            }

            foreach (
                WProtoSubtypeTagAttribute entry in assembly.GetCustomAttributes<WProtoSubtypeTagAttribute>()
            )
            {
                if (string.IsNullOrWhiteSpace(entry.SubTypeName) || entry.BaseType == null)
                {
                    continue;
                }

                entries.Add(
                    new WProtoSubtypeTagPlan.Entry(
                        entry.SubTypeName,
                        NameOf(entry.BaseType),
                        entry.Tag
                    )
                );
            }

            return entries;
        }

        /// <summary>
        /// Reads the field numbers an assembly's manifest holds against reuse.
        /// </summary>
        /// <param name="assembly">The compiled assembly carrying the manifest.</param>
        /// <returns>One entry per usable <c>[assembly: WProtoRetiredSubtypeTag]</c>.</returns>
        public static List<WProtoSubtypeTagPlan.Entry> ReadRetired(Assembly assembly)
        {
            List<WProtoSubtypeTagPlan.Entry> entries = new List<WProtoSubtypeTagPlan.Entry>();
            if (assembly == null)
            {
                return entries;
            }

            foreach (
                WProtoRetiredSubtypeTagAttribute entry in assembly.GetCustomAttributes<WProtoRetiredSubtypeTagAttribute>()
            )
            {
                if (string.IsNullOrWhiteSpace(entry.SubTypeName) || entry.BaseType == null)
                {
                    continue;
                }

                entries.Add(
                    new WProtoSubtypeTagPlan.Entry(
                        entry.SubTypeName,
                        NameOf(entry.BaseType),
                        entry.Tag
                    )
                );
            }

            return entries;
        }

        /// <summary>
        /// The name the manifest writes, which has to be the one the generator resolves.
        /// </summary>
        /// <param name="type">The type to name.</param>
        /// <returns>The fully qualified name, with a dot before a nested type.</returns>
        /// <remarks>
        /// A nested type's reflection name spells the separator as <c>+</c>, which is neither what
        /// C# accepts in a <c>typeof</c> nor what Roslyn's <c>ToDisplayString</c> produces, and the
        /// generator compares against the latter. Generic and array shapes cannot reach here -- the
        /// generator refuses a generic subtype -- so the dot is the whole conversion.
        /// </remarks>
        public static string NameOf(Type type)
        {
            if (type == null)
            {
                return string.Empty;
            }

            string full = type.FullName;
            return string.IsNullOrWhiteSpace(full) ? type.Name : full.Replace('+', '.');
        }

        /// <summary>
        /// Whether the manifest on disk differs from what assignment produces.
        /// </summary>
        /// <param name="existingText">The file's current text, or <c>null</c> when it is absent.</param>
        /// <param name="rendered">What assignment would write.</param>
        /// <param name="empty">Whether the plan assigns and retires nothing at all.</param>
        /// <returns><c>true</c> when the file has to be rewritten.</returns>
        /// <remarks>
        /// <para>
        /// This is the whole of the idempotency guarantee, and it is a function rather than a
        /// comparison inlined into the writer so a test can run it twice. An automatic pass that
        /// answered <c>true</c> for an unchanged project would write a file, trigger a reimport, run
        /// again after the reload, and never settle. An assembly whose subtypes all write their own
        /// numbers is left with no manifest at all rather than an empty one, so adopting this
        /// package does not put a file into every project that only ever used the explicit form.
        /// </para>
        /// <para>
        /// Only the ENTRIES are compared, not the comment header. The header is documentation, and
        /// a package upgrade that reworded it would otherwise mark every manifest in the project
        /// stale -- including the ones inside read-only packages, where the rewrite cannot even be
        /// performed. Comparing what the compiler reads keeps the answer about the wire.
        /// </para>
        /// </remarks>
        public static bool NeedsWrite(string existingText, string rendered, bool empty)
        {
            if (existingText == null)
            {
                return !empty;
            }

            return !string.Equals(
                Entries(existingText),
                Entries(rendered),
                StringComparison.Ordinal
            );
        }

        /// <summary>
        /// Explains why a manifest must not be rewritten from an assembly that was not compiled from it.
        /// </summary>
        /// <param name="path">The manifest's path, for the message.</param>
        /// <param name="existingText">The file's current text, or <c>null</c> when it is absent.</param>
        /// <param name="assigned">The entries the compiled assembly assigns.</param>
        /// <param name="retired">The entries the compiled assembly holds against reuse.</param>
        /// <returns>The failure text, or <c>null</c> when the assembly has every entry of the file.</returns>
        /// <remarks>
        /// Assignment plans from the compiled assembly. An entry that only the file has, such as one
        /// just pulled from version control, would be dropped and its number given to another type.
        /// </remarks>
        internal static string DescribeUncompiled(
            string path,
            string existingText,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> assigned,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> retired
        )
        {
            string text = Entries(existingText);
            int position = 0;
            for (
                Match import = UsingPattern.Match(text);
                import.Success;
                import = import.NextMatch()
            )
            {
                position = import.Index + import.Length;
            }

            int entriesStart = position;
            for (
                Match entry = EntryPattern.Match(text, position);
                entry.Success;
                entry = entry.NextMatch()
            )
            {
                position = entry.Index + entry.Length;
                string subType = entry.Groups[2].Value;
                string tag = entry.Groups[4].Value;
                if (
                    !int.TryParse(
                        tag,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int number
                    )
                    || !Contains(
                        entry.Groups[1].Success ? retired : assigned,
                        subType,
                        entry.Groups[3].Value,
                        number,
                        assigned,
                        retired
                    )
                )
                {
                    return DescribeConflict(path, text, entriesStart, assigned, retired)
                        ?? "'"
                            + path
                            + "' gives field number "
                            + tag
                            + " to '"
                            + subType
                            + "', but the compiled assembly does not have that entry. Nothing was written, "
                            + "because the number could then be given to another type. Let Unity compile the "
                            + "file, then assign again.";
                }
            }

            string rest = text.Substring(position).Trim();
            if (rest.Length == 0)
            {
                return null;
            }

            int lineEnd = rest.IndexOf('\n');
            return "'"
                + path
                + "' cannot be read as subtype tag entries at '"
                + (lineEnd < 0 ? rest : rest.Substring(0, lineEnd))
                + "'. Nothing was written, because its numbers could be lost. Repair the file, let Unity "
                + "compile it, then assign again.";
        }

        /// <summary>
        /// Names two entries that Unity cannot compile together, which a merge can leave behind.
        /// </summary>
        private static string DescribeConflict(
            string path,
            string text,
            int entriesStart,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledAssigned,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledRetired
        )
        {
            int entryCount = 0;
            for (
                Match entry = EntryPattern.Match(text, entriesStart);
                entry.Success;
                entry = entry.NextMatch()
            )
            {
                ++entryCount;
            }

            using PooledArray<WProtoSubtypeTagPlan.Entry> assignedLease =
                SystemArrayPool<WProtoSubtypeTagPlan.Entry>.Get(
                    entryCount,
                    out WProtoSubtypeTagPlan.Entry[] assigned
                );
            using PooledArray<WProtoSubtypeTagPlan.Entry> retiredLease =
                SystemArrayPool<WProtoSubtypeTagPlan.Entry>.Get(
                    entryCount,
                    out WProtoSubtypeTagPlan.Entry[] retired
                );
            int assignedCount = 0;
            int retiredCount = 0;

            bool SameBase(string left, string right)
            {
                return IsBase(left, right, compiledAssigned, compiledRetired)
                    || IsBase(right, left, compiledAssigned, compiledRetired);
            }

            for (
                Match entry = EntryPattern.Match(text, entriesStart);
                entry.Success;
                entry = entry.NextMatch()
            )
            {
                if (
                    int.TryParse(
                        entry.Groups[4].Value,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int number
                    )
                )
                {
                    WProtoSubtypeTagPlan.Entry parsed = new WProtoSubtypeTagPlan.Entry(
                        entry.Groups[2].Value,
                        entry.Groups[3].Value,
                        number
                    );
                    if (entry.Groups[1].Success)
                    {
                        retired[retiredCount++] = parsed;
                    }
                    else
                    {
                        assigned[assignedCount++] = parsed;
                    }
                }
            }

            for (int index = 0; index < assignedCount; ++index)
            {
                WProtoSubtypeTagPlan.Entry entry = assigned[index];
                for (int earlier = 0; earlier < index; ++earlier)
                {
                    WProtoSubtypeTagPlan.Entry other = assigned[earlier];
                    if (
                        SameBase(entry.BaseTypeName, other.BaseTypeName)
                        && (
                            entry.Tag == other.Tag
                            || string.Equals(
                                entry.SubTypeName,
                                other.SubTypeName,
                                StringComparison.Ordinal
                            )
                        )
                    )
                    {
                        return DescribeConflict(path, other, entry);
                    }
                }

                for (int position = 0; position < retiredCount; ++position)
                {
                    WProtoSubtypeTagPlan.Entry other = retired[position];
                    if (
                        entry.Tag == other.Tag
                        && SameBase(entry.BaseTypeName, other.BaseTypeName)
                        && !string.Equals(
                            entry.SubTypeName,
                            other.SubTypeName,
                            StringComparison.Ordinal
                        )
                    )
                    {
                        return DescribeConflict(path, other, entry);
                    }
                }
            }

            return null;
        }

        private static string DescribeConflict(
            string path,
            WProtoSubtypeTagPlan.Entry first,
            WProtoSubtypeTagPlan.Entry second
        )
        {
            return "'"
                + path
                + "' has two entries on '"
                + first.BaseTypeName
                + "' that Unity cannot compile together: '"
                + first.SubTypeName
                + "' with "
                + first.Tag.ToString(CultureInfo.InvariantCulture)
                + " and '"
                + second.SubTypeName
                + "' with "
                + second.Tag.ToString(CultureInfo.InvariantCulture)
                + ". Nothing was written. Remove the entry whose number is in no shipped build or save, "
                + "let Unity compile the file, then assign again.";
        }

        // A name without global:: can use a using directive, unless a base has that short name.
        private static bool IsBase(
            string writtenName,
            string fullName,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledAssigned,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledRetired
        )
        {
            string written = WithoutRootPrefix(writtenName);
            return string.Equals(written, WithoutRootPrefix(fullName), StringComparison.Ordinal)
                || (
                    written.Length == writtenName.Length
                    && fullName.EndsWith("." + writtenName, StringComparison.Ordinal)
                    && !HasBase(compiledAssigned, writtenName)
                    && !HasBase(compiledRetired, writtenName)
                );
        }

        private static string WithoutRootPrefix(string name)
        {
            return name.StartsWith(RootPrefix, StringComparison.Ordinal)
                ? name.Substring(RootPrefix.Length)
                : name;
        }

        private static bool HasBase(
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> entries,
            string baseType
        )
        {
            foreach (WProtoSubtypeTagPlan.Entry entry in entries.AsValueEnumerableRequired())
            {
                if (string.Equals(entry.BaseTypeName, baseType, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Contains(
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> entries,
            string subType,
            string baseType,
            int tag,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledAssigned,
            IReadOnlyList<WProtoSubtypeTagPlan.Entry> compiledRetired
        )
        {
            foreach (WProtoSubtypeTagPlan.Entry entry in entries.AsValueEnumerableRequired())
            {
                if (
                    entry.Tag == tag
                    && string.Equals(entry.SubTypeName, subType, StringComparison.Ordinal)
                    && IsBase(baseType, entry.BaseTypeName, compiledAssigned, compiledRetired)
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static int CompareByAssemblyName(
            KeyValuePair<string, List<string>> left,
            KeyValuePair<string, List<string>> right
        )
        {
            return string.CompareOrdinal(left.Key, right.Key);
        }

        /// <summary>
        /// A manifest reduced to the lines the compiler reads.
        /// </summary>
        /// <param name="text">The manifest text, or <c>null</c>.</param>
        /// <returns>The non-blank, non-comment lines, trimmed and newline separated.</returns>
        private static string Entries(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            List<string> lines = new List<string>();
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                lines.Add(trimmed);
            }

            return string.Join("\n", lines.ToArray());
        }

        private static string Normalize(string path)
        {
            return path.SanitizePath().TrimEnd('/');
        }

        private static bool Claims(string ownerDirectory, string targetDirectory)
        {
            if (string.IsNullOrWhiteSpace(ownerDirectory))
            {
                return false;
            }

            if (string.Equals(ownerDirectory, targetDirectory, StringComparison.Ordinal))
            {
                return true;
            }

            return targetDirectory.StartsWith(ownerDirectory + "/", StringComparison.Ordinal);
        }

        private static int Depth(string directory)
        {
            int depth = 0;
            foreach (char character in directory)
            {
                if (character == '/')
                {
                    ++depth;
                }
            }

            return depth;
        }
    }
}
