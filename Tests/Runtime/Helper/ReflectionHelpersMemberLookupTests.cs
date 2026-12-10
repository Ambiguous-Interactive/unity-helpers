// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;

    [AttributeUsage(
        AttributeTargets.Class
            | AttributeTargets.Field
            | AttributeTargets.Method
            | AttributeTargets.Property
    )]
    public sealed class RuntimeMarkerAttribute : Attribute { }

    [RuntimeMarker]
    public sealed class RuntimeMarkerTarget
    {
        [RuntimeMarker]
        public int MarkedProperty { get; set; }

        [RuntimeMarker]
        public int markedField;

        [RuntimeMarker]
        public void MarkedMethod() { }

        public void Overload(int x) { }

        public void Overload(string s) { }
    }

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class ReflectionHelpersMemberLookupTests : CommonTestBase
    {
        private static string PropertyKey(PropertyInfo property)
        {
            string declaringName =
                property.DeclaringType != null ? property.DeclaringType.FullName : null;
            return declaringName != null ? declaringName + "." + property.Name : property.Name;
        }

        private static List<string> CollectPropertyKeys(IEnumerable<PropertyInfo> properties)
        {
            List<string> keys = new();
            foreach (PropertyInfo property in properties)
            {
                keys.Add(PropertyKey(property));
            }

            return keys;
        }

        private static List<string> CollectEnumerablePropertyKeys(
            AttributedPropertyEnumerable properties
        )
        {
            List<string> keys = new();
            foreach (PropertyInfo property in properties)
            {
                keys.Add(PropertyKey(property));
            }

            return keys;
        }

        [Test]
        public void GetTypesWithAttributeRuntimeMarkerIncludesType()
        {
            IEnumerable<Type> types =
                ReflectionHelpers.GetTypesWithAttribute<RuntimeMarkerAttribute>(
                    includeAbstract: false
                );
            Assert.IsTrue(
                types.Any(t => t == typeof(RuntimeMarkerTarget)),
                "Expected RuntimeMarkerTarget to be discovered."
            );
        }

        [Test]
        public void GetFieldsWithAttributeWithinReturnsField()
        {
            IEnumerable<FieldInfo> fields =
                ReflectionHelpers.GetFieldsWithAttribute<RuntimeMarkerAttribute>(
                    typeof(RuntimeMarkerTarget)
                );
            FieldInfo fi = fields.FirstOrDefault(f =>
                string.Equals(
                    f.Name,
                    nameof(RuntimeMarkerTarget.markedField),
                    System.StringComparison.Ordinal
                )
            );
            Assert.IsTrue(fi != null, "Expected MarkedField to be discovered.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SafeAttributedFieldsIncludeEveryDeclarationOnce(bool inherit)
        {
            Type type = typeof(AttributedFieldLeaf);
            HashSet<(Type, string)> expected = new()
            {
                (typeof(AttributedFieldBase), AttributedFieldBase.PrivateFieldName),
                (typeof(AttributedFieldBase), AttributedFieldBase.PrivateStaticFieldName),
                (typeof(AttributedFieldBase), nameof(AttributedFieldBase.sharedValue)),
                (typeof(AttributedFieldBase), AttributedFieldBase.ProtectedFieldName),
                (typeof(AttributedFieldDerived), nameof(AttributedFieldDerived.sharedValue)),
            };

            for (int iteration = 0; iteration < 2; ++iteration)
            {
                FieldInfo[] fields = type.GetFieldsWithAttributeSafe<RuntimeMarkerAttribute>(
                    inherit
                );
                HashSet<(Type, string)> actual = new();
                foreach (FieldInfo field in fields)
                {
                    Assert.IsTrue(
                        actual.Add((field.DeclaringType, field.Name)),
                        "Duplicate field."
                    );
                }
                CollectionAssert.AreEquivalent(expected, actual);
                Assert.AreEqual(expected.Count, fields.Length);
            }
        }

        [TestCase(typeof(AttributedFieldBase), true)]
        [TestCase(typeof(AttributedFieldBase), false)]
        [TestCase(typeof(AttributedFieldDerived), true)]
        [TestCase(typeof(AttributedFieldDerived), false)]
        [TestCase(typeof(AttributedFieldLeaf), true)]
        [TestCase(typeof(AttributedFieldLeaf), false)]
        public void FieldPredicatesIncludePrivateInstanceAndStaticBaseFields(
            Type type,
            bool inherit
        )
        {
            Assert.IsTrue(
                type.HasAnyFieldWithAttribute<System.ComponentModel.DescriptionAttribute>(inherit)
            );
            Assert.IsTrue(
                type.HasAnyFieldWithAttributes(
                    new[] { null, typeof(System.ComponentModel.DescriptionAttribute) },
                    inherit
                )
            );
            Assert.IsTrue(type.HasAnyFieldWithAttribute<HideInInspector>(inherit));
            Assert.IsTrue(
                type.HasAnyFieldWithAttributes(new[] { typeof(HideInInspector) }, inherit)
            );
        }

        [TestCase(typeof(object))]
        [TestCase(typeof(int))]
        [TestCase(null)]
        public void SafeAttributedFieldsReturnEmptyWithoutMatches(Type type)
        {
            FieldInfo[] fields = type.GetFieldsWithAttributeSafe<RuntimeMarkerAttribute>();
            Assert.IsTrue(fields != null);
            Assert.IsEmpty(fields);
        }

        [Test]
        public void GetMethodsWithAttributeWithinReturnsMethod()
        {
            IEnumerable<MethodInfo> methods =
                ReflectionHelpers.GetMethodsWithAttribute<RuntimeMarkerAttribute>(
                    typeof(RuntimeMarkerTarget)
                );
            MethodInfo mi = methods.FirstOrDefault(m =>
                string.Equals(
                    m.Name,
                    nameof(RuntimeMarkerTarget.MarkedMethod),
                    System.StringComparison.Ordinal
                )
            );
            Assert.IsTrue(mi != null, "Expected MarkedMethod to be discovered.");
        }

        [Test]
        public void GetPropertiesWithAttributeWithinReturnsProperty()
        {
            IEnumerable<PropertyInfo> props =
                ReflectionHelpers.GetPropertiesWithAttribute<RuntimeMarkerAttribute>(
                    typeof(RuntimeMarkerTarget)
                );
            PropertyInfo pi = props.FirstOrDefault(p =>
                string.Equals(
                    p.Name,
                    nameof(RuntimeMarkerTarget.MarkedProperty),
                    System.StringComparison.Ordinal
                )
            );
            Assert.IsTrue(pi != null, "Expected MarkedProperty to be discovered.");
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableWithinReturnsMarkedProperty()
        {
            AttributedPropertyEnumerable props =
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>(
                    typeof(RuntimeMarkerTarget)
                );
            bool found = false;
            foreach (PropertyInfo property in props)
            {
                if (
                    string.Equals(
                        property.Name,
                        nameof(RuntimeMarkerTarget.MarkedProperty),
                        System.StringComparison.Ordinal
                    )
                )
                {
                    found = true;
                }
            }

            Assert.IsTrue(found, "Expected MarkedProperty to be discovered.");
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableWithinMatchesYieldSequence()
        {
            List<string> expected = CollectPropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttribute<RuntimeMarkerAttribute>(
                    typeof(AttributedPropertyDerived)
                )
            );
            List<string> actual = CollectEnumerablePropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>(
                    typeof(AttributedPropertyDerived)
                )
            );
            CollectionAssert.AreEqual(expected, actual);
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableRepeatedEnumerationMatches()
        {
            AttributedPropertyEnumerable props =
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>(
                    typeof(AttributedPropertyDerived)
                );
            List<string> first = CollectEnumerablePropertyKeys(props);
            List<string> second = CollectEnumerablePropertyKeys(props);
            CollectionAssert.AreEqual(first, second);
            Assert.IsTrue(
                first.Contains(
                    typeof(AttributedPropertyBase).FullName
                        + "."
                        + nameof(AttributedPropertyBase.MarkedBaseProperty)
                ),
                "Expected the inherited marked property to be discovered."
            );
            Assert.IsTrue(
                first.Contains(
                    typeof(AttributedPropertyDerived).FullName
                        + "."
                        + nameof(AttributedPropertyDerived.MarkedDerivedProperty)
                ),
                "Expected the derived marked property to be discovered."
            );
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableInstanceFlagsExcludeStaticProperty()
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            List<string> expected = CollectPropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttribute<RuntimeMarkerAttribute>(
                    typeof(AttributedPropertyBase),
                    flags
                )
            );
            List<string> actual = CollectEnumerablePropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>(
                    typeof(AttributedPropertyBase),
                    flags
                )
            );
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsFalse(
                actual.Contains(
                    typeof(AttributedPropertyBase).FullName
                        + "."
                        + nameof(AttributedPropertyBase.MarkedStaticProperty)
                )
            );
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableAllLoadedMatchesYieldSequence()
        {
            List<string> expected = CollectPropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttribute<RuntimeMarkerAttribute>()
            );
            List<string> actual = CollectEnumerablePropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>()
            );
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsTrue(
                actual.Contains(
                    typeof(RuntimeMarkerTarget).FullName
                        + "."
                        + nameof(RuntimeMarkerTarget.MarkedProperty)
                ),
                "Expected RuntimeMarkerTarget.MarkedProperty to be discovered."
            );
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableAllLoadedRepeatedEnumerationMatches()
        {
            AttributedPropertyEnumerable props =
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>();
            List<string> first = CollectEnumerablePropertyKeys(props);
            List<string> second = CollectEnumerablePropertyKeys(props);
            CollectionAssert.AreEqual(first, second);
            Assert.IsTrue(
                first.Contains(
                    typeof(RuntimeMarkerTarget).FullName
                        + "."
                        + nameof(RuntimeMarkerTarget.MarkedProperty)
                ),
                "Expected RuntimeMarkerTarget.MarkedProperty to be discovered."
            );
        }

        [Test]
        public void GetPropertiesWithAttributeEnumerableAllLoadedInstanceFlagsExcludeStaticProperty()
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            List<string> expected = CollectPropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttribute<RuntimeMarkerAttribute>(null, flags)
            );
            List<string> actual = CollectEnumerablePropertyKeys(
                ReflectionHelpers.GetPropertiesWithAttributeEnumerable<RuntimeMarkerAttribute>(
                    null,
                    flags
                )
            );
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsFalse(
                actual.Contains(
                    typeof(AttributedPropertyBase).FullName
                        + "."
                        + nameof(AttributedPropertyBase.MarkedStaticProperty)
                )
            );
        }

        [Test]
        public void DefaultAttributedPropertyEnumerableIsEmpty()
        {
            AttributedPropertyEnumerable props = default;
            int count = 0;
            foreach (PropertyInfo property in props)
            {
                ++count;
                Assert.IsTrue(property != null);
            }

            Assert.AreEqual(0, count);
        }

        [Test]
        public void DefaultAttributedPropertyEnumeratorIsEmpty()
        {
            AttributedPropertyEnumerator enumerator = default;
            Assert.IsFalse(enumerator.MoveNext());
            Assert.IsTrue(enumerator.Current == null);
            Assert.IsFalse(enumerator.MoveNext());
        }

        [Test]
        public void TryGetFieldFindsFieldWithCache()
        {
            bool ok = ReflectionHelpers.TryGetField(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.markedField),
                out FieldInfo fi
            );
            Assert.IsTrue(ok, "TryGetField should succeed.");
            Assert.IsTrue(fi != null);
            bool ok2 = ReflectionHelpers.TryGetField(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.markedField),
                out FieldInfo fi2
            );
            Assert.IsTrue(ok2);
            Assert.AreSame(fi, fi2, "Expected cached FieldInfo instance.");
        }

        [Test]
        public void TryGetPropertyFindsPropertyWithCache()
        {
            bool ok = ReflectionHelpers.TryGetProperty(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.MarkedProperty),
                out PropertyInfo pi
            );
            Assert.IsTrue(ok, "TryGetProperty should succeed.");
            Assert.IsTrue(pi != null);
            bool ok2 = ReflectionHelpers.TryGetProperty(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.MarkedProperty),
                out PropertyInfo pi2
            );
            Assert.IsTrue(ok2);
            Assert.AreSame(pi, pi2, "Expected cached PropertyInfo instance.");
        }

        [Test]
        public void TryGetMethodFindsOverloadByParams()
        {
            bool okInt = ReflectionHelpers.TryGetMethod(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.Overload),
                out MethodInfo mInt,
                new[] { typeof(int) }
            );
            bool okStr = ReflectionHelpers.TryGetMethod(
                typeof(RuntimeMarkerTarget),
                nameof(RuntimeMarkerTarget.Overload),
                out MethodInfo mStr,
                new[] { typeof(string) }
            );
            Assert.IsTrue(okInt && okStr, "Expected both overloads to resolve.");
            Assert.AreNotSame(mInt, mStr, "Expected different overloads.");
        }

        [Test]
        public void GetComponentAndScriptableTypesIncludeTargets()
        {
            IEnumerable<Type> components = ReflectionHelpers.GetComponentTypes();
            bool hasTester = components.Any(t => t == typeof(PrewarmTesterComponent));
            Assert.IsTrue(hasTester, "Expected PrewarmTesterComponent among component types.");

            IEnumerable<Type> sos = ReflectionHelpers.GetScriptableObjectTypes();
            bool hasSO = sos.Any(t => t == typeof(RuntimeScriptableObjectTarget));
            Assert.IsTrue(
                hasSO,
                "Expected RuntimeScriptableObjectTarget among scriptable object types."
            );
        }

        [Test]
        public void GetTypesWithAttributeNonGenericFindsRuntimeMarker()
        {
            IEnumerable<Type> types = ReflectionHelpers.GetTypesWithAttribute(
                typeof(RuntimeMarkerAttribute)
            );
            Assert.IsTrue(
                types.Any(t => t == typeof(RuntimeMarkerTarget)),
                "Expected RuntimeMarkerTarget discovered via non-generic attribute query."
            );
        }

        [Test]
        public void TryGetFieldPropertyMethodReturnFalseForMissing()
        {
            Assert.IsFalse(
                ReflectionHelpers.TryGetField(typeof(RuntimeMarkerTarget), "Nope", out _)
            );
            Assert.IsFalse(
                ReflectionHelpers.TryGetProperty(typeof(RuntimeMarkerTarget), "Nope", out _)
            );
            Assert.IsFalse(
                ReflectionHelpers.TryGetMethod(typeof(RuntimeMarkerTarget), "Nope", out _)
            );
        }

        [Test]
        public void TryGetIndexerPropertyFindsGenericDictionaryIndexer()
        {
            /*
                Generic and non-generic dictionary indexers share Item; lookup without parameter types can be
                ambiguous.
            */
            Type dictType = typeof(Dictionary<string, int>);

            bool found = ReflectionHelpers.TryGetIndexerProperty(
                dictType,
                typeof(int),
                new[] { typeof(string) },
                out PropertyInfo indexer
            );

            Assert.IsTrue(found, "Should find the generic Dictionary indexer.");
            Assert.IsTrue(indexer != null, "Indexer should not be null.");
            Assert.AreEqual(typeof(int), indexer.PropertyType, "Return type should be int.");
            Assert.AreEqual("Item", indexer.Name, "Indexer should be named 'Item'.");

            ParameterInfo[] parameters = indexer.GetIndexParameters();
            Assert.AreEqual(1, parameters.Length, "Should have exactly one index parameter.");
            Assert.AreEqual(
                typeof(string),
                parameters[0].ParameterType,
                "Index parameter should be string."
            );
        }

        [Test]
        public void TryGetIndexerPropertyReturnsFalseForNonIndexerType()
        {
            bool found = ReflectionHelpers.TryGetIndexerProperty(
                typeof(RuntimeMarkerTarget),
                typeof(int),
                new[] { typeof(int) },
                out PropertyInfo indexer
            );

            Assert.IsFalse(found, "Should not find indexer on non-indexed type.");
            Assert.IsTrue(indexer == null, "Indexer should be null.");
        }

        [Test]
        public void TryGetIndexerPropertyCachesResults()
        {
            Type dictType = typeof(Dictionary<string, float>);

            bool found1 = ReflectionHelpers.TryGetIndexerProperty(
                dictType,
                typeof(float),
                new[] { typeof(string) },
                out PropertyInfo indexer1
            );

            bool found2 = ReflectionHelpers.TryGetIndexerProperty(
                dictType,
                typeof(float),
                new[] { typeof(string) },
                out PropertyInfo indexer2
            );

            Assert.IsTrue(found1, "First call should find indexer.");
            Assert.IsTrue(found2, "Second call should also find indexer.");
            Assert.AreEqual(indexer1, indexer2, "Both calls should return the same PropertyInfo.");
        }

        [Test]
        public void TryGetIndexerPropertyWithNullParametersReturnsFalse()
        {
            Assert.IsFalse(
                ReflectionHelpers.TryGetIndexerProperty(
                    null,
                    typeof(int),
                    new[] { typeof(string) },
                    out _
                ),
                "Should return false for null type."
            );

            Assert.IsFalse(
                ReflectionHelpers.TryGetIndexerProperty(
                    typeof(Dictionary<string, int>),
                    null,
                    new[] { typeof(string) },
                    out _
                ),
                "Should return false for null return type."
            );

            Assert.IsFalse(
                ReflectionHelpers.TryGetIndexerProperty(
                    typeof(Dictionary<string, int>),
                    typeof(int),
                    null,
                    out _
                ),
                "Should return false for null parameter types."
            );
        }

        [TestCase(
            typeof(string),
            typeof(int),
            typeof(string),
            typeof(string),
            false,
            TestName = "WrongReturnType"
        )]
        [TestCase(
            typeof(string),
            typeof(int),
            typeof(int),
            typeof(int),
            false,
            TestName = "WrongParameterType"
        )]
        [TestCase(
            typeof(string),
            typeof(int),
            typeof(int),
            typeof(string),
            true,
            TestName = "CorrectTypes"
        )]
        [TestCase(
            typeof(int),
            typeof(float),
            typeof(float),
            typeof(int),
            true,
            TestName = "CorrectTypesIntKeyFloatValue"
        )]
        [TestCase(
            typeof(string),
            typeof(int),
            typeof(object),
            typeof(object),
            false,
            TestName = "ObjectTypesNotFoundExplicitInterfaceImplementation"
        )]
        public void TryGetIndexerPropertyValidatesTypesCorrectly(
            Type keyType,
            Type valueType,
            Type requestedReturnType,
            Type requestedParamType,
            bool expectedFound
        )
        {
            Type dictionaryType = typeof(Dictionary<,>).MakeGenericType(keyType, valueType);

            bool found = ReflectionHelpers.TryGetIndexerProperty(
                dictionaryType,
                requestedReturnType,
                new[] { requestedParamType },
                out PropertyInfo indexer
            );

            string diagnosticInfo =
                $"\nDictionary type: Dictionary<{keyType.Name}, {valueType.Name}>"
                + $"\nRequested return type: {requestedReturnType.Name}"
                + $"\nRequested parameter type: {requestedParamType.Name}"
                + $"\nActual value type (expected return): {valueType.Name}"
                + $"\nActual key type (expected param): {keyType.Name}"
                + $"\nFound: {found}, Expected: {expectedFound}";

            if (indexer != null)
            {
                ParameterInfo[] indexParams = indexer.GetIndexParameters();
                diagnosticInfo +=
                    $"\nFound indexer return type: {indexer.PropertyType.Name}"
                    + $"\nFound indexer param type: {indexParams[0].ParameterType.Name}"
                    + $"\nIndexer declaring type: {indexer.DeclaringType?.Name ?? "null"}"
                    + $"\nIndexer name: {indexer.Name}";
            }
            else
            {
                PropertyInfo[] allProps = dictionaryType.GetProperties(
                    BindingFlags.Public | BindingFlags.Instance
                );
                string availableIndexers = string.Join(
                    ", ",
                    allProps
                        .Where(p => 0 < p.GetIndexParameters().Length)
                        .Select(p =>
                        {
                            ParameterInfo[] parms = p.GetIndexParameters();
                            return $"{p.PropertyType.Name}[{string.Join(",", parms.Select(ip => ip.ParameterType.Name))}]";
                        })
                );
                diagnosticInfo +=
                    $"\nAvailable public indexers: {(string.IsNullOrEmpty(availableIndexers) ? "none" : availableIndexers)}";
            }

            Assert.AreEqual(expectedFound, found, $"Type matching mismatch.{diagnosticInfo}");

            if (expectedFound)
            {
                Assert.IsTrue(
                    indexer != null,
                    $"Indexer should not be null when found is true.{diagnosticInfo}"
                );
                Assert.AreEqual(
                    requestedReturnType,
                    indexer.PropertyType,
                    $"Return type should match requested type.{diagnosticInfo}"
                );
                Assert.AreEqual(
                    requestedParamType,
                    indexer.GetIndexParameters()[0].ParameterType,
                    $"Parameter type should match requested type.{diagnosticInfo}"
                );
            }
            else
            {
                Assert.IsTrue(
                    indexer == null,
                    $"Indexer should be null when not found.{diagnosticInfo}"
                );
            }
        }

        /// <summary>
        /// The returned array's element type must be the requested one, not the source list's.
        /// </summary>
        /// <remarks>
        /// A caller assigns the result straight into a typed field, so a <c>Component[]</c> where a
        /// <c>BoxCollider[]</c> was asked for fails at the assignment rather than here.
        /// </remarks>
        [Test]
        public void CreateTypedArrayReturnsTheRequestedElementType()
        {
            GameObject host = Track(new GameObject("TypedArrayHost"));
            List<Component> source = new()
            {
                host.AddComponent<BoxCollider>(),
                host.AddComponent<BoxCollider>(),
            };

            Array built = ReflectionHelpers.CreateTypedArray(typeof(BoxCollider), source, 2);

            Assert.AreEqual(typeof(BoxCollider[]), built.GetType());
            Assert.AreEqual(2, built.Length);
            Assert.AreSame(source[0], built.GetValue(0));
            Assert.AreSame(source[1], built.GetValue(1));
        }

        [Test]
        [TestCase(0, 0, TestName = "CreateTypedArrayCountZero")]
        [TestCase(1, 1, TestName = "CreateTypedArrayCountPartial")]
        [TestCase(2, 2, TestName = "CreateTypedArrayCountExact")]
        [TestCase(9, 2, TestName = "CreateTypedArrayCountAboveLength")]
        [TestCase(-1, 0, TestName = "CreateTypedArrayCountNegative")]
        public void CreateTypedArrayClampsCount(int requested, int expected)
        {
            GameObject host = Track(new GameObject("TypedArrayClampHost"));
            List<Component> source = new()
            {
                host.AddComponent<BoxCollider>(),
                host.AddComponent<BoxCollider>(),
            };

            Array built = ReflectionHelpers.CreateTypedArray(
                typeof(BoxCollider),
                source,
                requested
            );

            Assert.AreEqual(expected, built.Length);
        }

        /// <summary>
        /// A degenerate argument must produce an empty array rather than throw.
        /// </summary>
        [Test]
        public void CreateTypedArrayHandlesNullArguments()
        {
            Array fromNullList = ReflectionHelpers.CreateTypedArray<Component>(
                typeof(BoxCollider),
                null,
                4
            );
            Assert.AreEqual(typeof(BoxCollider[]), fromNullList.GetType());
            Assert.AreEqual(0, fromNullList.Length);

            Array fromNullType = ReflectionHelpers.CreateTypedArray(null, new List<Component>(), 0);
            Assert.AreEqual(0, fromNullType.Length);
        }

        /// <summary>
        /// An item the requested element type cannot hold becomes null, never an exception.
        /// </summary>
        [Test]
        public void CreateTypedArrayWritesNullForAMismatchedItem()
        {
            GameObject host = Track(new GameObject("TypedArrayMismatchHost"));
            List<Component> source = new() { host.AddComponent<BoxCollider>(), host.transform };

            Array built = ReflectionHelpers.CreateTypedArray(typeof(BoxCollider), source, 2);

            Assert.AreEqual(typeof(BoxCollider[]), built.GetType());
            Assert.AreSame(source[0], built.GetValue(0));
            Assert.IsTrue(built.GetValue(1) == null);
        }

        /// <summary>
        /// A value-typed element type takes the non-generic fallback and must still be correct.
        /// </summary>
        /// <remarks>
        /// This is the same branch an AOT runtime lands on when it refuses to close the generic
        /// builder, so it is the fallback's only direct coverage.
        /// </remarks>
        [Test]
        public void CreateTypedArrayFallsBackForAValueTypedElement()
        {
            List<object> source = new() { 7, 9, 11 };

            Array built = ReflectionHelpers.CreateTypedArray(typeof(int), source, 3);

            Assert.AreEqual(typeof(int[]), built.GetType());
            Assert.AreEqual(3, built.Length);
            Assert.AreEqual(7, built.GetValue(0));
            Assert.AreEqual(9, built.GetValue(1));
            Assert.AreEqual(11, built.GetValue(2));
        }

        /// <summary>
        /// An interface element type must close the builder just as a class does.
        /// </summary>
        [Test]
        public void CreateTypedArraySupportsAnInterfaceElementType()
        {
            GameObject host = Track(new GameObject("TypedArrayInterfaceHost"));
            List<Component> source = new() { host.AddComponent<TestInterfaceComponent>() };

            Array built = ReflectionHelpers.CreateTypedArray(typeof(ITestInterface), source, 1);

            Assert.AreEqual(typeof(ITestInterface[]), built.GetType());
            Assert.AreSame(source[0], built.GetValue(0));
        }
    }
}
