// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using DataStructure.Adapters;
    using Random;
    using UnityEngine;
    using Utils;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using Object = UnityEngine.Object;
#if !SINGLE_THREADED
    using System.Collections.Concurrent;
#endif
#if UNITY_EDITOR
    using UnityEditor;
    using UnityEditorInternal;
#endif
    /// <summary>
    /// General-purpose utilities and Unity-centric helpers.
    /// </summary>
    /// <remarks>
    /// Scope: Cross-cutting helpers for gameplay, math, pooling, scene, sprites, and layers.
    /// Threading: Unless noted otherwise, methods that touch Unity APIs must run on the main thread.
    /// Performance: Many methods use pooled buffers (see Buffers&lt;T&gt;) to avoid allocations.
    /// </remarks>
    public static partial class Helpers
    {
#if SINGLE_THREADED
        private static readonly Dictionary<
            Type,
            Func<object, object[], object>
        > AwakeMethodsByType = new();
#else
        private static readonly ConcurrentDictionary<
            Type,
            Func<object, object[], object>
        > AwakeMethodsByType = new();
#endif

        internal static readonly Dictionary<string, string[]> CachedLabels = new(
            StringComparer.OrdinalIgnoreCase
        );

        internal static string[] CachedLayerNames = Array.Empty<string>();
        internal static bool LayerCacheInitialized;
        private static readonly Object LogObject = new();
        private static readonly Dictionary<string, Object> ObjectsByTag = new(
            StringComparer.Ordinal
        );

        /// <summary>Gets the first value following a named process argument.</summary>
        /// <param name="name">The exact, case-sensitive argument name; blank names are ignored.</param>
        /// <returns>The following value, or <see langword="null" /> when none exists.</returns>
        /// <remarks>Returns <see langword="null" /> instead of throwing when arguments are unavailable.</remarks>
        public static string GetCommandLineArgument(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            try
            {
                return GetCommandLineArgument(Environment.GetCommandLineArgs(), name);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Gets the first value following a named argument.</summary>
        /// <param name="arguments">The arguments to search.</param>
        /// <param name="name">The exact, case-sensitive argument name; blank names are ignored.</param>
        /// <returns>The following value, or <see langword="null" /> when none exists.</returns>
        public static string GetCommandLineArgument(IReadOnlyList<string> arguments, string name)
        {
            if (arguments == null || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            for (int index = 0; index + 1 < arguments.Count; ++index)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return null;
        }

        /// <summary>Gets every value following a repeated named argument.</summary>
        /// <param name="arguments">The arguments to search.</param>
        /// <param name="name">The exact, case-sensitive argument name; blank names are ignored.</param>
        /// <returns>The values in argument order, or an empty list when none exist.</returns>
        public static List<string> GetCommandLineArguments(
            IReadOnlyList<string> arguments,
            string name
        )
        {
            List<string> values = new();
            if (arguments == null || string.IsNullOrWhiteSpace(name))
            {
                return values;
            }

            for (int index = 0; index + 1 < arguments.Count; ++index)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    values.Add(arguments[index + 1]);
                }
            }

            return values;
        }

        internal static void ResetLayerCache()
        {
            CachedLayerNames = Array.Empty<string>();
            LayerCacheInitialized = false;
        }

#if UNITY_EDITOR
        private static readonly string[] DefaultPrefabSearchFolders =
        {
            "Assets/Prefabs",
            "Assets/Resources",
        };

        private static readonly string[] DefaultScriptableObjectSearchFolders =
        {
            "Assets/Prefabs",
            "Assets/Resources",
            "Assets/TileMaps",
        };

        internal static void HandleProjectChangedForHelpers()
        {
            ResetLayerCache();
            ResetSpriteLabelCache();
        }

        [InitializeOnLoadMethod]
        private static void RegisterProjectChangeHandlers()
        {
            EditorApplication.projectChanged -= HandleProjectChangedForHelpers;
            EditorApplication.projectChanged += HandleProjectChangedForHelpers;
        }
#endif

        /// <summary>
        /// Indicates whether Unity is running in batch mode (no graphics device, command-line mode).
        /// </summary>
        /// <remarks>
        /// Useful for disabling editor-only or interactive-only behavior in build scripts and CI.
        /// </remarks>
        public static bool IsRunningInBatchMode => Application.isBatchMode;

        /// <summary>
        /// Indicates whether the process appears to be running under a CI system.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Checks common CI environment variables including:
        /// <list type="bullet">
        /// <item><description>CI (generic, set by many CI systems)</description></item>
        /// <item><description>GITHUB_ACTIONS (GitHub Actions)</description></item>
        /// <item><description>GITLAB_CI (GitLab CI)</description></item>
        /// <item><description>JENKINS_URL (Jenkins)</description></item>
        /// <item><description>TRAVIS (Travis CI)</description></item>
        /// <item><description>CIRCLECI (CircleCI)</description></item>
        /// <item><description>TF_BUILD (Azure Pipelines)</description></item>
        /// <item><description>TEAMCITY_VERSION (TeamCity)</description></item>
        /// <item><description>BUILDKITE (Buildkite)</description></item>
        /// <item><description>CODEBUILD_BUILD_ID (AWS CodeBuild)</description></item>
        /// <item><description>BITBUCKET_BUILD_NUMBER (Bitbucket Pipelines)</description></item>
        /// <item><description>APPVEYOR (AppVeyor)</description></item>
        /// <item><description>DRONE (Drone CI)</description></item>
        /// <item><description>UNITY_CI (Unity-specific CI)</description></item>
        /// <item><description>UNITY_TESTS (Unity test runner)</description></item>
        /// </list>
        /// </para>
        /// <para>
        /// Environment variables are checked on each access. While this involves system calls,
        /// the overhead is negligible and ensures accurate detection if variables change.
        /// </para>
        /// </remarks>
        public static bool IsRunningInContinuousIntegration
        {
            get
            {
                foreach (string envVar in CiEnvironmentVariables.All)
                {
                    if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(envVar)))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        internal static string[] AllSpriteLabels { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// Checks if a specific environment variable is set to a non-empty, non-whitespace value.
        /// </summary>
        /// <param name="environmentVariableName">The name of the environment variable to check.</param>
        /// <returns>True if the environment variable is set to a non-empty, non-whitespace value; otherwise, false.</returns>
        public static bool IsEnvironmentVariableSet(string environmentVariableName)
        {
            return !string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(environmentVariableName)
            );
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void CLearLayerNames()
        {
            ResetLayerCache();
        }

#if UNITY_EDITOR
        private static bool SpriteLabelCacheInitialized;
#endif

        /// <summary>
        /// Gets all unique sprite labels in the project (Editor only).
        /// </summary>
        /// <remarks>
        /// Returns an empty array in batch/CI or at runtime player. Results are cached and sorted.
        /// </remarks>
        public static string[] GetAllSpriteLabelNames()
        {
            if (IsRunningInContinuousIntegration || IsRunningInBatchMode)
            {
                return Array.Empty<string>();
            }

#if UNITY_EDITOR
            if (SpriteLabelCacheInitialized)
            {
                return AllSpriteLabels;
            }

            using PooledResource<List<string>> labelBuffer = Buffers<string>.List.Get(
                out List<string> labels
            );
            CollectSpriteLabels(labels);
            return AllSpriteLabels;
#else
            return Array.Empty<string>();
#endif
        }

        /// <summary>
        /// Copies all unique sprite labels into <paramref name="destination"/> (Editor only).
        /// </summary>
        /// <param name="destination">Destination list which will be cleared first.</param>
        /// <remarks>
        /// Returns without changes in batch/CI or at runtime player. Results are cached and sorted.
        /// </remarks>
        public static void GetAllSpriteLabelNames(List<string> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();

            if (IsRunningInContinuousIntegration || IsRunningInBatchMode)
            {
                return;
            }

#if UNITY_EDITOR
            string[] cached = SpriteLabelCacheInitialized
                ? AllSpriteLabels
                : GetAllSpriteLabelNames();

            if (cached.Length == 0)
            {
                return;
            }

            destination.AddRange(cached);
#else
            _ = destination;
#endif
        }

        /// <summary>
        /// Gets all defined Unity layer names.
        /// </summary>
        /// <remarks>
        /// Uses InternalEditorUtility.layers in Editor with caching, otherwise queries LayerMask.LayerToName.
        /// </remarks>
        public static string[] GetAllLayerNames()
        {
            if (LayerCacheInitialized && CachedLayerNames != null)
            {
                return CachedLayerNames;
            }

#if UNITY_EDITOR
            try
            {
                string[] editorLayers = InternalEditorUtility.layers;
                if (editorLayers is { Length: > 0 })
                {
                    LayerCacheInitialized = true;
                    CachedLayerNames = editorLayers;
                    return editorLayers;
                }
            }
            catch { }
#endif
            if (!Application.isEditor && Application.isPlaying && LayerCacheInitialized)
            {
                return CachedLayerNames;
            }

            using PooledResource<List<string>> layerBuffer = Buffers<string>.List.Get(
                out List<string> layers
            );
            for (int i = 0; i < 32; ++i)
            {
                string name = LayerMask.LayerToName(i);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    layers.Add(name);
                }
            }

            LayerCacheInitialized = true;
            int layerCount = layers.Count;
            if (layerCount == 0)
            {
                CachedLayerNames = Array.Empty<string>();
                return CachedLayerNames;
            }

            if (CachedLayerNames == null || CachedLayerNames.Length != layerCount)
            {
                CachedLayerNames = new string[layerCount];
            }

            for (int i = 0; i < layerCount; ++i)
            {
                CachedLayerNames[i] = layers[i];
            }

            return CachedLayerNames;
        }

        /// <summary>
        /// Copies all layer names into <paramref name="destination"/>.
        /// </summary>
        /// <param name="destination">Destination list which will be cleared first.</param>
        public static void GetAllLayerNames(List<string> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();

            string[] layers = GetAllLayerNames();
            if (layers.Length == 0)
            {
                return;
            }

            destination.AddRange(layers);
        }

#if UNITY_EDITOR
        private static void CollectSpriteLabels(List<string> destination)
        {
            destination.Clear();

            using PooledResource<HashSet<string>> labelSetResource = Buffers<string>.HashSet.Get(
                out HashSet<string> labelSet
            );

            string[] guids = AssetDatabase.FindAssets("t:Sprite");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Object asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset == null)
                {
                    continue;
                }

                string[] labels = AssetDatabase.GetLabels(asset);
                if (labels.Length == 0)
                {
                    continue;
                }

                CachedLabels[path] = labels;
                labelSet.UnionWith(labels);
            }

            if (labelSet.Count == 0)
            {
                SetSpriteLabelCache(Array.Empty<string>(), alreadySorted: true);
                return;
            }

            destination.AddRange(labelSet);
            destination.Sort(StringComparer.Ordinal);
            SetSpriteLabelCache(destination, alreadySorted: true);
        }
#endif

        // Float rounding can move a sampled point outside the radius; resample and use the center when no offset fits.
        private const int RandomPointInShapeAttempts = 8;

        // https://gamedevelopment.tutsplus.com/tutorials/unity-solution-for-hitting-moving-targets--cms-29633
        /// <summary>
        /// Computes a lead position for a moving target given projectile speed.
        /// </summary>
        /// <param name="currentTarget">Target GameObject to aim at.</param>
        /// <param name="launchLocation">Projectile launch position.</param>
        /// <param name="projectileSpeed">Projectile speed (units/second).</param>
        /// <param name="predictiveFiring">If false, returns current target position.</param>
        /// <param name="targetVelocity">Estimated target linear velocity.</param>
        /// <returns>
        /// Where the projectile meets the target first. The current target position when the projectile can never
        /// reach the target, for example because the target moves away faster.
        /// </returns>
        /// <example>
        /// <code>
        /// // Aim turret with predictive lead
        /// Vector2 aimPoint = target.PredictCurrentTarget(turret.position, projectileSpeed: 25f, predictiveFiring: true, targetVelocity);
        /// turret.transform.up = (aimPoint - (Vector2)turret.position).normalized;
        /// </code>
        /// </example>
        public static Vector2 PredictCurrentTarget(
            this GameObject currentTarget,
            Vector2 launchLocation,
            float projectileSpeed,
            bool predictiveFiring,
            Vector2 targetVelocity
        )
        {
            Vector2 target = currentTarget.transform.position;

            if (!predictiveFiring)
            {
                return target;
            }

            if (projectileSpeed <= 0)
            {
                return target;
            }

            /* The hit time t solves |offset + targetVelocity * t| = projectileSpeed * t. */
            double offsetX = (double)target.x - launchLocation.x;
            double offsetY = (double)target.y - launchLocation.y;
            double velocityX = targetVelocity.x;
            double velocityY = targetVelocity.y;
            double a =
                velocityX * velocityX
                + velocityY * velocityY
                - (double)projectileSpeed * projectileSpeed;
            double halfB = velocityX * offsetX + velocityY * offsetY;
            double c = offsetX * offsetX + offsetY * offsetY;
            double discriminant = halfB * halfB - a * c;
            if (discriminant < 0d)
            {
                return target;
            }

            /* This form of the two solutions also works when both speeds are equal, where a is zero. */
            double root = Math.Sqrt(discriminant);
            double q = halfB < 0d ? root - halfB : -root - halfB;
            double hitTime = double.PositiveInfinity;
            KeepEarlierHit(q / a);
            KeepEarlierHit(c / q);

            float aimX = (float)(target.x + velocityX * hitTime);
            float aimY = (float)(target.y + velocityY * hitTime);
            if (!float.IsFinite(aimX) || !float.IsFinite(aimY))
            {
                return target;
            }

            return new Vector2(aimX, aimY);

            void KeepEarlierHit(double time)
            {
                if (0d <= time && time < hitTime)
                {
                    hitTime = time;
                }
            }
        }

        /// <summary>
        /// Gets a component of type <typeparamref name="T"/> from a GameObject or Component reference.
        /// Returns default when <paramref name="target"/> is neither.
        /// </summary>
        public static T GetComponent<T>(this Object target)
        {
            return target switch
            {
                GameObject go => go != null ? go.GetComponent<T>() : default,
                Component c => c != null ? c.GetComponent<T>() : default,
                _ => default,
            };
        }

        /// <summary>
        /// Gets all components of type <typeparamref name="T"/> from a GameObject or Component reference.
        /// Returns an empty array when no match is found.
        /// </summary>
        public static T[] GetComponents<T>(this Object target)
        {
            return target switch
            {
                GameObject go => go != null ? go.GetComponents<T>() : Array.Empty<T>(),
                Component c => c != null ? c.GetComponents<T>() : Array.Empty<T>(),
                _ => Array.Empty<T>(),
            };
        }

        /// <summary>
        /// Gets all components of type <typeparamref name="T"/> into a provided buffer, avoiding allocations.
        /// </summary>
        /// <param name="buffer">Destination buffer which is cleared first.</param>
        public static List<T> GetComponents<T>(this Object target, List<T> buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            // Unsupported target types perform no Unity query, so clear the buffer before dispatch.
            buffer.Clear();

            switch (target)
            {
                case GameObject go when go != null:
                    go.GetComponents(buffer);
                    break;
                case Component component when component != null:
                    component.GetComponents(buffer);
                    break;
            }

            return buffer;
        }

        /// <summary>
        /// Extracts a GameObject from either a GameObject or Component instance; returns null otherwise.
        /// </summary>
        public static GameObject GetGameObject(this object target)
        {
            return target switch
            {
                GameObject go => go,
                Component c => c != null ? c.gameObject : null,
                _ => null,
            };
        }

        /// <summary>
        /// Tries to get a component of type <typeparamref name="T"/> from a GameObject or Component.
        /// </summary>
        public static bool TryGetComponent<T>(this Object target, out T component)
        {
            component = default;
            return target switch
            {
                GameObject go => go != null && go.TryGetComponent(out component),
                Component c => c != null && c.TryGetComponent(out component),
                _ => false,
            };
        }

        /// <summary>
        /// Recursively searches the child hierarchy (including self) for the first GameObject with the specified tag.
        /// </summary>
        public static GameObject FindChildGameObjectWithTag(this GameObject gameObject, string tag)
        {
            using PooledResource<List<Transform>> bufferResource = Buffers<Transform>.List.Get(
                out List<Transform> transforms
            );
            foreach (
                Transform t in gameObject.transform.IterateOverAllChildrenRecursively(
                    transforms,
                    includeSelf: true
                )
            )
            {
                GameObject go = t.gameObject;

                if (go.CompareTag(tag))
                {
                    return go;
                }
            }

            return null;
        }

        /// <summary>
        /// Repeatedly invokes an action at the specified update rate using a coroutine.
        /// </summary>
        /// <param name="updateRate">Interval in seconds; nonpositive or nonfinite values invoke once per frame.</param>
        /// <param name="useJitter">If true, applies a single randomized initial delay up to <paramref name="updateRate"/>.</param>
        /// <param name="waitBefore">If true, waits one interval before the first invocation.</param>
        /// <returns>The started coroutine, or null when its GameObject is inactive.</returns>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        /// <remarks>
        /// An exception out of <paramref name="action"/> does not stop the job. The first failure is
        /// reported once as an error against <paramref name="monoBehaviour"/>, subsequent failures are
        /// not reported, and the job keeps running on its interval.
        /// </remarks>
        /// <example>
        /// <code>
        /// // Poll a service every 0.5s with staggered start
        /// this.StartFunctionAsCoroutine(CheckHealth, 0.5f, useJitter: true);
        /// </code>
        /// </example>
        public static Coroutine StartFunctionAsCoroutine(
            this MonoBehaviour monoBehaviour,
            Action action,
            float updateRate,
            bool useJitter = false,
            bool waitBefore = false
        )
        {
            return StartFunctionAsCoroutine(
                monoBehaviour,
                action,
                updateRate,
                useJitter,
                waitBefore,
                null,
                null
            );
        }

        /// <summary>
        /// Repeatedly invokes an action and reports its first failure against the object that owns it.
        /// </summary>
        /// <param name="monoBehaviour">The component that hosts the coroutine.</param>
        /// <param name="action">The action to invoke.</param>
        /// <param name="updateRate">Interval in seconds; nonpositive or nonfinite values invoke once per frame.</param>
        /// <param name="useJitter">If true, applies a single randomized initial delay up to <paramref name="updateRate"/>.</param>
        /// <param name="waitBefore">If true, waits one interval before the first invocation.</param>
        /// <param name="context">The object that owns the work for error reporting, or the coroutine host when null.</param>
        /// <returns>The started coroutine, or null when its GameObject is inactive.</returns>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        public static Coroutine StartFunctionAsCoroutine(
            this MonoBehaviour monoBehaviour,
            Action action,
            float updateRate,
            bool useJitter,
            bool waitBefore,
            Object context
        )
        {
            return StartFunctionAsCoroutine(
                monoBehaviour,
                action,
                updateRate,
                useJitter,
                waitBefore,
                context,
                null
            );
        }

        /// <summary>
        /// Repeatedly invokes an action and sends each failure to a caller-defined handler.
        /// </summary>
        /// <param name="monoBehaviour">The component that hosts the coroutine.</param>
        /// <param name="action">The action to invoke.</param>
        /// <param name="updateRate">Interval in seconds; nonpositive or nonfinite values invoke once per frame.</param>
        /// <param name="useJitter">If true, applies a single randomized initial delay up to <paramref name="updateRate"/>.</param>
        /// <param name="waitBefore">If true, waits one interval before the first invocation.</param>
        /// <param name="context">The object that owns the work, or the coroutine host when null.</param>
        /// <param name="exceptionHandler">Receives the zero-based invocation index, context, and exception for each failure.</param>
        /// <returns>The started coroutine, or null when its GameObject is inactive.</returns>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        /// <remarks>
        /// The job continues when either the action or handler throws. A handler failure is reported
        /// once through Unity, while later action failures still reach the handler.
        /// Exception formatting and custom log-handler failures cannot stop the job.
        /// </remarks>
        public static Coroutine StartFunctionAsCoroutine(
            this MonoBehaviour monoBehaviour,
            Action action,
            float updateRate,
            bool useJitter,
            bool waitBefore,
            Object context,
            Action<ulong, Object, Exception> exceptionHandler
        )
        {
            if (!CanHostCoroutine(monoBehaviour, action))
            {
                return null;
            }

            Object reportingContext = context != null ? context : monoBehaviour;
            IEnumerator routine = FunctionAsCoroutine(
                reportingContext,
                action,
                updateRate,
                useJitter,
                waitBefore,
                exceptionHandler
            );
            return monoBehaviour.StartCoroutine(routine);
        }

        /// <summary>Schedules one action after the requested delay.</summary>
        /// <remarks>
        /// The action runs once at least <paramref name="delay"/> seconds of <c>Time.time</c> have
        /// passed, and never before the next frame; a zero or negative delay still runs on the next
        /// frame, even while scaled time is frozen.
        /// Inactive GameObjects return null; disabled components on active GameObjects can host work.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        public static Coroutine ExecuteFunctionAfterDelay(
            this MonoBehaviour monoBehaviour,
            Action action,
            float delay
        )
        {
            if (!CanHostCoroutine(monoBehaviour, action))
            {
                return null;
            }

            IEnumerator routine = FunctionDelayAsCoroutine(action, delay);
            return monoBehaviour.StartCoroutine(routine);
        }

        /// <summary>Schedules one action after time advances.</summary>
        /// <remarks>Inactive GameObjects return null; disabled components on active GameObjects can host work.</remarks>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        public static Coroutine ExecuteFunctionNextFrame(
            this MonoBehaviour monoBehaviour,
            Action action
        )
        {
            return monoBehaviour.ExecuteFunctionAfterDelay(action, 0f);
        }

        /// <summary>Schedules one action on the next frame.</summary>
        /// <remarks>Inactive GameObjects return null; disabled components on active GameObjects can host work.</remarks>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the action is null.</exception>
        public static Coroutine ExecuteFunctionAfterFrame(
            this MonoBehaviour monoBehaviour,
            Action action
        )
        {
            if (!CanHostCoroutine(monoBehaviour, action))
            {
                return null;
            }

            IEnumerator routine = FunctionAfterFrame(action);
            return monoBehaviour.StartCoroutine(routine);
        }

        /// <summary>
        /// Spreads <paramref name="totalCount"/> invocations of <paramref name="action"/> evenly over
        /// <paramref name="duration"/> seconds, invoking any remainder once the duration elapses.
        /// </summary>
        /// <remarks>
        /// An exception out of <paramref name="action"/> does not cancel the remaining invocations.
        /// The first failure is reported once as an error; subsequent failures are not reported.
        /// </remarks>
        public static IEnumerator ExecuteOverTime(
            Action action,
            int totalCount,
            float duration,
            bool delay = true
        )
        {
            if (action == null)
            {
                yield break;
            }

            if (totalCount <= 0)
            {
                yield break;
            }

            int totalExecuted = 0;
            bool reportedFailure = false;
            float startTime = Time.time;
            while (!HasEnoughTimePassed(startTime, duration))
            {
                float percent = (Time.time - startTime) / duration;
                // optional delay execution from happening on 0, 1, 2, ... n-1 to 1, 2, ... n
                if (
                    totalExecuted < totalCount
                    && (totalExecuted + (delay ? 1f : 0f)) / totalCount <= percent
                )
                {
                    try
                    {
                        action();
                    }
                    catch (Exception e)
                    {
                        if (!reportedFailure)
                        {
                            ReportRepeatingJobFailure(e, null, null);
                            reportedFailure = true;
                        }
                    }

                    ++totalExecuted;
                }

                yield return null;
            }

            for (; totalExecuted < totalCount; )
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    if (!reportedFailure)
                    {
                        ReportRepeatingJobFailure(e, null, null);
                        reportedFailure = true;
                    }
                }

                ++totalExecuted;
                yield return null;
            }
        }

        /// <summary>
        /// Reports whether at least <paramref name="desiredDuration"/> seconds of <c>Time.time</c>
        /// have passed since <paramref name="timestamp"/>.
        /// </summary>
        /// <remarks>
        /// The comparison is exact and inclusive, with the semantics of
        /// <see cref="ElapsedTime.HasElapsed(double, double, double)"/>: an elapsed time equal to the
        /// duration counts as passed, and large clock values do not round the result.
        /// </remarks>
        public static bool HasEnoughTimePassed(float timestamp, float desiredDuration)
        {
            return ElapsedTime.HasElapsed(timestamp, Time.time, desiredDuration);
        }

        public static Vector2 Opposite(this Vector2 vector)
        {
            return vector * -1;
        }

        public static Vector3 Opposite(this Vector3 vector)
        {
            return vector * -1;
        }

        public static IEnumerable<Vector3Int> IterateArea(this BoundsInt bounds)
        {
            foreach (Vector3Int position in bounds.allPositionsWithin)
            {
                yield return position;
            }
        }

        public static IEnumerable<Vector3Int> IterateBounds(this BoundsInt bounds, int padding = 1)
        {
            int xStart = bounds.xMin - padding;
            int xEnd = bounds.xMax + padding;
            int yStart = bounds.yMin - padding;
            int yEnd = bounds.yMax + padding;

            for (int x = xStart; x <= xEnd; ++x)
            {
                for (int y = yStart; y <= yEnd; ++y)
                {
                    yield return new Vector3Int(x, y, 0);
                }
            }
        }

        public static Vector3Int AsVector3Int(this (int x, int y, int z) vector)
        {
            return new Vector3Int(vector.x, vector.y, vector.z);
        }

        public static Vector3Int AsVector3Int(this (uint x, uint y, uint z) vector)
        {
            return new Vector3Int((int)vector.x, (int)vector.y, (int)vector.z);
        }

        public static Vector3Int AsVector3Int(this Vector3 vector)
        {
            return new Vector3Int(
                (int)Math.Round(vector.x),
                (int)Math.Round(vector.y),
                (int)Math.Round(vector.z)
            );
        }

        /// <summary>
        /// Converts a tuple to a Vector3.
        /// </summary>
        public static Vector3 AsVector3(this (uint x, uint y, uint z) vector)
        {
            return new Vector3(vector.x, vector.y, vector.z);
        }

        /// <summary>
        /// Converts a Vector3Int to Vector3.
        /// </summary>
        public static Vector3 AsVector3(this Vector3Int vector)
        {
            return new Vector3(vector.x, vector.y, vector.z);
        }

        /// <summary>
        /// Converts a Vector3Int to Vector2 by dropping Z.
        /// </summary>
        public static Vector2 AsVector2(this Vector3Int vector)
        {
            return new Vector2(vector.x, vector.y);
        }

        /// <summary>
        /// Converts a Vector3Int to Vector2Int by dropping Z.
        /// </summary>
        public static Vector2Int AsVector2Int(this Vector3Int vector)
        {
            return new Vector2Int(vector.x, vector.y);
        }

        /// <summary>
        /// Converts a Vector2Int to Vector3Int (Z = 0).
        /// </summary>
        public static Vector3Int AsVector3Int(this Vector2Int vector)
        {
            return new Vector3Int(vector.x, vector.y);
        }

        /// <summary>
        /// Converts a BoundsInt to a 2D Rect using X/Y and size.
        /// </summary>
        public static Rect AsRect(this in BoundsInt bounds)
        {
            BoundsInt self = bounds;
            Vector3Int size = self.size;
            return new Rect(self.x, self.y, size.x, size.y);
        }

        /// <summary>
        /// Returns a uniformly random point inside a circle.
        /// </summary>
        /// <param name="center">Circle center.</param>
        /// <param name="radius">Circle radius.</param>
        /// <param name="random">Optional RNG; defaults to PRNG.Instance.</param>
        /// <returns>
        /// A point guaranteed to satisfy <c>(point - center).sqrMagnitude &lt;= radius * radius</c>,
        /// the same test a range query over <paramref name="center"/> and <paramref name="radius"/>
        /// applies. Degrades to <paramref name="center"/> where float precision around
        /// <paramref name="center"/> admits no other point within <paramref name="radius"/>.
        /// </returns>
        public static Vector2 GetRandomPointInCircle(
            Vector2 center,
            float radius,
            IRandom random = null
        )
        {
            random ??= PRNG.Instance;
            double radiusAbs = Math.Abs(radius);
            // Non-finite radii have no meaningful interior; return the center without sampling.
            if (!float.IsFinite(radius) || radiusAbs <= 0f)
            {
                return center;
            }

            float radiusSquared = radius * radius;
            for (int attempt = 0; attempt < RandomPointInShapeAttempts; ++attempt)
            {
                double radiusSample = ClampUnitInterval(random.NextDouble());
                double angleSample = ClampUnitInterval(random.NextDouble());
                double r = radiusAbs * Math.Sqrt(radiusSample);
                double theta = angleSample * 2 * Math.PI;
                Vector2 point = new(
                    center.x + (float)(r * Math.Cos(theta)),
                    center.y + (float)(r * Math.Sin(theta))
                );
                if ((point - center).sqrMagnitude <= radiusSquared)
                {
                    return point;
                }
            }

            return center;
        }

        /// <summary>
        /// Returns a uniformly random point inside a sphere.
        /// </summary>
        /// <param name="center">Sphere center.</param>
        /// <param name="radius">Sphere radius.</param>
        /// <param name="random">Optional RNG; defaults to PRNG.Instance.</param>
        /// <returns>
        /// A point guaranteed to satisfy the same distance test a range query over
        /// <paramref name="center"/> and <paramref name="radius"/> applies. Degrades to
        /// <paramref name="center"/> where float precision around <paramref name="center"/> admits
        /// no other point within <paramref name="radius"/>.
        /// </returns>
        public static Vector3 GetRandomPointInSphere(
            Vector3 center,
            float radius,
            IRandom random = null
        )
        {
            random ??= PRNG.Instance;
            double radiusAbs = Math.Abs(radius);
            // Non-finite radii have no meaningful interior; return the center without sampling.
            if (!float.IsFinite(radius) || radiusAbs <= 0f)
            {
                return center;
            }

            float radiusSquared = radius * radius;
            for (int attempt = 0; attempt < RandomPointInShapeAttempts; ++attempt)
            {
                double thetaSample = ClampUnitInterval(random.NextDouble());
                double phiSample = ClampUnitInterval(random.NextDouble());
                double radiusSample = ClampUnitInterval(random.NextDouble());
                double theta = 2 * Math.PI * thetaSample;
                double phiArgument = 2 * phiSample - 1;
                if (phiArgument < -1)
                {
                    phiArgument = -1;
                }
                else if (1 < phiArgument)
                {
                    phiArgument = 1;
                }
                double phi = Math.Acos(phiArgument);
                double r = radiusAbs * Math.Pow(radiusSample, 1.0 / 3.0);
                double sinPhi = Math.Sin(phi);
                Vector3 point = new(
                    center.x + (float)(r * sinPhi * Math.Cos(theta)),
                    center.y + (float)(r * sinPhi * Math.Sin(theta)),
                    center.z + (float)(r * Math.Cos(phi))
                );
                if ((point - center).sqrMagnitude <= radiusSquared)
                {
                    return point;
                }
            }

            return center;
        }

        /// <summary>
        /// Gets the first child (or self) with the Player tag.
        /// </summary>
        public static GameObject GetPlayerObjectInChildHierarchy(
            this GameObject gameObject,
            string playerTag = "Player"
        )
        {
            return gameObject.GetTagObjectInChildHierarchy(playerTag);
        }

        /// <summary>
        /// Gets the first child (or self) with a specific tag.
        /// </summary>
        public static GameObject GetTagObjectInChildHierarchy(
            this GameObject gameObject,
            string tag
        )
        {
            using PooledResource<List<Transform>> bufferResource = Buffers<Transform>.List.Get(
                out List<Transform> transforms
            );
            foreach (
                Transform t in gameObject.transform.IterateOverAllChildrenRecursively(
                    transforms,
                    includeSelf: true
                )
            )
            {
                GameObject go = t.gameObject;
                if (go.CompareTag(tag))
                {
                    return go;
                }
            }

            return null;
        }

        /// <summary>
        /// Updates a PolygonCollider2D's shape to match the current SpriteRenderer sprite.
        /// </summary>
        /// <remarks>
        /// Copies all physics paths without changing the collider's enabled state.
        /// </remarks>
        public static void UpdateShapeToSprite(this Component component)
        {
            if (
                !component.TryGetComponent(out SpriteRenderer spriteRenderer)
                || !component.TryGetComponent(out PolygonCollider2D collider)
            )
            {
                return;
            }

            UpdateShapeToSprite(spriteRenderer.sprite, collider);
        }

        /// <summary>
        /// Copies a sprite's physics paths without changing the collider's enabled state.
        /// </summary>
        /// <remarks>Unity 6.6 and later can copy all paths at once. A sprite with no paths clears the collider.</remarks>
        public static void UpdateShapeToSprite(Sprite sprite, PolygonCollider2D collider)
        {
            if (sprite == null || collider == null)
            {
                return;
            }

            int pathCount = sprite.GetPhysicsShapeCount();
            if (pathCount == 0)
            {
                // CreateFromSprite would generate an outline from the artwork.
                collider.pathCount = 0;
                return;
            }

#if UNITY_6000_6_OR_NEWER
            const float detail = 0.25f;
            const byte alphaTolerance = 200;
            const bool detectHoles = true;
            const bool usePhysicsShapes = true;
            if (
                collider.CreateFromSprite(
                    sprite,
                    detail,
                    alphaTolerance,
                    detectHoles,
                    usePhysicsShapes
                )
            )
            {
                return;
            }
#endif
            collider.pathCount = pathCount;
            using PooledResource<List<Vector2>> pathResource = Buffers<Vector2>.List.Get(
                out List<Vector2> path
            );
            for (int i = 0; i < pathCount; ++i)
            {
                path.Clear();
                _ = sprite.GetPhysicsShape(i, path);
                collider.SetPath(i, path);
            }
        }

        /// <summary>
        /// 3D cross product for Vector3Int.
        /// </summary>
        public static Vector3Int Cross(this Vector3Int vector, Vector3Int other)
        {
            int x = vector.y * other.z - other.y * vector.z;
            int y = (vector.x * other.z - other.x * vector.z) * -1;
            int z = vector.x * other.y - other.x * vector.y;

            return new Vector3Int(x, y, z);
        }

        /// <summary>
        /// Walks up the hierarchy (including self) to find the nearest GameObject with a component of type <typeparamref name="T"/>.
        /// </summary>
        public static GameObject TryGetClosestParentWithComponentIncludingSelf<T>(
            this GameObject current
        )
            where T : Component
        {
            while (current != null)
            {
                if (current.HasComponent<T>())
                {
                    return current;
                }

                Transform parent = current.transform.parent;
                current = parent != null ? parent.gameObject : null;
            }

            return null;
        }

        internal static void SetSpriteLabelCache(
            IReadOnlyCollection<string> labels,
            bool alreadySorted = false
        )
        {
            int labelCount = labels == null ? 0 : labels.Count;
            if (labelCount == 0)
            {
                AllSpriteLabels = Array.Empty<string>();
#if UNITY_EDITOR
                SpriteLabelCacheInitialized = true;
#endif
                return;
            }

            string[] cache =
                AllSpriteLabels.Length == labelCount ? AllSpriteLabels : new string[labelCount];

            if (labels is IReadOnlyList<string> list)
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    cache[i] = list[i];
                }
            }
            else
            {
                int index = 0;
                foreach (string label in labels.AsValueEnumerableRequired())
                {
                    cache[index++] = label;
                }
            }

            if (!alreadySorted)
            {
                Array.Sort(cache, StringComparer.Ordinal);
            }

            AllSpriteLabels = cache;
