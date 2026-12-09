// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.SceneManagement;
    using UnityEngine.UI;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Tests.DataStructures;

    /// <summary>
    /// What every built-in JSON converter, protobuf-net surrogate and WallstopProto marshal restores
    /// when a payload omits every field, beside the value the real type is constructed with.
    /// </summary>
    /// <remarks>
    /// The empty payload is <c>{}</c> for a JSON object, <c>[]</c> for a JSON array, the empty
    /// string or <c>null</c> for a JSON scalar, and zero bytes for a protobuf message. A protobuf
    /// row also decodes a present-but-empty sub-message through <see cref="OmittedValueVolume"/>.
    /// </remarks>
    internal static class OmittedValueInventory
    {
        internal const string NoWireDefault = "none";

        internal const string NoSupportLimit = "none";

        internal const string MatchesReason = "omitted fields restore the construction default";

        internal const string ProtobufNetAotLimit =
            "skipped under IL2CPP; AOT players use WallstopProto";

        internal const string WriteOnlyLimit = "write-only: the platform owns every field";

        internal const string PlaneGapReason =
            "no built-in Plane contract; use JSON or a consumer surrogate";

        private const string NotAGeneratedMemberLimit =
            "a generated WallstopProto contract cannot declare it as a member (WPROTO003)";

        internal static readonly IReadOnlyList<OmittedValueRow> Rows = Build();

        internal static string DisplayName(Type type)
        {
            if (!type.IsGenericType)
            {
                return type.Name;
            }

            string name = type.Name;
            int tick = name.IndexOf('`');
            StringBuilder builder = new(tick < 0 ? name : name.Substring(0, tick));
            foreach (Type argument in type.GetGenericArguments())
            {
                builder.Append(DisplayName(argument));
            }

            return builder.ToString();
        }

        internal static Type FamilyOf(Type type)
        {
            return type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        }

        internal static string Describe(object value)
        {
            if (value == null)
            {
                return "null";
            }

            try
            {
                return value.GetType().Name + " " + Serializer.JsonStringify(value);
            }
            catch (Exception)
            {
                return value.GetType().Name + " " + value;
            }
        }

        /* A protobuf sub-message at the given field number with zero length: a key and a 0x00 length. */
        internal static byte[] EmptyMember(int fieldNumber)
        {
            List<byte> bytes = new();
            uint key = (uint)(fieldNumber << 3) | 2u;
            while (0x80u <= key)
            {
                bytes.Add((byte)(key | 0x80u));
                key >>= 7;
            }

            bytes.Add((byte)key);
            bytes.Add(0);
            return bytes.ToArray();
        }

        private static bool DefaultEquivalent(object expected, object actual)
        {
            if (
                expected is IEnumerable expectedItems
                && actual is IEnumerable actualItems
                && expected is not string
            )
            {
                IEnumerator left = expectedItems.GetEnumerator();
                IEnumerator right = actualItems.GetEnumerator();
                while (true)
                {
                    bool leftMoved = left.MoveNext();
                    bool rightMoved = right.MoveNext();
                    if (leftMoved != rightMoved)
                    {
                        return false;
                    }

                    if (!leftMoved)
                    {
                        return true;
                    }

                    if (!Equals(left.Current, right.Current))
                    {
                        return false;
                    }
                }
            }

            return Equals(expected, actual);
        }

        private static Func<object, object, bool> Typed<T>(Func<T, T, bool> equivalent)
        {
            if (equivalent == null)
            {
                return DefaultEquivalent;
            }

            return (expected, actual) =>
                expected == null || actual == null
                    ? expected == null && actual == null
                    : expected is T left && actual is T right && equivalent(left, right);
        }

        private static OmittedValueRow Json<T>(
            OmittedValueDisposition disposition,
            string payload,
            Func<T> expected,
            string constructionDefault,
            string result,
            string wireDefault = NoWireDefault,
            string limits = NoSupportLimit,
            string reason = MatchesReason,
            Func<T, T, bool> equivalent = null,
            bool refuses = false
        )
        {
            OmittedValueEntryPoint[] entryPoints =
            {
                new(
                    "Serializer.JsonDeserialize string Normal",
                    () => Serializer.JsonDeserialize<T>(payload),
                    true
                ),
                new(
                    "Serializer.JsonDeserialize string Pretty",
                    () =>
                        Serializer.JsonDeserialize<T>(
                            payload,
                            null,
                            Serializer.CreatePrettyJsonOptions()
                        ),
                    true
                ),
                new(
                    "Serializer.JsonDeserialize UTF-8 bytes Normal",
                    () => Serializer.JsonDeserialize<T>(Encoding.UTF8.GetBytes(payload)),
                    true
                ),
                new(
                    "Serializer.JsonDeserializeFast",
                    () => Serializer.JsonDeserializeFast<T>(Encoding.UTF8.GetBytes(payload)),
                    true
                ),
            };
            return new OmittedValueRow(
                typeof(T),
                OmittedValueBackend.Json,
                disposition,
                payload,
                constructionDefault,
                result,
                wireDefault,
                limits,
                reason,
                refuses,
                expected == null ? null : () => expected(),
                Typed(equivalent),
                entryPoints
            );
        }

        private static T ProtobufNetDecode<T>(byte[] bytes)
        {
            ProtobufUnityModel.EnsureInitialized();
            using MemoryStream stream = new(bytes);
            return ProtoBuf.Serializer.Deserialize<T>(stream);
        }

        private static T WProtoDecode<T>(byte[] bytes)
        {
            if (!WProtoFacade.TryDeserialize(bytes, out T value))
            {
                throw new InvalidOperationException(
                    $"{nameof(WProtoFacade)}.{nameof(WProtoFacade.TryDeserialize)} returned false for {typeof(T).Name}."
                );
            }

            return value;
        }

        private static OmittedValueVolume DecodeVolume(OmittedValueBackend backend, byte[] bytes)
        {
            switch (backend)
            {
                case OmittedValueBackend.ProtobufNet:
                    return ProtobufNetDecode<OmittedValueVolume>(bytes);
                case OmittedValueBackend.WallstopProto:
                    return WProtoDecode<OmittedValueVolume>(bytes);
                default:
                    return Serializer.ProtoDeserialize<OmittedValueVolume>(bytes);
            }
        }

        /* Each payload names the bytes it feeds, so one row can cover several encodings of "empty". */
        private static OmittedValueEntryPoint[] ProtoEntryPoints<T>(
            OmittedValueBackend backend,
            Func<OmittedValueVolume, T> member,
            int fieldNumber,
            bool zeroByteRoot,
            bool emptyRootField
        )
        {
            List<KeyValuePair<string, byte[]>> roots = new();
            if (zeroByteRoot)
            {
                roots.Add(new KeyValuePair<string, byte[]>("root", Array.Empty<byte>()));
            }

            if (emptyRootField)
            {
                roots.Add(new KeyValuePair<string, byte[]>("root empty field 1", EmptyMember(1)));
            }

            byte[] memberBytes = member == null ? null : EmptyMember(fieldNumber);
            List<OmittedValueEntryPoint> entryPoints = new();
            foreach (KeyValuePair<string, byte[]> root in roots)
            {
                byte[] bytes = root.Value;
                switch (backend)
                {
                    case OmittedValueBackend.ProtobufNet:
                        entryPoints.Add(
                            new(
                                "ProtoBuf.Serializer.Deserialize " + root.Key,
                                () => ProtobufNetDecode<T>(bytes),
                                false
                            )
                        );
                        break;
                    case OmittedValueBackend.WallstopProto:
                        entryPoints.Add(
                            new(
                                "WProtoFacade.TryDeserialize " + root.Key,
                                () => WProtoDecode<T>(bytes),
                                false
                            )
                        );
                        break;
                    default:
                        entryPoints.Add(
                            new(
                                "Serializer.ProtoDeserialize " + root.Key,
                                () => Serializer.ProtoDeserialize<T>(bytes),
                                true
                            )
                        );
                        break;
                }
            }

            if (member != null)
            {
                switch (backend)
                {
                    case OmittedValueBackend.ProtobufNet:
                        entryPoints.Add(
                            new(
                                "ProtoBuf.Serializer.Deserialize member",
                                () => member(ProtobufNetDecode<OmittedValueVolume>(memberBytes)),
                                false
                            )
                        );
                        break;
                    case OmittedValueBackend.WallstopProto:
                        entryPoints.Add(
                            new(
                                "WProtoFacade.TryDeserialize member",
                                () => member(WProtoDecode<OmittedValueVolume>(memberBytes)),
                                false
                            )
                        );
                        break;
                    default:
                        entryPoints.Add(
                            new(
                                "Serializer.ProtoDeserialize member",
                                () =>
                                    member(
                                        Serializer.ProtoDeserialize<OmittedValueVolume>(memberBytes)
                                    ),
                                true
                            )
                        );
                        break;
                }
            }

            return entryPoints.ToArray();
        }

        private static string DescribeProtoPayload(
            int fieldNumber,
            bool hasMember,
            bool zeroByteRoot,
            bool emptyRootField
        )
        {
            List<string> parts = new();
            if (zeroByteRoot)
            {
                parts.Add("zero bytes");
            }

            if (emptyRootField)
            {
                parts.Add("root with empty field 1");
            }

            if (hasMember)
            {
                parts.Add("empty sub-message at field " + fieldNumber);
            }

            return string.Join("; ", parts);
        }

        private static OmittedValueRow Proto<T>(
            OmittedValueBackend backend,
            OmittedValueDisposition disposition,
            Func<T> expected,
            string constructionDefault,
            string result,
            Func<OmittedValueVolume, T> member = null,
            int fieldNumber = 0,
            string wireDefault = NoWireDefault,
            string limits = NoSupportLimit,
            string reason = MatchesReason,
            Func<T, T, bool> equivalent = null,
            bool refuses = false,
            bool zeroByteRoot = true,
            bool emptyRootField = false,
            string variant = null
        )
        {
            string effectiveLimits =
                backend == OmittedValueBackend.ProtobufNet
                    ? (
                        string.Equals(limits, NoSupportLimit, StringComparison.Ordinal)
                            ? ProtobufNetAotLimit
                            : limits + "; " + ProtobufNetAotLimit
                    )
                    : limits;
            return new OmittedValueRow(
                typeof(T),
                backend,
                disposition,
                DescribeProtoPayload(fieldNumber, member != null, zeroByteRoot, emptyRootField),
                constructionDefault,
                result,
                wireDefault,
                effectiveLimits,
                reason,
                refuses,
                expected == null ? null : () => expected(),
                Typed(equivalent),
                ProtoEntryPoints(backend, member, fieldNumber, zeroByteRoot, emptyRootField),
                variant,
                member == null ? null : volume => member(volume),
                member == null ? null : () => DecodeVolume(backend, Array.Empty<byte>())
            );
        }

        /* The same surrogate serves protobuf-net, WallstopProto and the hybrid Serializer. */
        private static void Surrogated<T>(
            List<OmittedValueRow> rows,
            Func<OmittedValueVolume, T> member,
            int fieldNumber,
            string constructionDefault,
            string limits = NoSupportLimit,
            Func<T, T, bool> equivalent = null
        )
        {
            rows.Add(
                Proto(
                    OmittedValueBackend.ProtobufNet,
                    OmittedValueDisposition.Matches,
                    () => default(T),
                    constructionDefault,
                    constructionDefault,
                    member,
                    fieldNumber,
                    limits: limits,
                    equivalent: equivalent
                )
            );
            rows.Add(
                Proto(
                    OmittedValueBackend.WallstopProto,
                    OmittedValueDisposition.Matches,
                    () => default(T),
                    constructionDefault,
                    constructionDefault,
                    member,
                    fieldNumber,
                    limits: limits,
                    equivalent: equivalent
                )
            );
            rows.Add(
                Proto(
                    OmittedValueBackend.Hybrid,
                    OmittedValueDisposition.Matches,
                    () => default(T),
                    constructionDefault,
                    constructionDefault,
                    member,
                    fieldNumber,
                    limits: limits,
                    equivalent: equivalent
                )
            );
        }

        /* Root marshals registered only with WallstopProto, which the hybrid Serializer tries first. */
        private static void Marshalled<T>(
            List<OmittedValueRow> rows,
            OmittedValueDisposition disposition,
            Func<T> expected,
            string constructionDefault,
            string result,
            string wireDefault = NoWireDefault,
            string reason = MatchesReason,
            Func<T, T, bool> equivalent = null
        )
        {
            rows.Add(
                Proto(
                    OmittedValueBackend.WallstopProto,
                    disposition,
                    expected,
                    constructionDefault,
                    result,
                    wireDefault: wireDefault,
                    reason: reason,
                    equivalent: equivalent
                )
            );
            rows.Add(
                Proto(
                    OmittedValueBackend.Hybrid,
                    disposition,
                    expected,
                    constructionDefault,
                    result,
                    wireDefault: wireDefault,
                    reason: reason,
                    equivalent: equivalent
                )
            );
        }

        /* Formatters and root marshals registered through the WallstopProto providers at startup. */
        private static void Provided<T>(
            List<OmittedValueRow> rows,
            OmittedValueDisposition disposition,
            Func<T> expected,
            string constructionDefault,
            string result,
            Func<OmittedValueVolume, T> member = null,
            int fieldNumber = 0,
            string wireDefault = NoWireDefault,
            string limits = NoSupportLimit,
            string reason = MatchesReason,
            Func<T, T, bool> equivalent = null,
            bool refuses = false,
            bool zeroByteRoot = true,
            bool emptyRootField = false,
            string variant = null
        )
        {
            rows.Add(
                Proto(
                    OmittedValueBackend.WallstopProto,
                    disposition,
                    expected,
                    constructionDefault,
                    result,
                    member,
                    fieldNumber,
                    wireDefault,
                    limits,
                    reason,
                    equivalent,
                    refuses,
                    zeroByteRoot,
                    emptyRootField,
                    variant
                )
            );
            rows.Add(
                Proto(
                    OmittedValueBackend.Hybrid,
                    disposition,
                    expected,
                    constructionDefault,
                    result,
                    member,
                    fieldNumber,
                    wireDefault,
                    limits,
                    reason,
                    equivalent,
                    refuses,
                    zeroByteRoot,
                    emptyRootField,
                    variant
                )
            );
        }

        private static bool SameDateTime(DateTime left, DateTime right)
        {
            return left.Ticks == right.Ticks && left.Kind == right.Kind;
        }

        private static bool SameUri(Uri left, Uri right)
        {
            if (left == null || right == null)
            {
                return left == null && right == null;
            }

            return left.IsAbsoluteUri == right.IsAbsoluteUri
                && string.Equals(
                    left.OriginalString,
                    right.OriginalString,
                    StringComparison.Ordinal
                );
        }

        private static bool SameRectOffset(RectOffset left, RectOffset right)
        {
            return left.left == right.left
                && left.right == right.right
                && left.top == right.top
                && left.bottom == right.bottom;
        }

        private static bool SameCurve(AnimationCurve left, AnimationCurve right)
        {
            if (
                left.preWrapMode != right.preWrapMode
                || left.postWrapMode != right.postWrapMode
                || left.length != right.length
            )
            {
                return false;
            }

            Keyframe[] leftKeys = left.keys;
            Keyframe[] rightKeys = right.keys;
            for (int i = 0; i < leftKeys.Length; ++i)
            {
                if (!leftKeys[i].Equals(rightKeys[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameGradient(Gradient left, Gradient right)
        {
            return left.mode == right.mode
                && DefaultEquivalent(left.colorKeys, right.colorKeys)
                && DefaultEquivalent(left.alphaKeys, right.alphaKeys);
        }

        private static bool SameBitSet(BitSet left, BitSet right)
        {
            return left.Capacity == right.Capacity && left.CountSetBits() == right.CountSetBits();
        }

        private static bool SameDeque(Deque<int> left, Deque<int> right)
        {
            return left.Capacity == right.Capacity && DefaultEquivalent(left, right);
        }

        private static bool SameCyclicBuffer(CyclicBuffer<int> left, CyclicBuffer<int> right)
        {
            return left.Capacity == right.Capacity && DefaultEquivalent(left, right);
        }

        private static bool SameSparseSet(SparseSet left, SparseSet right)
        {
            return left.Capacity == right.Capacity && left.Count == right.Count;
        }

        private static IReadOnlyList<OmittedValueRow> Build()
        {
            List<OmittedValueRow> rows = new();
            AddJsonRows(rows);
            AddSurrogateRows(rows);
            AddMarshalRows(rows);
            AddProviderRows(rows);
            AddScalarRows(rows);
            AddSupportGapRows(rows);
            return rows;
        }

        private static void AddJsonRows(List<OmittedValueRow> rows)
        {
            const string Zero = "every field 0";
            const string Infinity =
                "non-finite components need the Normal or Pretty infinity tokens";

            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Vector2),
                    Zero,
                    Zero,
                    limits: Infinity
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Vector3),
                    Zero,
                    Zero,
                    limits: Infinity
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Vector4),
                    Zero,
                    Zero,
                    limits: Infinity
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(Vector2Int), Zero, Zero)
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(Vector3Int), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Matrix4x4),
                    "every element 0",
                    "every element 0"
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(Quaternion), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(LayerMask),
                    "mask 0",
                    "mask 0"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Resolution),
                    "width, height and refresh rate 0",
                    "width, height and refresh rate 0"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new RenderTextureDescriptor(0, 0),
                    "Unity's RenderTextureDescriptor(0, 0) constructor values",
                    "Unity's RenderTextureDescriptor(0, 0) constructor values"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(ParticleSystem.MinMaxCurve),
                    "Constant mode, every field 0, no curves",
                    "Constant mode, every field 0, no curves"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(ParticleSystem.MinMaxGradient),
                    "Color mode, clear colors, no gradients",
                    "Color mode, clear colors, no gradients"
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(ColorBlock), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(BoundingSphere),
                    Zero,
                    Zero
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(RaycastHit), Zero, Zero)
            );
            rows.Add(
                Json<Touch>(
                    OmittedValueDisposition.Deliberate,
                    "{}",
                    null,
                    Zero,
                    "refused",
                    limits: WriteOnlyLimit,
                    reason: "Touch is written for diagnostics; reading one is refused",
                    refuses: true
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Scene),
                    "invalid scene handle",
                    "invalid scene handle",
                    limits: "restores only a scene loaded in the current session"
                )
            );
            rows.Add(Json(OmittedValueDisposition.Matches, "{}", () => default(Pose), Zero, Zero));
            rows.Add(Json(OmittedValueDisposition.Matches, "{}", () => default(Plane), Zero, Zero));
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Ray),
                    Zero,
                    Zero,
                    limits: "a nonzero direction is normalized, as Unity's setter does"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Ray2D),
                    Zero,
                    Zero,
                    limits: "a nonzero direction is normalized, as Unity's setter does"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new RectOffset(),
                    "new RectOffset(): every side 0",
                    "every side 0",
                    equivalent: SameRectOffset
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(RangeInt), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Hash128),
                    "all 128 bits 0",
                    "all 128 bits 0"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new AnimationCurve(),
                    "new AnimationCurve(): no keys, ClampForever wrap modes",
                    "no keys, ClampForever wrap modes",
                    equivalent: SameCurve
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new Gradient(),
                    "new Gradient(): white opaque keys at 0 and 1, Blend",
                    "white opaque keys at 0 and 1, Blend",
                    equivalent: SameGradient
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(SphericalHarmonicsL2),
                    "all 27 coefficients 0",
                    "all 27 coefficients 0",
                    limits: "a present coefficient array must hold exactly 27 values"
                )
            );
            rows.Add(
                Json<Type>(
                    OmittedValueDisposition.Matches,
                    "\"\"",
                    () => null,
                    "null",
                    "null",
                    limits: "an unresolvable name reads as null"
                )
            );
            rows.Add(
                Json<GameObject>(
                    OmittedValueDisposition.Deliberate,
                    "{}",
                    null,
                    "null",
                    "refused",
                    limits: "write-only: a scene object cannot be rebuilt from JSON",
                    reason: "GameObject is written for diagnostics; reading one is refused",
                    refuses: true
                )
            );
            rows.Add(Json(OmittedValueDisposition.Matches, "{}", () => default(Color), Zero, Zero));
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(Color32), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Rect),
                    Zero,
                    Zero,
                    limits: "x and y must be finite; width and height accept infinity tokens"
                )
            );
            rows.Add(
                Json(OmittedValueDisposition.Matches, "{}", () => default(RectInt), Zero, Zero)
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(Bounds),
                    Zero,
                    Zero,
                    limits: "a present center or size must carry x, y and z"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(BoundsInt),
                    Zero,
                    Zero,
                    limits: "a present position or size must carry x, y and z"
                )
            );

            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(WGuid),
                    "empty GUID",
                    "empty GUID"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Deliberate,
                    "{}",
                    () => new Range<int>(0, 0),
                    "min and max 0, both ends exclusive",
                    "min and max 0, both ends inclusive",
                    wireDefault: "startInclusive and endInclusive true, the constructor's defaults",
                    reason: "omitted inclusivity follows the Range constructor's optional parameters"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(FastVector2Int),
                    Zero,
                    Zero
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(FastVector3Int),
                    Zero,
                    Zero
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Deliberate,
                    "{}",
                    () => new BitSet(64),
                    "no public parameterless constructor; capacity must be positive",
                    "capacity 64, no bits set",
                    wireDefault: "capacity 64 when omitted or 0",
                    reason: "BitSet cannot hold zero capacity, so the wire uses its default capacity",
                    equivalent: SameBitSet
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => default(ImmutableBitSet),
                    "capacity 0, no bits set",
                    "capacity 0, no bits set"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "[]",
                    () => new Deque<int>(Deque<int>.DefaultCapacity),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new CyclicBuffer<int>(0),
                    "capacity 0, empty",
                    "capacity 0, empty",
                    equivalent: SameCyclicBuffer
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "[]",
                    () => new SerializableList<int>(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "[]",
                    () => new SerializableHashSet<int>(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "[]",
                    () => new SerializableSortedSet<int>(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new SerializableDictionary<int, int>(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () =>
                        new SerializableDictionary<
                            int,
                            int,
                            SerializableDictionaryTests.IntCache
                        >(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () => new SerializableSortedDictionary<int, int>(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "{}",
                    () =>
                        new SerializableSortedDictionary<
                            int,
                            int,
                            SerializableDictionaryTests.IntCache
                        >(),
                    "empty",
                    "empty"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "null",
                    () => default(SerializableNullable<int>),
                    "no value",
                    "no value"
                )
            );
            rows.Add(
                Json(
                    OmittedValueDisposition.Matches,
                    "null",
                    () => default(SerializableType),
                    "empty type",
                    "empty type"
                )
            );
        }

        private static void AddSurrogateRows(List<OmittedValueRow> rows)
        {
            const string Zero = "every field 0";
            Surrogated(rows, volume => volume.vector2.Value, 1, Zero);
            Surrogated(rows, volume => volume.vector3.Value, 2, Zero);
            Surrogated(rows, volume => volume.vector4.Value, 3, Zero);
            Surrogated(rows, volume => volume.matrix4x4.Value, 4, "every element 0");
            Surrogated(
                rows,
                volume => volume.keyframe.Value,
                5,
                "time, value, tangents and weights 0, weightedMode None"
            );
            Surrogated(rows, volume => volume.boneWeight.Value, 6, "weights and bone indices 0");
            Surrogated(rows, volume => volume.quaternion.Value, 7, Zero);
            Surrogated(rows, volume => volume.color.Value, 8, Zero);
            Surrogated(rows, volume => volume.color32.Value, 9, Zero);
            Surrogated(rows, volume => volume.rect.Value, 10, Zero);
            Surrogated(rows, volume => volume.rectInt.Value, 11, Zero);
            Surrogated(
                rows,
                volume => volume.bounds.Value,
                12,
                Zero,
                limits: "finite extents above float.MaxValue / 2 use extent tags 7-9"
            );
            Surrogated(rows, volume => volume.boundsInt.Value, 13, Zero);
            Surrogated(rows, volume => volume.vector2Int.Value, 14, Zero);
            Surrogated(rows, volume => volume.vector3Int.Value, 15, Zero);
            Surrogated(
                rows,
                volume => volume.resolution.Value,
                16,
                "width, height and refresh rate 0",
                limits: "Unity 2021.3 keeps only the rounded whole-hertz rate"
            );
            Surrogated<FastVector2Int>(rows, null, 0, Zero, limits: NotAGeneratedMemberLimit);
            Surrogated<FastVector3Int>(rows, null, 0, Zero, limits: NotAGeneratedMemberLimit);
            Surrogated(
                rows,
                volume => volume.parabola.Value,
                17,
                "length, coefficients and height 0"
            );
            Surrogated(rows, volume => volume.immutableBitSet.Value, 18, "capacity 0, no bits set");
        }

        private static void AddMarshalRows(List<OmittedValueRow> rows)
        {
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new SerializableHashSet<int>(),
                "empty",
                "empty"
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new SerializableSortedSet<int>(),
                "empty",
                "empty"
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new SerializableDictionary<int, int>(),
                "empty",
                "empty"
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new SerializableSortedDictionary<int, int>(),
                "empty",
                "empty"
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new Deque<int>(Deque<int>.DefaultCapacity),
                "empty",
                "empty",
                wireDefault: "capacity 16 when omitted and no items",
                equivalent: SameDeque
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => new CyclicBuffer<int>(0),
                "capacity 0, empty",
                "capacity 0, empty",
                equivalent: SameCyclicBuffer
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Deliberate,
                () => new SparseSet(1),
                "no public parameterless constructor; universe size must be positive",
                "universe size 1, empty",
                wireDefault: "universe size inferred from elements, at least 1",
                reason: "SparseSet cannot hold an empty universe, so the wire infers the smallest one",
                equivalent: SameSparseSet
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => default(ValueTuple<int, int>),
                "both items 0",
                "both items 0"
            );
            Marshalled(
                rows,
                OmittedValueDisposition.Matches,
                () => default(ValueTuple<int, int, int>),
                "every item 0",
                "every item 0"
            );
        }

        private static void AddProviderRows(List<OmittedValueRow> rows)
        {
            const string Epoch = "1970-01-01T00:00:00, Unspecified kind";
            const string MinDate = "0001-01-01T00:00:00, Unspecified kind";
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(DateTime),
                MinDate,
                MinDate,
                equivalent: SameDateTime,
                variant: "ZeroBytes"
            );
            Provided(
                rows,
                OmittedValueDisposition.Deliberate,
                () => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified),
                MinDate,
                Epoch,
                volume => volume.dateTime,
                19,
                wireDefault: "an empty DateTime message is the 1970-01-01 epoch, as protobuf-net reads it",
                reason: "a present DateTime message with no fields restores the protobuf-net epoch",
                equivalent: SameDateTime,
                zeroByteRoot: false,
                emptyRootField: true,
                variant: "EmptyMessage"
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(TimeSpan),
                "zero duration",
                "zero duration",
                volume => volume.timeSpan,
                20,
                emptyRootField: true
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(Guid),
                "Guid.Empty",
                "Guid.Empty",
                volume => volume.guid,
                21,
                emptyRootField: true
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(decimal),
                "0",
                "0",
                volume => volume.decimalValue,
                22,
                emptyRootField: true
            );
            Provided<Uri>(
                rows,
                OmittedValueDisposition.Matches,
                () => null,
                "null",
                "null",
                equivalent: SameUri,
                variant: "ZeroBytes"
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => new Uri(string.Empty, UriKind.Relative),
                "new Uri(\"\", UriKind.Relative)",
                "new Uri(\"\", UriKind.Relative)",
                volume => volume.uri,
                23,
                limits: "protobuf-net reads the same bytes as null",
                equivalent: SameUri,
                zeroByteRoot: false,
                emptyRootField: true,
                variant: "EmptyMessage"
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(char),
                "U+0000",
                "U+0000",
                emptyRootField: true
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(WGuid),
                "empty GUID",
                "empty GUID",
                limits: NotAGeneratedMemberLimit
            );
            Provided(
                rows,
                OmittedValueDisposition.Matches,
                () => default(RandomState),
                "every field 0, no payload",
                "every field 0, no payload",
                limits: NotAGeneratedMemberLimit
            );
        }

        /*
         * A scalar is a tagged-member shape: WallstopProto has no bare-root contract for one, so its
         * empty root is a deliberate refusal. char is the exception, because a shipped root marshal
         * serves its bare root; that row records the marshal, not the scalar formatter. The hybrid
         * serializer wraps a root scalar and restores the protobuf default, which is the same as the
         * construction default except for the two length-delimited shapes, where an empty payload is
         * empty rather than null.
         */
        private static void Scalar<T>(
            List<OmittedValueRow> rows,
            string constructionDefault,
            Func<T> hybridExpected = null,
            string hybridResult = null,
            string hybridWireDefault = NoWireDefault,
            string hybridReason = MatchesReason,
            OmittedValueDisposition hybridDisposition = OmittedValueDisposition.Matches,
            bool wallstopProtoRoot = false,
            string wallstopProtoLimits = NoSupportLimit
        )
        {
            Func<T> expected = wallstopProtoRoot ? () => default(T) : null;
            rows.Add(
                Proto(
                    OmittedValueBackend.WallstopProto,
                    wallstopProtoRoot
                        ? OmittedValueDisposition.Matches
                        : OmittedValueDisposition.Deliberate,
                    expected,
                    constructionDefault,
                    wallstopProtoRoot ? constructionDefault : "refused: no bare-root contract",
                    wireDefault: wallstopProtoRoot
                        ? NoWireDefault
                        : "a scalar is written as a tagged member, never as a root",
                    limits: wallstopProtoLimits,
                    reason: wallstopProtoRoot
                        ? MatchesReason
                        : "WallstopProto serves a scalar as a tagged member; a bare root has no wire form",
                    refuses: !wallstopProtoRoot,
                    variant: "ScalarRoot"
                )
            );
            rows.Add(
                Proto(
                    OmittedValueBackend.Hybrid,
                    hybridDisposition,
                    hybridExpected ?? (() => default(T)),
                    constructionDefault,
                    hybridResult ?? constructionDefault,
                    wireDefault: hybridWireDefault,
                    reason: hybridReason,
                    variant: "ScalarRoot"
                )
            );
        }

        private static void AddScalarRows(List<OmittedValueRow> rows)
        {
            const string Zero = "0";
            Scalar<int>(rows, Zero);
            Scalar<long>(rows, Zero);
            Scalar<uint>(rows, Zero);
            Scalar<ulong>(rows, Zero);
            Scalar<short>(rows, Zero);
            Scalar<ushort>(rows, Zero);
            Scalar<sbyte>(rows, Zero);
            Scalar<byte>(rows, Zero);
            Scalar<char>(
                rows,
                "U+0000",
                wallstopProtoRoot: true,
                wallstopProtoLimits: "a shipped root marshal serves a bare char root; the scalar formatter itself is member-only"
            );
            Scalar<bool>(rows, "false");
            Scalar<float>(rows, Zero);
            Scalar<double>(rows, Zero);
            Scalar<string>(
                rows,
                "null",
                hybridExpected: () => string.Empty,
                hybridResult: "the empty string",
                hybridWireDefault: "the empty string",
                hybridReason: "an empty root payload is the protobuf empty string, not null",
                hybridDisposition: OmittedValueDisposition.Deliberate
            );
            Scalar<byte[]>(
                rows,
                "null",
                hybridExpected: () => Array.Empty<byte>(),
                hybridResult: "empty",
                hybridWireDefault: "an empty array",
                hybridReason: "an empty root payload is the protobuf empty length-delimited value, not null",
                hybridDisposition: OmittedValueDisposition.Deliberate
            );
        }

        private static void AddSupportGapRows(List<OmittedValueRow> rows)
        {
            const string Zero = "every field 0";
            rows.Add(
                Proto<Plane>(
                    OmittedValueBackend.ProtobufNet,
                    OmittedValueDisposition.SupportGap,
                    null,
                    Zero,
                    "refused: no contract",
                    reason: PlaneGapReason,
                    refuses: true
                )
            );
            rows.Add(
                Proto<Plane>(
                    OmittedValueBackend.WallstopProto,
                    OmittedValueDisposition.SupportGap,
                    null,
                    Zero,
                    "refused: no formatter",
                    reason: PlaneGapReason,
                    refuses: true
                )
            );
            rows.Add(
                Proto<Plane>(
                    OmittedValueBackend.Hybrid,
                    OmittedValueDisposition.SupportGap,
                    null,
                    Zero,
                    "refused: no formatter or contract",
                    reason: PlaneGapReason,
                    refuses: true
                )
            );
        }
    }
}
