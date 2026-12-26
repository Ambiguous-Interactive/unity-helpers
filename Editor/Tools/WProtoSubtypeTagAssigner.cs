// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Assigns and commits the field numbers that <c>[WProtoSubtype(typeof(Base))]</c> declarations
    /// take, one manifest file per assembly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Assignment is an editor act rather than a generator one. A generator runs in memory, on every
    /// keystroke, over whichever compilation the IDE happens to be holding, so a number it chose
    /// would depend on what it could see at that moment -- and a field number that moves is saved
    /// data that reads back as the wrong type. The number is therefore decided once, written to a
    /// committed file, and never recomputed.
    /// </para>
    /// <para>
    /// It is not, however, something the developer has to remember. <see cref="WProtoSubtypeTagAutoAssign"/>
    /// runs this after every assembly reload that finds a declaration with no number, so the whole
    /// interaction is "add the attribute, let it recompile". The menu item and the two command-line
    /// entry points remain for a project that wants the act to be explicit, and for CI.
    /// </para>
    /// <para>
    /// Discovery is <see cref="TypeCache"/>, Unity's own index, rather than a scan of every loaded
    /// assembly: it answers the question directly and is what the editor already maintains. It can
    /// only see types in assemblies that COMPILED, which is why an unnumbered subtype is a warning
    /// in the editor rather than an error -- an error would fail the assembly and hide the very type
    /// that has to be numbered.
    /// </para>
    /// <para>
    /// Undo policy: Tier C. This writes one C# file per affected assembly and triggers a script
    /// reimport. Neither is reversible through Unity's undo system; the file is source under version
    /// control, and the diff is the intended review surface.
    /// </para>
    /// </remarks>
    public static class WProtoSubtypeTagAssigner
    {
        /// <summary>The file each assembly's manifest is written to.</summary>
        public const string ManifestFileName = WProtoSubtypeTagManifestFile.FileName;

        private const string MenuPath =
            "Tools/Wallstop Studios/Unity Helpers/Assign WallstopProto Subtype Tags";

        private const string AssetsRoot = "Assets";

        /// <summary>
        /// Assigns any missing field numbers and rewrites the manifests that changed.
        /// </summary>
        /// <remarks>
        /// Reports through the console rather than a dialog, so the same call is usable from
        /// <c>-executeMethod</c>.
        /// </remarks>
        [MenuItem(MenuPath)]
        public static void AssignFromMenu()
        {
            Report report = Run(true);
            Debug.Log(report.Describe("Assigned"));
        }

        /// <summary>
        /// Assigns any missing field numbers and rewrites the manifests that changed, then exits.
        /// </summary>
        /// <remarks>
        /// The headless entry point: <c>-batchmode -quit</c> is not used, because this exits itself
        /// with a status a build step can branch on.
        /// </remarks>
        public static void AssignFromCommandLine()
        {
            Report report = Run(true);
            Debug.Log(report.Describe("Assigned"));
            EditorApplication.Exit(report.Failed ? 1 : 0);
        }

        /// <summary>
        /// Reports whether every manifest is already what assignment would produce, without writing.
        /// </summary>
        /// <remarks>
        /// The drift gate. A manifest that is out of date is a build that cannot compile on the next
        /// machine to check it out, so CI wants that as a failure rather than as a silent rewrite.
        /// </remarks>
        public static void VerifyFromCommandLine()
        {
            Report report = Run(false);
            Debug.Log(report.Describe("Would rewrite"));
            EditorApplication.Exit(report.Failed || 0 < report.Changed.Count ? 1 : 0);
        }

        /// <summary>
        /// Computes every assembly's manifest and optionally writes the ones that differ.
        /// </summary>
        /// <param name="write">Whether to write the files, or only to compare.</param>
        /// <returns>What changed, what was left alone, and anything that went wrong.</returns>
        /// <remarks>
        /// The explicit run: somebody asked for it, so the survey is taken at its word and a
        /// manifest entry with no declaration is a deletion.
        /// </remarks>
        public static Report Run(bool write)
        {
            return Run(write, WProtoSubtypeTagDiscovery.Complete);
        }

        /// <summary>
        /// Computes every assembly's manifest and optionally writes the ones that differ.
        /// </summary>
        /// <param name="write">Whether to write the files, or only to compare.</param>
        /// <param name="discovery">
        /// How much of each assembly this run can promise it saw. The automatic pass passes
        /// <see cref="WProtoSubtypeTagDiscovery.Partial"/>.
        /// </param>
        /// <returns>What changed, what was left alone, and anything that went wrong.</returns>
        /// <remarks>
        /// <para>
        /// One value decides both halves of the unattended policy, which is the whole point of it
        /// being one value. A <see cref="WProtoSubtypeTagDiscovery.Partial"/> run writes only where
        /// a number is actually missing -- drift, such as a subtype whose number moved into its own
        /// attribute, is a wire-neutral rewrite that belongs in a diff somebody asked for -- AND
        /// plans conservatively, keeping an entry whose declaration it cannot see. Gating only the
        /// write left the plan itself full of retirements for
        /// <c>#if !UNITY_EDITOR</c> subtypes, which the first unrelated assignment then committed.
        /// </para>
        /// </remarks>
        public static Report Run(bool write, WProtoSubtypeTagDiscovery discovery)
        {
            bool unattended = discovery == WProtoSubtypeTagDiscovery.Partial;
            Report report = new Report();
            Dictionary<Assembly, Inventory> byAssembly = Collect(report);
            foreach (KeyValuePair<Assembly, Inventory> pair in byAssembly)
            {
                foreach (Type baseType in pair.Value.Bases)
                {
                    if (baseType.Assembly == pair.Key)
                    {
                        continue;
                    }
                    string identity = baseType.AssemblyQualifiedName;
                    if (!report.ReplacementOwners.TryGetValue(identity, out List<string> owners))
                    {
                        owners = new List<string>();
                        report.ReplacementOwners.Add(identity, owners);
                    }
                    owners.Add(pair.Key.GetName().Name);
                }
            }
            report.Failures.AddRange(
                WProtoSubtypeTagManifestFile.ReplacementConflicts(report.ReplacementOwners, null)
            );
            bool refuseWrites = report.Failed;
            List<string> ordered = new List<string>();
            Dictionary<string, Assembly> assemblies = new Dictionary<string, Assembly>(
                StringComparer.Ordinal
            );

            foreach (KeyValuePair<Assembly, Inventory> pair in byAssembly)
            {
                string name = pair.Key.GetName().Name;
                if (assemblies.ContainsKey(name))
                {
                    continue;
                }

                assemblies[name] = pair.Key;
                ordered.Add(name);
            }

            // Stable assembly ordering makes reports comparable across machines.
            ordered.Sort(StringComparer.Ordinal);

            foreach (string name in ordered)
            {
                if (
                    !assemblies.TryGetValue(name, out Assembly assembly)
                    || !byAssembly.TryGetValue(assembly, out Inventory inventory)
                )
                {
                    continue;
                }

                List<WProtoSubtypeTagPlan.Entry> assigned =
                    WProtoSubtypeTagManifestFile.ReadAssigned(assembly);
                List<WProtoSubtypeTagPlan.Entry> retired = WProtoSubtypeTagManifestFile.ReadRetired(
                    assembly
                );
                WProtoSubtypeTagPlan plan = WProtoSubtypeTagPlan.Create(
                    inventory.Declarations,
                    inventory.Reserved,
                    assigned,
                    retired,
                    discovery
                );

                if (0 < plan.FreshlyAssigned.Count)
                {
                    List<string> unnumbered = new List<string>();
                    foreach (
                        WProtoSubtypeTagPlan.Entry entry in plan.FreshlyAssigned.AsValueEnumerableRequired()
                    )
                    {
                        unnumbered.Add(entry.SubTypeName + " on " + entry.BaseTypeName);
                    }

                    report.Unnumbered[name] = unnumbered;
                }

                string directory = DirectoryFor(name, !plan.IsEmpty, report);
                if (directory == null)
                {
                    continue;
                }

                string path = directory + "/" + ManifestFileName;
                string rendered = plan.Render(name);
                string existing = ReadIfPresent(path, out string unreadable);
                if (
                    unreadable == null
                    && !WProtoSubtypeTagManifestFile.NeedsWrite(existing, rendered, plan.IsEmpty)
                )
                {
                    report.Unchanged.Add(name);
                    continue;
                }

                report.Changed.Add(name);
                if (!write || refuseWrites || (unattended && plan.FreshlyAssigned.Count == 0))
                {
                    continue;
                }

                string failure = unreadable
                    ?? WProtoSubtypeTagManifestFile.DescribeUncompiled(
                        path,
                        existing,
                        assigned,
                        retired
                    )
                    ?? Write(path, rendered);
                if (failure == null)
                {
                    report.Written.Add(path);
                }
                else
                {
                    report.Failures.Add(failure);
                }
            }

            if (write && 0 < report.Written.Count)
            {
                AssetDatabase.Refresh();
            }

            return report;
        }

        /// <summary>
        /// Whether a type is serialized by WallstopProto: it says so, or it inherits it.
        /// </summary>
        /// <param name="type">The type to classify.</param>
        /// <returns><c>true</c> when the generator will generate a formatter for it.</returns>
        /// <remarks>
        /// The reflection mirror of <c>SubtypeMap.IsSerializedContract</c>, and it has to agree with
        /// it exactly: this decides which types get a committed number, and that one decides which
        /// types demand one. A type this misses sits at <c>WPROTO041</c> with nothing able to clear
        /// it.
        /// </remarks>
        internal static bool IsSerializedContract(Type type)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                if (current.IsDefined(typeof(WProtoNotSerializedAttribute), false))
                {
                    return false;
                }

                if (current.IsDefined(typeof(WProtoContractAttribute), false))
                {
                    return true;
                }

                if (current.BaseType == null || !CanCarrySubtype(current.BaseType, current))
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether a base could hold this subtype in its dispatch chain at all.
        /// </summary>
        /// <param name="baseType">The candidate base.</param>
        /// <param name="subType">The type that derives from it.</param>
        /// <returns><c>true</c> when the relationship is structurally expressible.</returns>
        /// <remarks>
        /// <para>
        /// The reflection mirror of <c>SubtypeMap.CanCarrySubtype</c>: a generic type on either end
        /// is as many types as it has closures and one field number cannot identify it. An external
        /// base additionally needs a generated extension body.
        /// </para>
        /// <para>
        /// <b><see cref="Type.IsGenericType"/>, not <see cref="Type.IsGenericTypeDefinition"/>.</b>
        /// A CLOSED construction such as <c>Cache&lt;List&lt;float&gt;&gt;</c> is neither an open
        /// definition nor does it contain generic parameters, so the narrower pair let it through
        /// while the generator -- which asks whether the ORIGINAL definition declares any -- refused
        /// it. The pair was then inventoried, and <c>NameOf</c> writes a CLR <c>FullName</c>
        /// carrying backticks and <c>[[...]]</c> into a <c>typeof(...)</c>, which does not compile:
        /// an automatic pass would have written a manifest that broke the project after a reload.
        /// <c>SerializableDictionary.Cache&lt;T&gt;</c> is exactly this shape and this repository
        /// already derives from one.
        /// </para>
        /// <para>
        /// Conservative in one direction, deliberately: a type nested inside a generic reports
        /// <see cref="Type.IsGenericType"/> because it carries the enclosing arguments, while the
        /// generator counts only the parameters the type itself declares. That costs nothing --
        /// <c>WPROTO009</c> refuses a contract nested inside a generic type, so the generator would
        /// never honour a number for one either.
        /// </para>
        /// </remarks>
        internal static bool CanCarrySubtype(Type baseType, Type subType)
        {
            return subType.BaseType == baseType
                && !baseType.IsGenericType
                && !subType.IsGenericType
                && (
                    baseType.Assembly == subType.Assembly
                    || baseType
                        .GetNestedType(WProtoGeneratedNames.Formatter, BindingFlags.Public)
                        ?.GetMethod(WProtoGeneratedNames.ReadWithSubtypes) != null
                );
        }

        /// <summary>Reads a manifest.</summary>
        /// <param name="path">Where it is.</param>
        /// <param name="failure">Why a file that is there could not be read, or <c>null</c>.</param>
        /// <returns>The text, or <c>null</c> when it is absent or could not be read.</returns>
        internal static string ReadIfPresent(string path, out string failure)
        {
            try
            {
                string text = File.ReadAllText(path);
                failure = null;
                return text;
            }
            catch (Exception error)
                when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                failure = null;
                return null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failure =
                    "Could not read '" + path + "', so it was not rewritten: " + error.Message;
                return null;
            }
        }

        /// <summary>
        /// Whether a base already names this subtype in a <c>[WProtoInclude]</c>.
        /// </summary>
        /// <param name="baseType">The contract to read.</param>
        /// <param name="subType">The subtype to look for.</param>
        /// <returns><c>true</c> when the base carries the number itself.</returns>
        /// <remarks>
        /// An include's number lives on the base, not in the manifest, so inventorying such a pair
        /// would mint a second number for one type.
        /// </remarks>
        private static bool DeclaresInclude(Type baseType, Type subType)
        {
            foreach (
                WProtoIncludeAttribute include in baseType.GetCustomAttributes<WProtoIncludeAttribute>(
                    false
                )
            )
            {
                if (include.KnownType == subType)
                {
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<Assembly, Inventory> Collect(Report report)
        {
            Dictionary<Assembly, Inventory> byAssembly = new Dictionary<Assembly, Inventory>();

            foreach (Type subType in TypeCache.GetTypesWithAttribute<WProtoSubtypeAttribute>())
            {
                if (subType == null || subType.IsGenericTypeDefinition)
                {
                    continue;
                }

                foreach (
                    WProtoSubtypeAttribute declaration in subType.GetCustomAttributes<WProtoSubtypeAttribute>(
                        false
                    )
                )
                {
                    Type baseType = declaration.BaseType;
                    if (baseType == null || !CanCarrySubtype(baseType, subType))
                    {
                        continue;
                    }

                    Inventory inventory = InventoryFor(byAssembly, subType.Assembly);
                    inventory.Declarations.Add(
                        new WProtoSubtypeTagPlan.Declaration(
                            WProtoSubtypeTagManifestFile.NameOf(subType),
                            WProtoSubtypeTagManifestFile.NameOf(baseType),
                            declaration.HasTag,
                            declaration.Tag
                        )
                    );

                    if (inventory.Bases.Add(baseType))
                    {
                        AddReserved(inventory, baseType, report);
                    }
                }
            }

            // Inventory transitive implicit subtypes too; deduplicate descendants reached through multiple contract ancestors.
            HashSet<Type> inventoried = new HashSet<Type>();
            foreach (Type contract in TypeCache.GetTypesWithAttribute<WProtoContractAttribute>())
            {
                if (contract == null || contract.IsGenericTypeDefinition)
                {
                    continue;
                }

                foreach (Type subType in TypeCache.GetTypesDerivedFrom(contract))
                {
                    if (subType == null || !inventoried.Add(subType))
                    {
                        continue;
                    }

                    Type baseType = subType.BaseType;
                    if (
                        baseType == null
                        || !IsSerializedContract(subType)
                        || !IsSerializedContract(baseType)
                        || !CanCarrySubtype(baseType, subType)
                    )
                    {
                        continue;
                    }

                    // Explicit declarations already have numbers; a second entry would claim another tag.
                    if (
                        subType.IsDefined(typeof(WProtoSubtypeAttribute), false)
                        || DeclaresInclude(baseType, subType)
                    )
                    {
                        continue;
                    }

                    Inventory inherited = InventoryFor(byAssembly, subType.Assembly);
                    inherited.Declarations.Add(
                        new WProtoSubtypeTagPlan.Declaration(
                            WProtoSubtypeTagManifestFile.NameOf(subType),
                            WProtoSubtypeTagManifestFile.NameOf(baseType),
                            false,
                            0
                        )
                    );

                    if (inherited.Bases.Add(baseType))
                    {
                        AddReserved(inherited, baseType, report);
                    }
                }
            }

            // Visit assemblies with orphan-only manifests so unused numbers remain retired.
#if UNITY_6000_6_OR_NEWER
            IReadOnlyList<Assembly> loadedAssemblies =
                UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies();
#else
            IReadOnlyList<Assembly> loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
#endif
            foreach (Assembly assembly in loadedAssemblies.AsValueEnumerableRequired())
            {
                if (assembly.IsDynamic || byAssembly.ContainsKey(assembly))
                {
                    continue;
                }

                if (0 < WProtoSubtypeTagManifestFile.ReadAssigned(assembly).Count)
                {
                    InventoryFor(byAssembly, assembly);
                }
            }

            return byAssembly;
        }

        /// <summary>
        /// Records every field number the base itself already spends.
        /// </summary>
        /// <remarks>
        /// A subtype's include shares the base's field-number space with the base's own members and
        /// with any <c>[WProtoInclude]</c> the base declares, so a number picked without consulting
        /// both is a <c>WPROTO039</c> or <c>WPROTO040</c> the developer would have to resolve by
        /// hand -- which is the thing this tool exists to remove.
        /// </remarks>
        private static void AddReserved(Inventory inventory, Type baseType, Report report)
        {
            string baseName = WProtoSubtypeTagManifestFile.NameOf(baseType);

            try
            {
                foreach (
                    WProtoSubtypeTagPlan.Entry held in WProtoSubtypeTagManifestFile.ReadAssigned(
                        baseType.Assembly
                    )
                )
                {
                    if (string.Equals(held.BaseTypeName, baseName, System.StringComparison.Ordinal))
                    {
                        inventory.Reserved.Add(held);
                    }
                }
                foreach (
                    WProtoSubtypeTagPlan.Entry held in WProtoSubtypeTagManifestFile.ReadRetired(
                        baseType.Assembly
                    )
                )
                {
                    if (string.Equals(held.BaseTypeName, baseName, System.StringComparison.Ordinal))
                    {
                        inventory.Reserved.Add(held);
                    }
                }
                Type formatter = baseType.GetNestedType(
                    WProtoGeneratedNames.Formatter,
                    BindingFlags.Public
                );
                if (formatter != null)
                {
                    foreach (
                        WProtoDispatchFieldAttribute field in formatter.GetCustomAttributes<WProtoDispatchFieldAttribute>(
                            false
                        )
                    )
                    {
                        inventory.Reserved.Add(
                            new WProtoSubtypeTagPlan.Entry(field.Owner, baseName, field.Tag)
                        );
                    }
                }
                foreach (
                    WProtoIncludeAttribute include in baseType.GetCustomAttributes<WProtoIncludeAttribute>(
                        false
                    )
                )
                {
                    inventory.Reserved.Add(
                        new WProtoSubtypeTagPlan.Entry(
                            include.KnownType == null
                                ? "?"
                                : WProtoSubtypeTagManifestFile.NameOf(include.KnownType),
                            baseName,
                            include.Tag
                        )
                    );
                }

                // Reserved tags are unavailable too; reassigning one would make the next compilation fail.
                foreach (
                    WProtoReservedAttribute held in baseType.GetCustomAttributes<WProtoReservedAttribute>(
                        false
                    )
                )
                {
                    foreach (int fieldNumber in held.FieldNumbers.AsValueEnumerableRequired())
                    {
                        inventory.Reserved.Add(
                            new WProtoSubtypeTagPlan.Entry(
                                "[WProtoReserved]",
                                baseName,
                                fieldNumber
                            )
                        );
                    }
                }

                const BindingFlags Declared =
                    BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly;

                foreach (MemberInfo member in baseType.GetMembers(Declared))
                {
                    WProtoMemberAttribute annotated =
                        member.GetCustomAttribute<WProtoMemberAttribute>(false);
                    if (annotated != null)
                    {
                        inventory.Reserved.Add(
                            new WProtoSubtypeTagPlan.Entry(member.Name, baseName, annotated.Tag)
                        );
                    }
                }
            }
            catch (Exception error)
            {
                // Unreadable member metadata makes occupied numbers unknown; do not assign around an assumed empty set.
                report.Failures.Add(
                    "Could not read the field numbers '"
                        + baseName
                        + "' already uses ("
                        + error.GetType().Name
                        + "), so a number assigned against it may collide."
                );
            }
        }

        private static Inventory InventoryFor(
            Dictionary<Assembly, Inventory> byAssembly,
            Assembly assembly
        )
        {
            if (!byAssembly.TryGetValue(assembly, out Inventory inventory))
            {
                inventory = new Inventory();
                byAssembly[assembly] = inventory;
            }

            return inventory;
        }

        /// <summary>
        /// The directory an assembly's manifest belongs in, creating it when that is safe.
        /// </summary>
        /// <param name="assemblyName">The compiled assembly's name.</param>
        /// <param name="hasEntriesToPlace">
        /// Whether this assembly's plan holds any entry at all. An assembly whose subtypes all
        /// write their own numbers needs no manifest, so a directory nothing can be written to is
        /// not yet anybody's problem and saying so would be noise.
        /// </param>
        /// <param name="report">Receives an actionable failure when there is no safe directory.</param>
        /// <returns>The directory, or <c>null</c> when the manifest cannot be placed.</returns>
        /// <remarks>
        /// A manifest is only read by the assembly it is compiled into, so a path chosen "close
        /// enough" is a file that compiles somewhere else and does nothing. Failing loudly is
        /// therefore the correct outcome for an assembly whose home cannot be established, and
        /// silently falling back to <c>Assets/</c> is not.
        /// </remarks>
        private static string DirectoryFor(
            string assemblyName,
            bool hasEntriesToPlace,
            Report report
        )
        {
            string definition =
                UnityEditor.Compilation.CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(
                    assemblyName
                );

            if (!string.IsNullOrWhiteSpace(definition))
            {
                string beside = Path.GetDirectoryName(definition);
                if (string.IsNullOrWhiteSpace(beside))
                {
                    report.Failures.Add(
                        WProtoSubtypeTagManifestFile.DescribeUnplaceableAssembly(assemblyName)
                    );
                    return null;
                }

                return beside.SanitizePath();
            }

            string predefined = WProtoSubtypeTagManifestFile.DirectoryForPredefinedAssembly(
                assemblyName
            );
            if (predefined == null)
            {
                report.Failures.Add(
                    WProtoSubtypeTagManifestFile.DescribeUnplaceableAssembly(assemblyName)
                );
                return null;
            }

            string claimant = WProtoSubtypeTagManifestFile.AssemblyDefinitionClaiming(
                predefined,
                AssemblyDefinitionsAtOrAbove(
                    predefined,
                    WProtoSubtypeTagManifestFile.ClaimFloorForPredefinedAssembly(assemblyName)
                )
            );
            if (claimant != null)
            {
                if (hasEntriesToPlace)
                {
                    report.Failures.Add(
                        WProtoSubtypeTagManifestFile.DescribeClaimedPredefinedDirectory(
                            assemblyName,
                            predefined,
                            claimant
                        )
                    );
                }

                return null;
            }

            if (Directory.Exists(predefined))
            {
                return predefined;
            }

            string parent = Path.GetDirectoryName(predefined);
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
            {
                report.Failures.Add(
                    WProtoSubtypeTagManifestFile.DescribeMissingDirectory(
                        assemblyName,
                        predefined,
                        string.IsNullOrWhiteSpace(parent) ? predefined : parent
                    )
                );
                return null;
            }

            try
            {
                Directory.CreateDirectory(predefined);
                return predefined;
            }
            catch (Exception error)
            {
                report.Failures.Add(
                    "Could not create '" + predefined + "': " + error.Message + "."
                );
                return null;
            }
        }

        /// <summary>
        /// Every <c>.asmdef</c> sitting at or above a directory, down to <c>Assets</c>.
        /// </summary>
        /// <param name="directory">The project-relative directory a manifest would go in.</param>
        /// <returns>The paths, in a fixed order; empty when nothing claims the directory.</returns>
        /// <remarks>
        /// Only the ancestors are read, because only an ancestor can take the file: Unity binds a
        /// script to its nearest ancestor <c>.asmdef</c>. Walking them is also what keeps this off
        /// the asset database, which the automatic pass runs too early to consult.
        /// </remarks>
        private static List<string> AssemblyDefinitionsAtOrAbove(string directory, string floor)
        {
            List<string> paths = new List<string>();
            string stopAt = string.IsNullOrWhiteSpace(floor) ? AssetsRoot : floor;
            string current = directory;
            while (!string.IsNullOrWhiteSpace(current))
            {
                try
                {
                    if (Directory.Exists(current))
                    {
                        foreach (
                            string path in Directory.GetFiles(
                                current,
                                "*.asmdef",
                                SearchOption.TopDirectoryOnly
                            )
                        )
                        {
                            paths.Add(path.SanitizePath());
                        }
                    }
                }
                catch (Exception)
                {
                    /*
                        An unreadable directory cannot be shown to be free of an .asmdef, but it also
                        cannot be shown to hold one; the write below reports its own failure.
                    */
                }

                // Firstpass roots compile separately, so an asmdef above that boundary does not own them.
                if (string.Equals(current, stopAt, StringComparison.Ordinal))
                {
                    break;
                }

                string parent = Path.GetDirectoryName(current);
                current = string.IsNullOrWhiteSpace(parent) ? null : parent.SanitizePath();
            }

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        /// <summary>
        /// Writes one manifest.
        /// </summary>
        /// <param name="path">Where it goes.</param>
        /// <param name="rendered">What it says.</param>
        /// <returns><c>null</c> on success, or the failure to report.</returns>
        private static string Write(string path, string rendered)
        {
            if (DurableFile.TryWriteAllText(path, rendered, out Exception error))
            {
                return null;
            }

            return "Could not write '" + path + "': " + error.Message;
        }

        /// <summary>
        /// What one assembly contributes to its own manifest.
        /// </summary>
        private sealed class Inventory
        {
            /// <summary>Every subtype declaration the assembly makes.</summary>
            internal List<WProtoSubtypeTagPlan.Declaration> Declarations { get; } =
                new List<WProtoSubtypeTagPlan.Declaration>();

            /// <summary>Field numbers the bases already spend.</summary>
            internal List<WProtoSubtypeTagPlan.Entry> Reserved { get; } =
                new List<WProtoSubtypeTagPlan.Entry>();

            /// <summary>The bases already surveyed, so each is read once.</summary>
            internal HashSet<Type> Bases { get; } = new HashSet<Type>();
        }

        /// <summary>
        /// The outcome of one assignment run.
        /// </summary>
        public sealed class Report
        {
            /// <summary>Assemblies whose manifest already matched.</summary>
            public List<string> Unchanged { get; } = new List<string>();

            /// <summary>Assemblies whose manifest differs from what assignment produces.</summary>
            public List<string> Changed { get; } = new List<string>();

            /// <summary>Manifest paths actually rewritten.</summary>
            public List<string> Written { get; } = new List<string>();

            /// <summary>Anything that stopped a manifest being produced.</summary>
            public List<string> Failures { get; } = new List<string>();

            /// <summary>
            /// Per assembly, the declarations that had no number before this run.
            /// </summary>
            /// <remarks>
            /// Exactly what <c>WPROTO041</c> reports, in the same order, so a build gate can name
            /// the types rather than telling the developer to go and look.
            /// </remarks>
            public Dictionary<string, List<string>> Unnumbered { get; } =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            /// <summary>Assemblies replacing each external base, keyed by its assembly-qualified identity.</summary>
            public Dictionary<string, List<string>> ReplacementOwners { get; } =
                new Dictionary<string, List<string>>(StringComparer.Ordinal);

            /// <summary>Whether anything went wrong.</summary>
            public bool Failed => 0 < Failures.Count;

            /// <summary>
            /// Renders the run as one console line plus its details.
            /// </summary>
            /// <param name="verb">How to describe the changed assemblies.</param>
            /// <returns>The message.</returns>
            public string Describe(string verb)
            {
                StringBuilder builder = new StringBuilder();
                builder.Append("WallstopProto subtype tags: ");
                builder.Append(verb);
                builder.Append(' ');
                builder.Append(Changed.Count);
                builder.Append(" manifest(s), ");
                builder.Append(Unchanged.Count);
                builder.Append(" already current.");

                foreach (string path in Written)
                {
                    builder.Append("\n  wrote ");
                    builder.Append(path);
                }

                if (Written.Count == 0)
                {
                    foreach (string name in Changed)
                    {
                        builder.Append("\n  stale: ");
                        builder.Append(name);
                    }
                }

                foreach (string failure in Failures)
                {
                    builder.Append("\n  FAILED: ");
                    builder.Append(failure);
                }

                return builder.ToString();
            }
        }
    }
}