#if UNITY_EDITOR
            SpriteLabelCacheInitialized = true;
#endif
        }

        internal static void ResetSpriteLabelCache()
        {
#if UNITY_EDITOR
            SpriteLabelCacheInitialized = false;
#endif
            AllSpriteLabels = Array.Empty<string>();
        }

        internal static float ClampInitialJitter(float jitter, float interval)
        {
            if (float.IsNaN(jitter) || jitter <= 0f)
            {
                return 0f;
            }

            return Mathf.Min(jitter, interval);
        }

        internal static IEnumerator FunctionAsCoroutine(
            Object context,
            Action action,
            float updateRate,
            bool useJitter,
            bool waitBefore,
            Action<ulong, Object, Exception> exceptionHandler,
            bool useUnscaledTime = false
        )
        {
            float interval = ResolveInvocationDelay(updateRate);
            float initialDelay = waitBefore ? interval : 0f;

            if (useJitter)
            {
                initialDelay += SampleInitialJitter(interval);
            }

            double waitStartedAt;
            if (0f < initialDelay)
            {
                waitStartedAt = ReadRepeatingJobClock(useUnscaledTime);
                do
                {
                    yield return null;
                } while (
                    !ElapsedTime.HasElapsed(
                        waitStartedAt,
                        ReadRepeatingJobClock(useUnscaledTime),
                        initialDelay
                    )
                );
            }

            bool reportedFailure = false;
            ulong iteration = 0;
            while (true)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    if (exceptionHandler != null)
                    {
                        try
                        {
                            exceptionHandler(iteration, context, e);
                        }
                        catch (Exception handlerException)
                        {
                            if (!reportedFailure)
                            {
                                ReportRepeatingJobFailure(e, handlerException, context);
                                reportedFailure = true;
                            }
                        }
                    }
                    else if (!reportedFailure)
                    {
                        ReportRepeatingJobFailure(e, null, context);
                        reportedFailure = true;
                    }
                }
                iteration = unchecked(iteration + 1);

                if (interval <= 0f)
                {
                    yield return null;
                    continue;
                }

                waitStartedAt = ReadRepeatingJobClock(useUnscaledTime);
                do
                {
                    yield return null;
                } while (
                    !ElapsedTime.HasElapsed(
                        waitStartedAt,
                        ReadRepeatingJobClock(useUnscaledTime),
                        interval
                    )
                );
            }
        }

        private static bool CanHostCoroutine(MonoBehaviour monoBehaviour, Action action)
        {
            if (monoBehaviour == null)
            {
                throw new ArgumentNullException(nameof(monoBehaviour));
            }
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }
            return monoBehaviour.gameObject.activeInHierarchy;
        }

        private static void ReportRepeatingJobFailure(
            Exception actionException,
            Exception handlerException,
            Object context
        )
        {
            try
            {
                if (handlerException == null)
                {
                    Debug.LogError(
                        "A repeating job threw; it will keep running, and further failures of this job "
                            + $"will not be reported. {actionException}",
                        context
                    );
                }
                else
                {
                    Debug.LogError(
                        "A repeating job and its exception handler threw; the job will keep running, and "
                            + $"further handler failures will not be reported. Action: {actionException} "
                            + $"Handler: {handlerException}",
                        context
                    );
                }
            }
            catch (Exception)
            {
                try
                {
                    Debug.LogError(
                        "A repeating job threw; its diagnostic could not be written. The job will keep running.",
                        context
                    );
                }
                catch (Exception)
                {
                    /* A failing custom log handler must not terminate recurring work. */
                }
            }
        }

        private static double ReadRepeatingJobClock(bool useUnscaledTime)
        {
            // Scaled jobs stay on the float clock so existing schedules do not shift.
            return useUnscaledTime ? Time.unscaledTimeAsDouble : Time.time;
        }

        private static float ResolveInvocationDelay(float baseDelay)
        {
            return 0f < baseDelay && float.IsFinite(baseDelay) ? baseDelay : 0f;
        }

        private static float SampleInitialJitter(float interval)
        {
            if (interval <= 0f)
            {
                return 0f;
            }

            return ClampInitialJitter(PRNG.Instance.NextFloat(0f, interval), interval);
        }

        private static IEnumerator FunctionDelayAsCoroutine(Action action, float delay)
        {
            float startTime = Time.time;
            /*
                Always yield first: Time.time is fixed within a frame, so the action never runs
                inside the StartCoroutine call that schedules it.
            */
            do
            {
                yield return null;
            } while (!HasEnoughTimePassed(startTime, delay));

            action();
        }

        private static IEnumerator FunctionAfterFrame(Action action)
        {
            if (IsRunningInBatchMode)
            {
                // Headless batch mode has no end-of-frame rendering signal; wait for the next frame instead.
                yield return null;
            }
            else
            {
                yield return Buffers.WaitForEndOfFrame;
            }
            action();
        }

