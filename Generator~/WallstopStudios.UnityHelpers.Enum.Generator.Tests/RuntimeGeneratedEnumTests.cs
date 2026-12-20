// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Enum.Generator.Tests
{
    using System;
    using System.Globalization;
    using System.Reflection;
    using System.Reflection.Emit;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;

    [TestFixture]
    public sealed class RuntimeGeneratedEnumTests
    {
        private static Type CreateEnum(
            string name,
            Type underlyingType,
            bool flags,
            params int[] values
        )
        {
            AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("EnumGeneratorDynamic" + Guid.NewGuid().ToString("N")),
                AssemblyBuilderAccess.Run
            );
            ModuleBuilder module = assembly.DefineDynamicModule("Dynamic");
            EnumBuilder builder = module.DefineEnum(
                name + Guid.NewGuid().ToString("N"),
                TypeAttributes.Public,
                underlyingType
            );
            if (flags)
            {
                builder.SetCustomAttribute(
                    new CustomAttributeBuilder(
                        typeof(FlagsAttribute).GetConstructor(Type.EmptyTypes),
                        Array.Empty<object>()
                    )
                );
            }
            for (int index = 0; index < values.Length; ++index)
            {
                object literal =
                    underlyingType == typeof(bool) ? values[index] != 0
                    : underlyingType == typeof(char) ? (char)values[index]
                    : Convert.ChangeType(
                        values[index],
                        underlyingType,
                        CultureInfo.InvariantCulture
                    );
                builder.DefineLiteral("V" + index, literal);
            }
            return builder.CreateType();
        }

        private static object[] ToObjects(Array values)
        {
            object[] result = new object[values.Length];
            for (int index = 0; index < values.Length; ++index)
            {
                result[index] = values.GetValue(index);
            }
            return result;
        }

        [Test]
        public void RuntimeGeneratedEnumUsesTheGeneralizedPath()
        {
            Type enumType = CreateEnum("IntDynamic", typeof(int), false, 0, 1, 2, 4, 7);
            object[] values = Enum.GetValues(enumType) is Array array
                ? ToObjects(array)
                : Array.Empty<object>();
            Assert.That(values.Length, Is.EqualTo(5));
            Assert.That(EnumValues.Of(enumType).Length, Is.EqualTo(5));

            Type valuesType = typeof(EnumValues<>).MakeGenericType(enumType);
            MethodInfo isDefined = valuesType.GetMethod("IsDefined");
            Type nameType = typeof(EnumNameCache<>).MakeGenericType(enumType);
            MethodInfo toName = nameType.GetMethod("ToCachedName");
            Assert.That(isDefined, Is.Not.Null);
            Assert.That(toName, Is.Not.Null);

            foreach (object value in values)
            {
                Assert.That(
                    isDefined.Invoke(null, new[] { value }),
                    Is.EqualTo(Enum.IsDefined(enumType, value)),
                    value.ToString()
                );
                Assert.That(toName.Invoke(null, new[] { value }), Is.EqualTo(value.ToString()));
                Enum boxed = (Enum)value;
                Assert.That(boxed.TryConvertToUInt64(out _), Is.True);
            }
        }

        [TestCase(typeof(sbyte))]
        [TestCase(typeof(int))]
        public void DelegatedTypesKeepNamesAndSignedValuesAligned(Type underlyingType)
        {
            Type type = CreateEnum("Signed", underlyingType, false, -1, 0, 1);
            Type delegated = new TypeDelegator(type);
            ReadOnlySpan<string> labels = EnumValues.GetNamesInDeclarationOrder(delegated);
            CollectionAssert.AreEqual(new[] { "V0", "V1", "V2" }, labels.ToArray());
            Assert.That(labels == EnumValues.GetNamesInDeclarationOrder(type), Is.True);
            Assert.That(EnumValues.TryGetNames(delegated, out ReadOnlySpan<string> names), Is.True);
            string[] expected = Enum.GetNames(type);
            CollectionAssert.AreEqual(expected, names.ToArray());
            Assert.That(names == EnumValues.GetNames(type), Is.True);
            Assert.That(EnumValues.Of(delegated), Is.SameAs(EnumValues.Of(type)));
            foreach (string name in expected)
            {
                object value = Enum.Parse(type, name);
                Assert.That(
                    EnumValues.TryParse(type, name.AsSpan(), false, out object parsed),
                    Is.True
                );
                Assert.That(parsed, Is.EqualTo(value), name);
                Assert.That(
                    EnumValues.TryParseWithFallback(
                        delegated,
                        name.AsSpan(),
                        false,
                        out object fallback
                    ),
                    Is.True
                );
                Assert.That(fallback, Is.SameAs(parsed));
            }
            Assert.That(
                EnumValues.TryParseWithFallback(
                    delegated,
                    "-1".AsSpan(),
                    false,
                    out object negative
                ),
                Is.True
            );
            Assert.That(negative, Is.EqualTo(Enum.Parse(type, "-1")));
        }

        [Test]
        public void RuntimeGeneratedFlagsEnumUsesTheGeneralizedFlagCheck()
        {
            Type enumType = CreateEnum("FlagsDynamic", typeof(int), true, 0, 1, 2, 4, 7);
            object[] values = ToObjects((Array)Enum.GetValues(enumType));
            MethodInfo hasFlag = typeof(EnumExtensions)
                .GetMethod("HasFlagNoAlloc")
                .MakeGenericMethod(enumType);

            foreach (object value in values)
            {
                foreach (object flag in values)
                {
                    Assert.That(
                        hasFlag.Invoke(null, new[] { value, flag }),
                        Is.EqualTo(((Enum)value).HasFlag((Enum)flag)),
                        value + " / " + flag
                    );
                }
            }
        }

        [Test]
        public void BooleanEnumWithoutReadableValuesCannotPublishNames()
        {
            Type type = CreateEnum("Boolean", typeof(bool), false, 0, 1);
            Assert.Throws<InvalidOperationException>(() => Enum.GetValues(type));
            Assert.Throws<InvalidOperationException>(() => EnumValues.GetNames(type));
            Assert.Throws<InvalidOperationException>(() =>
                EnumValues.GetNamesInDeclarationOrder(type)
            );
            Assert.That(EnumValues.TryGetNames(type, out ReadOnlySpan<string> names), Is.False);
            Assert.That(names.IsEmpty, Is.True);
            Assert.That(
                EnumValues.TryParse(type, "V0".AsSpan(), false, out object strict),
                Is.False
            );
            Assert.That(strict, Is.Null);
            Assert.That(
                EnumValues.TryParseWithFallback(type, "0".AsSpan(), false, out object parsed),
                Is.False
            );
            Assert.That(parsed, Is.Null);
        }

        [TestCase(typeof(char))]
        [TestCase(typeof(bool))]
        public void UnsupportedUnderlyingTypesFallBackToTheRuntime(Type underlyingType)
        {
            Type enumType;
            try
            {
                enumType = CreateEnum(
                    "Unsupported" + underlyingType.Name,
                    underlyingType,
                    false,
                    0,
                    1
                );
            }
            catch (Exception exception)
                when (exception is ArgumentException
                    || exception is TypeLoadException
                    || exception is NotSupportedException
                )
            {
                Assert.Ignore(
                    "This runtime cannot construct an enum with underlying type "
                        + underlyingType.Name
                );
                return;
            }

            Type valuesType = typeof(EnumValues<>).MakeGenericType(enumType);
            MethodInfo isDefined = valuesType.GetMethod("IsDefined");
            Array declared;
            try
            {
                declared = Enum.GetValues(enumType);
            }
            catch (InvalidOperationException)
            {
                Assert.Ignore(
                    "This runtime cannot enumerate an enum with underlying type "
                        + underlyingType.Name
                );
                return;
            }
            object[] values = ToObjects(declared);
            foreach (object value in values)
            {
                Assert.That(
                    isDefined.Invoke(null, new[] { value }),
                    Is.EqualTo(Enum.IsDefined(enumType, value)),
                    value.ToString()
                );
            }
        }
    }
}
