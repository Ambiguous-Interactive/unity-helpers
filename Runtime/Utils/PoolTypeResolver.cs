// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Threading;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>
    /// Utility class for resolving and matching types, with special support for generic types.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This class provides methods for parsing type name strings (including simplified generic syntax),
    /// resolving them to <see cref="Type"/> instances, and matching concrete types against patterns
    /// including open generic types.
    /// </para>
    /// <para>
    /// Supported type name formats:
    /// <list type="bullet">
    ///   <item><description><c>System.Collections.Generic.List`1</c> - Open generic type definition</description></item>
    ///   <item><description><c>System.Collections.Generic.List`1[[System.Int32]]</c> - Closed generic type</description></item>
    ///   <item><description><c>List&lt;int&gt;</c> - Simplified closed generic syntax</description></item>
    ///   <item><description><c>List&lt;&gt;</c> - Simplified open generic syntax</description></item>
    ///   <item><description><c>Dictionary&lt;string, int&gt;</c> - Multiple type arguments</description></item>
    ///   <item><description><c>Dictionary&lt;,&gt;</c> - Open with multiple type arguments</description></item>
    ///   <item><description><c>List&lt;List&lt;int&gt;&gt;</c> - Nested generics</description></item>
    /// </list>
    /// </para>
    /// </remarks>
    public static class PoolTypeResolver
    {
        /// <summary>
        /// The default bound on distinct type-name spellings the resolver retains.
        /// </summary>
        /// <remarks>
        /// The pool type drawer resolves on every keystroke, and a spelling is the key -- so
        /// <c>Dictionary&lt;string,int&gt;</c> and <c>Dictionary&lt;string, int&gt;</c> are two
        /// entries. Sized well above the distinct pool types one project configures.
        /// </remarks>
        public const int DefaultMaxCachedTypeNames = 512;

        private const string SystemNamespace = "System";
        private const string SystemCollectionsGenericNamespace = "System.Collections.Generic";
        private const string SystemCollectionsNamespace = "System.Collections";
        private const string UnityEngineNamespace = "UnityEngine";

        /// <summary>
        /// Gets or sets how many distinct type-name spellings the resolver retains. A value of 0 or
        /// less removes the bound.
        /// </summary>
        public static int MaxCachedTypeNames
        {
            get => Volatile.Read(ref _maxCachedTypeNames);
            set
            {
                lock (CacheResizeLock)
                {
                    SimplifiedTypeNameCache.Resize(value);
                    Volatile.Write(ref _maxCachedTypeNames, value);
                }
            }
        }

        internal static readonly Cache<string, Type> SimplifiedTypeNameCache = CacheBuilder<
            string,
            Type
        >
            .NewBuilder()
            .MaximumSize(DefaultMaxCachedTypeNames)
            .InitialCapacity(16)
            .Build();

        private static int _maxCachedTypeNames = DefaultMaxCachedTypeNames;
        private static readonly object CacheResizeLock = new();

        private static readonly Dictionary<string, Type> BuiltInTypeAliases = new(
            StringComparer.OrdinalIgnoreCase
        )
        {
            // Case-insensitive lookup covers keyword casing variants.
            { "int", typeof(int) },
            { "uint", typeof(uint) },
            { "long", typeof(long) },
            { "ulong", typeof(ulong) },
            { "short", typeof(short) },
            { "ushort", typeof(ushort) },
            { "byte", typeof(byte) },
            { "sbyte", typeof(sbyte) },
            { "float", typeof(float) },
            { "double", typeof(double) },
            { "decimal", typeof(decimal) },
            { "bool", typeof(bool) },
            { "char", typeof(char) },
            { "string", typeof(string) },
            { "object", typeof(object) },
            { "void", typeof(void) },
            // Only names differing from C# keywords need separate aliases.
            { "Int32", typeof(int) },
            { "UInt32", typeof(uint) },
            { "Int64", typeof(long) },
            { "UInt64", typeof(ulong) },
            { "Int16", typeof(short) },
            { "UInt16", typeof(ushort) },
            { "Single", typeof(float) },
            { "Boolean", typeof(bool) },
        };

        private static readonly Dictionary<string, Type> CommonGenericTypes = new(
            StringComparer.Ordinal
        )
        {
            { "List", typeof(List<>) },
            { "Dictionary", typeof(Dictionary<,>) },
            { "HashSet", typeof(HashSet<>) },
            { "Queue", typeof(Queue<>) },
            { "Stack", typeof(Stack<>) },
            { "LinkedList", typeof(LinkedList<>) },
            { "SortedList", typeof(SortedList<,>) },
            { "SortedDictionary", typeof(SortedDictionary<,>) },
            { "SortedSet", typeof(SortedSet<>) },
            { "KeyValuePair", typeof(KeyValuePair<,>) },
            { "Tuple", typeof(Tuple<>) },
            { "Nullable", typeof(Nullable<>) },
            { "IEnumerable", typeof(IEnumerable<>) },
            { "ICollection", typeof(ICollection<>) },
            { "IList", typeof(IList<>) },
            { "IDictionary", typeof(IDictionary<,>) },
            { "ISet", typeof(ISet<>) },
            { "IReadOnlyList", typeof(IReadOnlyList<>) },
            { "IReadOnlyCollection", typeof(IReadOnlyCollection<>) },
            { "IReadOnlyDictionary", typeof(IReadOnlyDictionary<,>) },
        };

        /// <summary>
        /// Parses a type name string and resolves it to a <see cref="Type"/>.
        /// </summary>
        /// <param name="typeName">
        /// The type name to resolve. Supports assembly-qualified names,
        /// open/closed generic CLR syntax, and simplified C# generic syntax.
        /// </param>
        /// <returns>
        /// The resolved <see cref="Type"/>, or <c>null</c> if the type could not be resolved.
        /// </returns>
        /// <remarks>
        /// A stored constructed generic name can recover after an assembly move only when each
        /// component type has one matching full name in loaded assemblies.
        /// </remarks>
        public static Type ResolveType(string typeName)
        {
            if (typeName == null || typeName.Length == 0)
            {
                return null;
            }

            string trimmed = typeName;
            if (char.IsWhiteSpace(typeName[0]) || char.IsWhiteSpace(typeName[typeName.Length - 1]))
            {
                ReadOnlySpan<char> trimmedSpan = TrimWhitespace(typeName.AsSpan());
                if (trimmedSpan.IsEmpty)
                {
                    return null;
                }

                trimmed = trimmedSpan.ToString();
            }

            if (SimplifiedTypeNameCache.TryGet(trimmed, out Type cached))
            {
                return cached;
            }

            Type resolved = ResolveTypeInternal(trimmed, out bool cacheResult);

            if (resolved != null && cacheResult)
            {
                SimplifiedTypeNameCache.Set(trimmed, resolved);
            }

            return resolved;
        }

        /// <summary>
        /// Checks if a concrete type matches a pattern type (including open generics).
        /// </summary>
        /// <param name="concreteType">The concrete type to check.</param>
        /// <param name="patternType">
        /// The pattern type to match against. Can be an exact type or an open generic definition.
        /// </param>
        /// <returns>
        /// <c>true</c> if the concrete type matches the pattern; otherwise, <c>false</c>.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Matching rules:
        /// <list type="bullet">
        ///   <item><description>Exact type match always succeeds</description></item>
        ///   <item><description>Open generic definition matches any closed generic of the same type
        ///   (e.g., <c>List&lt;&gt;</c> matches <c>List&lt;int&gt;</c>)</description></item>
        ///   <item><description>For nested generics like <c>List&lt;List&lt;int&gt;&gt;</c>,
        ///   patterns like <c>List&lt;List&lt;&gt;&gt;</c> match any inner type argument</description></item>
        /// </list>
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TypeMatchesPattern(Type concreteType, Type patternType)
        {
            if (concreteType == null || patternType == null)
            {
                return false;
            }

            if (concreteType == patternType)
            {
                return true;
            }

            if (patternType.IsGenericTypeDefinition)
            {
                if (!concreteType.IsGenericType)
                {
                    return false;
                }

                Type concreteGenericDef = concreteType.IsGenericTypeDefinition
                    ? concreteType
                    : concreteType.GetGenericTypeDefinition();

                return concreteGenericDef == patternType;
            }

            if (patternType.IsGenericType && !patternType.IsGenericTypeDefinition)
            {
                if (!concreteType.IsGenericType)
                {
                    return false;
                }

                Type patternGenericDef = patternType.GetGenericTypeDefinition();
                Type concreteGenericDef = concreteType.GetGenericTypeDefinition();

                if (patternGenericDef != concreteGenericDef)
                {
                    return false;
                }

                Type[] patternArgs = patternType.GetGenericArguments();
                Type[] concreteArgs = concreteType.GetGenericArguments();

                if (patternArgs.Length != concreteArgs.Length)
                {
                    return false;
                }

                int patternArgsLength = patternArgs.Length;
                for (int i = 0; i < patternArgsLength; ++i)
                {
                    Type patternArg = patternArgs[i];
                    Type concreteArg = concreteArgs[i];

                    if (patternArg.IsGenericParameter)
                    {
                        continue;
                    }

                    if (!TypeMatchesPattern(concreteArg, patternArg))
                    {
                        return false;
                    }
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// Checks if a concrete type matches a pattern specified as a type name string.
        /// </summary>
        /// <param name="concreteType">The concrete type to check.</param>
        /// <param name="patternTypeName">
        /// The pattern type name to match against. Supports simplified and full CLR syntax.
        /// </param>
        /// <returns>
        /// <c>true</c> if the concrete type matches the pattern; otherwise, <c>false</c>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TypeMatchesPattern(Type concreteType, string patternTypeName)
        {
            if (concreteType == null || string.IsNullOrWhiteSpace(patternTypeName))
            {
                return false;
            }

            Type patternType = ResolveType(patternTypeName);
            if (patternType == null)
            {
                return false;
            }

            return TypeMatchesPattern(concreteType, patternType);
        }

        /// <summary>
        /// Gets the generic type definition if the type is generic, otherwise returns the type itself.
        /// </summary>
        /// <param name="type">The type to process.</param>
        /// <returns>
        /// The generic type definition if <paramref name="type"/> is a generic type;
        /// otherwise, <paramref name="type"/> itself.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type GetGenericPattern(Type type)
        {
            if (type == null)
            {
                return null;
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                return type.GetGenericTypeDefinition();
            }

            return type;
        }

        /// <summary>
        /// Gets all matching patterns for a type in order of specificity (most specific first).
        /// </summary>
        /// <param name="type">The type to get patterns for.</param>
        /// <returns>
        /// An enumerable of types representing matching patterns in order of decreasing specificity:
        /// <list type="number">
        ///   <item><description>Exact type</description></item>
        ///   <item><description>Inner generic open patterns (for nested generics)</description></item>
        ///   <item><description>Outer generic open pattern</description></item>
        /// </list>
        /// </returns>
        /// <remarks>
        /// <para>
        /// For <c>List&lt;List&lt;int&gt;&gt;</c>, this returns:
        /// <list type="bullet">
        ///   <item><description><c>List&lt;List&lt;int&gt;&gt;</c> (exact)</description></item>
        ///   <item><description><c>List&lt;List&lt;&gt;&gt;</c> (inner open)</description></item>
        ///   <item><description><c>List&lt;&gt;</c> (outer open)</description></item>
        /// </list>
        /// </para>
        /// </remarks>
        public static IEnumerable<Type> GetAllMatchingPatterns(Type type)
        {
            if (type == null)
            {
                yield break;
            }

            yield return type;

            if (!type.IsGenericType || type.IsGenericTypeDefinition)
            {
                yield break;
            }

            Type[] genericArgs = type.GetGenericArguments();
            Type genericDef = type.GetGenericTypeDefinition();

            bool hasNestedGenerics = false;
            foreach (Type genericArg in genericArgs)
            {
                if (genericArg.IsGenericType && !genericArg.IsGenericTypeDefinition)
                {
                    hasNestedGenerics = true;
                    break;
                }
            }

            if (hasNestedGenerics)
            {
                int genericArgsLength = genericArgs.Length;
                Type[] openedArgs = new Type[genericArgsLength];
                for (int i = 0; i < genericArgsLength; ++i)
                {
                    Type arg = genericArgs[i];
                    if (arg.IsGenericType && !arg.IsGenericTypeDefinition)
                    {
                        openedArgs[i] = arg.GetGenericTypeDefinition();
                    }
                    else
                    {
                        openedArgs[i] = arg;
                    }
                }

                Type partiallyOpen = TryMakeGenericType(genericDef, openedArgs);
                if (partiallyOpen != null && partiallyOpen != type)
                {
                    yield return partiallyOpen;
                }
            }

            yield return genericDef;
        }

        /// <summary>
        /// Gets the match priority for a pattern type when matching against a concrete type.
        /// Lower values indicate higher priority (more specific match).
        /// </summary>
        /// <param name="concreteType">The concrete type being matched.</param>
        /// <param name="patternType">The pattern type to get priority for.</param>
        /// <returns>
        /// A priority value where:
        /// <list type="bullet">
        ///   <item><description>0 = exact match</description></item>
        ///   <item><description>1 = partially open generic (inner args open)</description></item>
        ///   <item><description>2 = fully open generic definition</description></item>
        ///   <item><description><see cref="int.MaxValue"/> = no match</description></item>
        /// </list>
        /// </returns>
        public static int GetMatchPriority(Type concreteType, Type patternType)
        {
            if (concreteType == null || patternType == null)
            {
                return int.MaxValue;
            }

            if (concreteType == patternType)
            {
                return 0;
            }

            if (!TypeMatchesPattern(concreteType, patternType))
            {
                return int.MaxValue;
            }

            if (patternType.IsGenericTypeDefinition)
            {
                return 2;
            }

            if (patternType.IsGenericType && ContainsOpenTypeArguments(patternType))
            {
                return 1;
            }

            return 0;
        }

        /// <summary>
        /// Clears the internal type resolution cache.
        /// </summary>
        public static void ClearCache()
        {
            SimplifiedTypeNameCache.Clear();
        }

        /// <summary>
        /// Gets a human-readable display name for a type.
        /// </summary>
        /// <param name="type">The type to get a display name for.</param>
        /// <returns>
        /// A simplified type name using C# syntax for generics.
        /// </returns>
        public static string GetDisplayName(Type type)
        {
            if (type == null)
            {
                return string.Empty;
            }

            foreach (KeyValuePair<string, Type> alias in BuiltInTypeAliases)
            {
                if (alias.Value == type)
                {
                    return alias.Key;
                }
            }

            if (!type.IsGenericType)
            {
                return type.Name;
            }

            string name = type.Name;
            int backtickIndex = name.IndexOf('`');
            int nameLength = 0 <= backtickIndex ? backtickIndex : name.Length;

            if (type.IsGenericTypeDefinition)
            {
                int genericParameterCount = GetGenericDefinitionParameterCount(type);
                if (genericParameterCount == 1)
                {
                    using PooledResource<StringBuilder> singleLease = Buffers.StringBuilder.Get(
                        out StringBuilder singleBuilder
                    );
                    singleBuilder.Append(name, 0, nameLength);
                    singleBuilder.Append("<>");
                    return singleBuilder.ToString();
                }

                using PooledResource<StringBuilder> sbLease = Buffers.StringBuilder.Get(
                    out StringBuilder sb
                );
                sb.Append(name, 0, nameLength);
                sb.Append('<');
                for (int i = 1; i < genericParameterCount; ++i)
                {
                    sb.Append(',');
                }

                sb.Append('>');
                return sb.ToString();
            }
            else
            {
                Type[] args = type.GetGenericArguments();
                using PooledResource<StringBuilder> sbLease = Buffers.StringBuilder.Get(
                    out StringBuilder sb
                );
                sb.Append(name, 0, nameLength);
                sb.Append('<');
                int argsLength = args.Length;
                for (int i = 0; i < argsLength; ++i)
                {
                    if (0 < i)
                    {
                        sb.Append(", ");
                    }

                    sb.Append(GetDisplayName(args[i]));
                }

                sb.Append('>');
                return sb.ToString();
            }
        }

        private static int GetGenericDefinitionParameterCount(Type type)
        {
            if (type.Assembly.IsDynamic)
            {
                return type.GetGenericArguments().Length;
            }

            int total = 0;
            for (Type current = type; current != null; current = current.DeclaringType)
            {
                string name = current.Name;
                int backtickIndex = name.IndexOf('`');
                if (backtickIndex < 0)
                {
                    continue;
                }

                int count = 0;
                bool hasDigit = false;
                int nameLength = name.Length;
                for (int i = backtickIndex + 1; i < nameLength; ++i)
                {
                    char character = name[i];
                    if (character < '0' || '9' < character)
                    {
                        break;
                    }

                    int digit = character - '0';
                    if ((int.MaxValue - digit) / 10 < count)
                    {
                        return type.GetGenericArguments().Length;
                    }
                    hasDigit = true;
                    count = count * 10 + digit;
                }

                if (!hasDigit || int.MaxValue - count < total)
                {
                    return type.GetGenericArguments().Length;
                }

                total += count;
            }

            return total;
        }

        private static bool ContainsOpenTypeArguments(Type type)
        {
            if (!type.IsGenericType)
            {
                return false;
            }

            Type[] args = type.GetGenericArguments();
            foreach (Type arg in args)
            {
                if (arg.IsGenericParameter)
                {
                    return true;
                }

                if (arg.IsGenericType && ContainsOpenTypeArguments(arg))
                {
                    return true;
                }
            }

            return false;
        }

        private static Type TryMakeGenericType(Type genericDef, Type[] typeArgs)
        {
            try
            {
                return genericDef.MakeGenericType(typeArgs);
            }
            catch
            {
                return null;
            }
        }

        private static Type ResolveTypeInternal(string typeName, out bool cacheResult)
        {
            Type directResolve = TryGetType(typeName);
            if (directResolve != null)
            {
                cacheResult = true;
                return directResolve;
            }

            if (BuiltInTypeAliases.TryGetValue(typeName, out Type aliasType))
            {
                cacheResult = true;
                return aliasType;
            }

            if (0 <= typeName.IndexOf('<'))
            {
                Type simplified = ParseSimplifiedGeneric(typeName.AsSpan());
                cacheResult = true;
                return simplified;
            }

            if (0 <= typeName.IndexOf('['))
            {
                Type composite = ReflectionHelpers.TryResolveType(typeName);
                cacheResult = false;
                return composite;
            }

            Type searched = ResolveBySearchingAssemblies(typeName);
            cacheResult = true;
            return searched;
        }

        private static Type ParseSimplifiedGeneric(ReadOnlySpan<char> typeName)
        {
            int angleBracketIndex = typeName.IndexOf('<');
            if (angleBracketIndex < 0)
            {
                return null;
            }

            ReadOnlySpan<char> genericTypeName = TrimWhitespace(
                typeName.Slice(0, angleBracketIndex)
            );
            ReadOnlySpan<char> argsSection = typeName.Slice(
                angleBracketIndex + 1,
                typeName.Length - angleBracketIndex - 2
            );

            if (IsOpenGenericArgs(argsSection))
            {
                int argCount = CountOpenGenericArgs(argsSection);
                return ResolveOpenGenericType(genericTypeName, argCount);
            }

            using PooledResource<List<string>> lease = Buffers<string>.List.Get(
                out List<string> typeArgStrings
            );
            ParseGenericArguments(argsSection, typeArgStrings);
            int typeArgStringsCount = typeArgStrings.Count;
            if (typeArgStringsCount == 0)
            {
                return null;
            }

            Type genericDef = ResolveOpenGenericType(genericTypeName, typeArgStringsCount);
            if (genericDef == null)
            {
                return null;
            }

            Type[] typeArgs = new Type[typeArgStringsCount];
            for (int i = 0; i < typeArgStringsCount; ++i)
            {
                Type argType = ResolveType(typeArgStrings[i]);
                if (argType == null)
                {
                    return null;
                }

                typeArgs[i] = argType;
            }

            return TryMakeGenericType(genericDef, typeArgs);
        }

        private static bool IsOpenGenericArgs(ReadOnlySpan<char> argsSection)
        {
            ReadOnlySpan<char> trimmed = TrimWhitespace(argsSection);
            if (trimmed.IsEmpty)
            {
                return true;
            }

            foreach (char c in trimmed)
            {
                if (c != ',' && !char.IsWhiteSpace(c))
                {
                    return false;
                }
            }

            return true;
        }

        private static int CountOpenGenericArgs(ReadOnlySpan<char> argsSection)
        {
            if (TrimWhitespace(argsSection).IsEmpty)
            {
                return 1;
            }

            int count = 1;
            foreach (char c in argsSection)
            {
                if (c == ',')
                {
                    ++count;
                }
            }

            return count;
        }

        private static Type ResolveOpenGenericType(ReadOnlySpan<char> typeName, int arity)
        {
            Type commonType = FindCommonGenericType(typeName);
            if (commonType != null && GetGenericDefinitionParameterCount(commonType) == arity)
            {
                return commonType;
            }

            string typeNameString = typeName.ToString();
            string clrName = $"{typeNameString}`{arity}";

            Type resolved = TryGetType(clrName);
            if (resolved != null)
            {
                return resolved;
            }

            return ResolveBySearchingAssemblies(clrName);
        }

        private static Type FindCommonGenericType(ReadOnlySpan<char> typeName)
        {
            foreach (KeyValuePair<string, Type> entry in CommonGenericTypes)
            {
                if (typeName.SequenceEqual(entry.Key.AsSpan()))
                {
                    return entry.Value;
                }
            }

            return null;
        }

        private static void ParseGenericArguments(ReadOnlySpan<char> argsSection, List<string> args)
        {
            int depth = 0;
            int start = 0;

            int argsSectionLength = argsSection.Length;
            for (int i = 0; i < argsSectionLength; ++i)
            {
                char c = argsSection[i];
                if (c == '<')
                {
                    ++depth;
                }
                else if (c == '>')
                {
                    depth--;
                }
                else if (c == ',' && depth == 0)
                {
                    ReadOnlySpan<char> arg = TrimWhitespace(argsSection.Slice(start, i - start));
                    if (!arg.IsEmpty)
                    {
                        args.Add(arg.ToString());
                    }

                    start = i + 1;
                }
            }

            if (start < argsSectionLength)
            {
                ReadOnlySpan<char> arg = TrimWhitespace(argsSection.Slice(start));
                if (!arg.IsEmpty)
                {
                    args.Add(arg.ToString());
                }
            }
        }

        private static ReadOnlySpan<char> TrimWhitespace(ReadOnlySpan<char> value)
        {
            int start = 0;
            int end = value.Length;
            while (start < end && char.IsWhiteSpace(value[start]))
            {
                ++start;
            }

            while (start < end && char.IsWhiteSpace(value[end - 1]))
            {
                --end;
            }

            return value.Slice(start, end - start);
        }

        private static Type ResolveBySearchingAssemblies(string typeName)
        {
            string systemName = string.Concat(SystemNamespace, ".", typeName);
            Type resolved = TryGetType(systemName);
            if (resolved != null)
            {
                return resolved;
            }

            string collectionsGenericName = string.Concat(
                SystemCollectionsGenericNamespace,
                ".",
                typeName
            );
            resolved = TryGetType(collectionsGenericName);
            if (resolved != null)
            {
                return resolved;
            }

            string collectionsName = string.Concat(SystemCollectionsNamespace, ".", typeName);
            resolved = TryGetType(collectionsName);
            if (resolved != null)
            {
                return resolved;
            }

            string unityEngineName = string.Concat(UnityEngineNamespace, ".", typeName);
            resolved = TryGetType(unityEngineName);
            if (resolved != null)
            {
                return resolved;
            }

#if UNITY_6000_6_OR_NEWER
            IReadOnlyList<Assembly> loadedAssemblies =
                UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies();
#else
            IReadOnlyList<Assembly> loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
#endif
            foreach (Assembly assembly in loadedAssemblies.AsValueEnumerableRequired())
            {
                try
                {
                    Type type = assembly.GetType(typeName, throwOnError: false);
                    if (type != null)
                    {
                        return type;
                    }

                    type = assembly.GetType(systemName, throwOnError: false);
                    if (type != null)
                    {
                        return type;
                    }

                    type = assembly.GetType(collectionsGenericName, throwOnError: false);
                    if (type != null)
                    {
                        return type;
                    }

                    type = assembly.GetType(collectionsName, throwOnError: false);
                    if (type != null)
                    {
                        return type;
                    }

                    type = assembly.GetType(unityEngineName, throwOnError: false);
                    if (type != null)
                    {
                        return type;
                    }
                }
                catch { }
            }

            return null;
        }

        private static Type TryGetType(string typeName)
        {
            try
            {
                return Type.GetType(typeName, throwOnError: false);
            }
            catch
            {
                return null;
            }
        }
    }
}