#if UNITY_EDITOR

        /// <summary>
        /// Enumerates Prefab assets in the project (Editor only). Uses search folders when provided.
        /// </summary>
        public static IEnumerable<GameObject> EnumeratePrefabs(
            IEnumerable<string> assetPaths = null
        )
        {
            string[] searchFolders = PrepareSearchFolders(assetPaths, DefaultPrefabSearchFolders);

            foreach (string assetGuid in AssetDatabase.FindAssets("t:prefab", searchFolders))
            {
                string path = AssetDatabase.GUIDToAssetPath(assetGuid);
                GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null)
                {
                    yield return go;
                }
            }
        }

        /// <summary>
        /// Enumerates ScriptableObject assets of type <typeparamref name="T"/> in the project (Editor only).
        /// </summary>
        public static IEnumerable<T> EnumerateScriptableObjects<T>(
            IEnumerable<string> assetPaths = null
        )
            where T : ScriptableObject
        {
            string[] searchFolders = PrepareSearchFolders(
                assetPaths,
                DefaultScriptableObjectSearchFolders
            );

            foreach (
                string assetGuid in AssetDatabase.FindAssets("t:" + typeof(T).Name, searchFolders)
            )
            {
                string path = AssetDatabase.GUIDToAssetPath(assetGuid);
                T so = AssetDatabase.LoadAssetAtPath<T>(path);
                if (so != null)
                {
                    yield return so;
                }
            }
        }

        /// <summary>
        /// Narrows a caller-supplied set of asset paths to the exactly-sized array that
        /// <c>AssetDatabase.FindAssets</c> requires.
        /// </summary>
        /// <remarks>
        /// The result must be exactly as long as the caller's path count: <c>FindAssets</c> reads
        /// every slot of the array it is handed, so a pooled buffer -- which the shared pool rounds
        /// up to its bucket size, a minimum of sixteen -- would have it search folders the caller
        /// never named. That is why this path allocates rather than rents.
        /// </remarks>
        internal static string[] PrepareSearchFolders(
            IEnumerable<string> assetPaths,
            string[] defaultFolders
        )
        {
            if (assetPaths == null)
            {
                return defaultFolders;
            }

            if (assetPaths is string[] array)
            {
                return array;
            }

            if (assetPaths is IReadOnlyList<string> readonlyList)
            {
                int count = readonlyList.Count;
                string[] buffer = new string[count];
                for (int i = 0; i < count; ++i)
                {
                    buffer[i] = readonlyList[i];
                }

                return buffer;
            }

            if (assetPaths is ICollection<string> collection)
            {
                string[] buffer = new string[collection.Count];
                collection.CopyTo(buffer, 0);
                return buffer;
            }

            using PooledResource<List<string>> pooledList = Buffers<string>.List.Get(
                out List<string> list
            );
            list.AddRange(assetPaths);
            return list.ToArray();
        }
#endif

        public static bool NameEquals(Object lhs, Object rhs)
        {
            if (lhs == rhs)
            {
                return true;
            }

            if (lhs == null || rhs == null)
            {
                return false;
            }

            if (string.Equals(lhs.name, rhs.name, StringComparison.Ordinal))
            {
                return true;
            }

            string lhsNormalized = NormalizeCloneName(lhs.name);
            string rhsNormalized = NormalizeCloneName(rhs.name);

            return string.Equals(lhsNormalized, rhsNormalized, StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns a hash code that agrees with <see cref="NameEquals"/>: two objects that method
        /// reports equal always produce the same value here.
        /// </summary>
        /// <param name="instance">The object whose name to hash. A null or destroyed object hashes to zero.</param>
        /// <returns>An ordinal hash of the object's name with any <c>(Clone)</c> suffixes removed.</returns>
        /// <example>
        /// <code><![CDATA[
        /// bool sameBucket = Helpers.NameHashCode(prefab) == Helpers.NameHashCode(spawned);
        /// ]]></code>
        /// </example>
        public static int NameHashCode(Object instance)
        {
            if (instance == null)
            {
                return 0;
            }

            return StringComparer.Ordinal.GetHashCode(NormalizeCloneName(instance.name));
        }

        /// <summary>
        /// Darkens or lightens a color's RGB channels, leaving its alpha untouched.
        /// </summary>
        /// <param name="color">The color to adjust.</param>
        /// <param name="correctionFactor">
        /// How far to move each channel, clamped to [-1, 1]. -1 goes to black, 0 leaves the color alone,
        /// and 1 goes to white.
        /// </param>
        /// <returns>The adjusted color, with the alpha of <paramref name="color"/>.</returns>
        /// <remarks>
        /// Thread Safety: Thread-safe, no shared state.
        /// Performance: O(1).
        /// Allocations: None.
        /// Edge Cases: A factor that is not a number leaves the color alone, because clamping it would
        /// otherwise pass NaN straight through into every channel. The channels are treated as normalized
        /// [0, 1] values, so an HDR channel above 1 is pulled *down* by a positive factor.
        /// </remarks>
        public static Color ChangeColorBrightness(this in Color color, float correctionFactor)
        {
            if (float.IsNaN(correctionFactor))
            {
                return color;
            }

            correctionFactor = Math.Clamp(correctionFactor, -1f, 1f);

            float red = color.r;
            float green = color.g;
            float blue = color.b;
            if (correctionFactor < 0)
            {
                correctionFactor += 1;
                red *= correctionFactor;
                green *= correctionFactor;
                blue *= correctionFactor;
            }
            else
            {
                red = (1f - red) * correctionFactor + red;
                green = (1f - green) * correctionFactor + green;
                blue = (1f - blue) * correctionFactor + blue;
            }

            return new Color(red, green, blue, color.a);
        }

        /// <summary>
        /// Invokes Awake() on all <see cref="MonoBehaviour"/> components in the GameObject's hierarchy.
        /// </summary>
        /// <remarks>
        /// Primarily useful in tests and tooling to simulate lifecycle when instantiating objects dynamically.
        /// </remarks>
        public static void AwakeObject(this GameObject gameObject)
        {
            using PooledResource<List<MonoBehaviour>> componentResource =
                Buffers<MonoBehaviour>.List.Get(out List<MonoBehaviour> components);
            gameObject.GetComponentsInChildren(false, components);
            foreach (MonoBehaviour script in components)
            {
                Func<object, object[], object> awakeInfo = AwakeMethodsByType.GetOrAdd(
                    script.GetType(),
                    static type =>
                    {
                        MethodInfo[] methods = type.GetMethods(
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
                        );
                        foreach (MethodInfo method in methods)
                        {
                            if (
                                string.Equals(method.Name, "Awake", StringComparison.Ordinal)
                                && method.GetParameters().Length == 0
                            )
                            {
                                return ReflectionHelpers.GetMethodInvoker(method);
                            }
                        }

                        return null;
                    }
                );
                _ = awakeInfo?.Invoke(script, null);
            }
        }

        /// <summary>
        /// Rotates a direction vector toward a target direction at a fixed angular speed.
        /// </summary>
        /// <param name="targetDirection">Desired direction (normalized or not).</param>
        /// <param name="currentDirection">Current direction (normalized or not).</param>
        /// <param name="rotationSpeed">Degrees per second.</param>
        /// <returns>New normalized direction after applying rotation for the current frame.</returns>
        /// <example>
        /// <code>
        /// Vector2 facing = Vector2.right;
        /// facing = Helpers.GetAngleWithSpeed(target - position, facing, 180f);
        /// </code>
        /// </example>
        public static Vector2 GetAngleWithSpeed(
            Vector2 targetDirection,
            Vector2 currentDirection,
            float rotationSpeed
        )
        {
            return GetAngleWithSpeed(
                targetDirection,
                currentDirection,
                rotationSpeed,
                Time.deltaTime
            );
        }

        /// <summary>
        /// Rotates a direction vector toward a target direction at a fixed angular speed, using an
        /// explicit time step instead of <see cref="Time.deltaTime"/>. Prefer this overload from a
        /// fixed-timestep loop, or wherever the caller must control the step deterministically (e.g.
        /// tests, replays, headless simulation, where <see cref="Time.deltaTime"/> may be 0).
        /// </summary>
        /// <param name="targetDirection">Desired direction (normalized or not).</param>
        /// <param name="currentDirection">Current direction (normalized or not).</param>
        /// <param name="rotationSpeed">Degrees per second.</param>
        /// <param name="deltaTime">Seconds elapsed this step.</param>
        /// <returns>New normalized direction after applying rotation for the given step.</returns>
        public static Vector2 GetAngleWithSpeed(
            Vector2 targetDirection,
            Vector2 currentDirection,
            float rotationSpeed,
            float deltaTime
        )
        {
            if (targetDirection == Vector2.zero)
            {
                return currentDirection;
            }

            float turnRatePerFrame = rotationSpeed * deltaTime;
            float angleDiscrepancy = Vector2.SignedAngle(currentDirection, targetDirection);
            float turnRateThisFrame;
            if (Math.Sign(angleDiscrepancy) < 0)
            {
                turnRateThisFrame = -1 * Math.Min(turnRatePerFrame, -angleDiscrepancy);
            }
            else
            {
                turnRateThisFrame = Math.Min(turnRatePerFrame, angleDiscrepancy);
            }

            float currentAngle = Vector2.SignedAngle(Vector2.right, currentDirection);
            currentAngle += turnRateThisFrame;
            return (Quaternion.AngleAxis(currentAngle, Vector3.forward) * Vector3.right).normalized;
        }

        /// <summary>
        /// Expands a 2D BoundsInt to include the given X/Y position.
        /// </summary>
        public static void Extend2D(ref BoundsInt bounds, FastVector3Int position)
        {
            if (position.x < bounds.xMin)
            {
                bounds.xMin = position.x;
            }

            if (bounds.xMax < position.x)
            {
                bounds.xMax = position.x;
            }

            if (position.y < bounds.yMin)
            {
                bounds.yMin = position.y;
            }

            if (bounds.yMax < position.y)
            {
                bounds.yMax = position.y;
            }
        }

        private static string NormalizeCloneName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            string normalized = name;
            const string clone = "(Clone)";
            while (true)
            {
                string trimmedEnd = normalized.TrimEnd();
                if (!trimmedEnd.EndsWith(clone, StringComparison.Ordinal))
                {
                    normalized = trimmedEnd;
                    break;
                }

                normalized = trimmedEnd.Substring(0, trimmedEnd.Length - clone.Length);
            }

            return normalized.Trim();
        }

        /// <summary>
        /// Environment variable names commonly set by CI systems.
        /// Use these constants when checking for specific CI environments.
        /// </summary>
        public static class CiEnvironmentVariables
        {
            /// <summary>Generic CI indicator, set by many CI systems.</summary>
            public const string Ci = "CI";

            /// <summary>GitHub Actions environment indicator.</summary>
            public const string GitHubActions = "GITHUB_ACTIONS";

            /// <summary>GitLab CI environment indicator.</summary>
            public const string GitLabCi = "GITLAB_CI";

            /// <summary>Jenkins URL, set when running in Jenkins.</summary>
            public const string JenkinsUrl = "JENKINS_URL";

            /// <summary>Travis CI environment indicator.</summary>
            public const string TravisCi = "TRAVIS";

            /// <summary>CircleCI environment indicator.</summary>
            public const string CircleCi = "CIRCLECI";

            /// <summary>Azure Pipelines environment indicator.</summary>
            public const string AzurePipelines = "TF_BUILD";

            /// <summary>TeamCity environment indicator.</summary>
            public const string TeamCity = "TEAMCITY_VERSION";

            /// <summary>Buildkite environment indicator.</summary>
            public const string Buildkite = "BUILDKITE";

            /// <summary>AWS CodeBuild environment indicator.</summary>
            public const string AwsCodeBuild = "CODEBUILD_BUILD_ID";

            /// <summary>Bitbucket Pipelines environment indicator.</summary>
            public const string BitbucketPipelines = "BITBUCKET_BUILD_NUMBER";

            /// <summary>AppVeyor environment indicator.</summary>
            public const string AppVeyor = "APPVEYOR";

            /// <summary>Drone CI environment indicator.</summary>
            public const string DroneCi = "DRONE";

            /// <summary>Unity-specific CI environment indicator.</summary>
            public const string UnityCi = "UNITY_CI";

            /// <summary>Unity test runner environment indicator.</summary>
            public const string UnityTests = "UNITY_TESTS";

            /// <summary>
            /// All environment variable names checked by <see cref="IsRunningInContinuousIntegration"/>.
            /// </summary>
            public static readonly string[] All =
            {
                Ci,
                GitHubActions,
                GitLabCi,
                JenkinsUrl,
                TravisCi,
                CircleCi,
                AzurePipelines,
                TeamCity,
                Buildkite,
                AwsCodeBuild,
                BitbucketPipelines,
                AppVeyor,
                DroneCi,
                UnityCi,
                UnityTests,
            };
        }
    }
}
