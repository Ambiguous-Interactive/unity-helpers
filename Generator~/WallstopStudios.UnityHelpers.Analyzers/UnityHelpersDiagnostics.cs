// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers
{
    using Microsoft.CodeAnalysis;

    /// <summary>
    /// The <c>WUH###</c> family: diagnostics about code that already compiles and already works.
    /// </summary>
    /// <remarks>
    /// Distinct from <c>WPROTO###</c> in both prefix and policy. A WallstopProto diagnostic reports
    /// a serialization contract that cannot be honoured, so it is an error -- the alternative is an
    /// exception from inside a shipped player. A <c>WUH###</c> diagnostic reports an allocation or a
    /// footgun in code that is otherwise correct, so it is capped at a warning: a consumer taking a
    /// package upgrade must never find their build failing over one. Every member of this family is
    /// suppressible, and most members are on by default (a consumer should get the safety without
    /// discovering it). Dictionary indexer reads, counting loops, and string equality policy are
    /// opt-in because their correct form depends on caller knowledge.
    /// </remarks>
    internal static class UnityHelpersDiagnostics
    {
        /// <summary>
        /// A method group handed to a lookup's value factory allocates a delegate on every call,
        /// cache hit included, on every C# version Unity ships.
        /// </summary>
        /// <remarks>
        /// The shape is invisible without a semantic model: <c>GetOrAdd(key, Factory)</c> and
        /// <c>GetOrAdd(key, cachedFactory)</c> are the same token in argument position, so
        /// <c>scripts/lint-concurrent-cache-fill.ps1</c> -- which does enforce that every
        /// <b>lambda</b> handed to one of these is <c>static</c> -- cannot tell them apart. A casing
        /// heuristic would be wrong the first time a field is named <c>Factory</c> (#538).
        /// </remarks>
        internal static readonly DiagnosticDescriptor CacheFactoryAllocatesPerCall =
            new DiagnosticDescriptor(
                "WUH001",
                "Lookup factory method group allocates on every call",
                "'{0}' is passed to '{1}' as a method group, so a new delegate is built on every call -- including the calls that never invoke it, which is every lookup that already has the key. Measured at 106 bytes per call over 400,000 warm hits. Hold it in a 'static readonly' delegate field and pass that field, or use an overload that takes the state separately with a 'static' lambda.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A Unity-serialized field whose declared shape Unity does not serialize, including a
        /// collection of collections, a multi-dimensional array, a raw dictionary or set, a
        /// delegate, and a <c>Nullable&lt;T&gt;</c>.
        /// </summary>
        /// <remarks>
        /// The declaration compiles, the Inspector renders it, and edits made there survive until
        /// the next reload -- so the failure presents as data that "does not save" rather than as a
        /// serialization error. The nesting is usually not visible at the declaration either: a
        /// <c>SerializableDictionary&lt;string, List&lt;Foo&gt;&gt;</c> reads as one collection and
        /// becomes <c>List&lt;Foo&gt;[]</c> only once its backing array is substituted (#548).
        /// </remarks>
        internal static readonly DiagnosticDescriptor NestedCollectionIsNotSerialized =
            new DiagnosticDescriptor(
                "WUH002",
                "Unity does not serialize this field shape",
                "'{0}' is {1}. Unity does not serialize this shape and reports no error: the asset loses the value. {2}",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A null-conditional or null-coalescing operator applied to a <c>UnityEngine.Object</c>,
        /// which tests CLR null and so steps straight past a destroyed object.
        /// </summary>
        /// <remarks>
        /// <c>UnityEngine.Object</c> overloads <c>==</c> to report a destroyed object as null;
        /// <c>?.</c>, <c>??</c> and <c>??=</c> do not use that overload. So <c>obj?.Foo()</c> runs
        /// the member access on a destroyed object and <c>obj ?? fallback</c> hands the destroyed
        /// object back, both at exactly the moment the guard was written for. The signal is the
        /// receiver's type rather than the operator, which is why this cannot be a source linter:
        /// <c>Vector2? p; p?.x</c> is correct and common (#621).
        /// </remarks>
        internal static readonly DiagnosticDescriptor NullPropagationOnUnityObject =
            new DiagnosticDescriptor(
                "WUH003",
                "Null-propagation does not see a destroyed UnityEngine.Object",
                "'{0}' is a '{1}', and '{2}' compares against CLR null rather than through UnityEngine.Object's '==' overload -- so a destroyed object is treated as alive and the guard does nothing. Write the comparison out ('value != null ? value.Foo : fallback'), or test with 'Objects.NotNull'/'Objects.Null', which go through the overload.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// An assertion that compares a <c>UnityEngine.Object</c> against CLR null, which passes
        /// over a destroyed object and so is green about a thing that is gone.
        /// </summary>
        /// <remarks>
        /// This one fails the opposite way from <see cref="NullPropagationOnUnityObject"/>: the
        /// fixture reports success. <c>NUnit.Framework.Assert.IsNotNull(destroyed)</c> passes, and
        /// <c>NUnit.Framework.Assert.IsNull(destroyed)</c> fails, because neither reaches the
        /// overload (#621).
        /// <para>
        /// <b>Scope is NUnit's <c>Assert</c> and nothing else.</b> Unity's own
        /// <c>UnityEngine.Assertions.Assert</c> is destroyed-aware and must NOT be reported:
        /// measured in a Unity 6000.4.6f1 editor on a destroyed <c>GameObject</c>, with
        /// <c>Assert.raiseExceptions = true</c> and an <c>IsNotNull((string)null)</c> control that
        /// did fail, <c>UnityEngine.Assertions.Assert.IsNull(destroyed)</c> PASSED and
        /// <c>IsNotNull(destroyed)</c> FAILED -- both destroyed-aware answers, and both the
        /// opposite of what they answer for a live object. Its <c>IsNull&lt;T&gt;</c> /
        /// <c>IsNotNull&lt;T&gt;</c> forward to a <c>UnityEngine.Object</c> overload that compares
        /// through the <c>==</c> operator. Covering that namespace was a false positive on correct
        /// code; do not restore it.
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor NullAssertionOnUnityObject =
            new DiagnosticDescriptor(
                "WUH004",
                "A null assertion passes over a destroyed UnityEngine.Object",
                "'{0}' compares '{1}' against CLR null, which a destroyed UnityEngine.Object does not equal -- so this assertion passes over an object that is gone. Assert through the overload instead: 'Assert.IsTrue({2} != null)' for present, 'Assert.IsTrue({2} == null)' for destroyed-or-absent.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A use of <c>UnityEngine.Random</c>, whose state no test can set or read without
        /// disturbing every other caller.
        /// </summary>
        /// <remarks>
        /// The package ships ~20 seedable, serializable generators behind <c>IRandom</c>. Anything
        /// built on one can be re-run and asserted; the same code on <c>UnityEngine.Random</c>
        /// produces a bug report with no way to reproduce it, and swapping afterwards changes every
        /// call site at once. <c>System.Random</c> is a different mistake and is out of scope
        /// (#622).
        /// <para>
        /// Naming the nested <c>State</c> type in declaration position stays under THIS id rather
        /// than a second one. A type annotation draws nothing, so the message says "ties this code
        /// to" rather than "reads" and names <c>RandomState</c> beside <c>PRNG.Instance</c>; a
        /// separate id would instead have walked out from under every <c>#pragma warning disable
        /// WUH005</c> a consumer had already written around a deliberate save/restore, which is a
        /// package upgrade re-raising a warning they had answered.
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor UnityRandomIsNotReplayable =
            new DiagnosticDescriptor(
                "WUH005",
                "UnityEngine.Random cannot be replayed without moving every other caller",
                "'UnityEngine.Random.{0}' ties this code to the engine's one process-global generator -- a member draws from it, and its 'State' snapshot resumes only into it. That generator can be set and read ('InitState' and 'state' are exactly those two members), but only by moving every other caller along with it, so a test cannot replay one system's draws in isolation. Use 'PRNG.Instance', or take an 'IRandom' field a test can seed, and hold 'RandomState' -- which every 'IRandom' hands out through 'InternalState' -- rather than 'UnityEngine.Random.State'. Porting a range needs care: 'UnityEngine.Random.Range(x, x)' returns x, while 'IRandom.NextFloat(min, max)' throws when 'max' is not greater than 'min', so a spread that may legitimately be zero wants 'NextFloatInRange'.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A discarded <c>EffectHandle</c>, which is the only thing that can remove an
        /// infinite-duration effect.
        /// </summary>
        /// <remarks>
        /// Duration is authored data the compiler cannot see, and an effect can be re-authored to
        /// <c>Infinite</c> long after the call site was written -- which is how the failure arrives.
        /// So the diagnostic is deliberately not gated on the duration type.
        /// <c>ForceApplyEffect</c> is the deliberate no-handle overload and is out of scope (#623).
        /// </remarks>
        internal static readonly DiagnosticDescriptor DiscardedEffectHandle =
            new DiagnosticDescriptor(
                "WUH006",
                "A discarded EffectHandle cannot remove the effect it applied",
                "'{0}' returns the handle that removes the effect, and this call drops it. An infinite-duration effect expires from nothing else, and the object carrying it routinely outlives whatever applied it. Store the handle somewhere that outlives the effect and remove through it, or call 'ForceApplyEffect' if this effect is instant and nothing will ever need to take it off.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A discarded coroutine handle, which is the only thing that can stop the work or answer
        /// whether it is already running.
        /// </summary>
        /// <remarks>
        /// Matching <c>StartCoroutine</c> alone is not enough: in the tree this was measured on, the
        /// package's own periodic-job and delay helpers each outnumbered raw <c>StartCoroutine</c>,
        /// so a name-only rule saw 9 of 44 call sites. Reassignment over a live handle (shape 2 on
        /// the issue) is a dataflow question and is deliberately out of scope here (#626).
        /// </remarks>
        internal static readonly DiagnosticDescriptor DiscardedCoroutineHandle =
            new DiagnosticDescriptor(
                "WUH007",
                "A discarded coroutine handle cannot stop the coroutine",
                "'{0}' returns the only handle that can stop this work or answer whether it is already running, and this call drops it. 'StopAllCoroutines' is then the sole remaining lever, and it also stops whatever is doing the stopping. Store the handle in a field the owner clears where its state ends -- a 'List<Coroutine>' where one owner starts many -- or suppress with a reason if this work must outlive its starter.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A read of a <c>TryXxx</c> <c>out</c> value on a path where the call's result was never
        /// tested.
        /// </summary>
        /// <remarks>
        /// The compiler already forces the callee to assign every <c>out</c> on every return path,
        /// so the hazard is not an unwritten slot -- it is an UNSPECIFIED one. The BCL happens to
        /// write <c>default</c> on a miss; nothing obliges anyone else's <c>TryXxx</c> to, and this
        /// package ships plenty of them, so the same shape over its own API reads whatever the
        /// callee left there. A <c>default</c> struct or a <c>0</c> count is a plausible value, so
        /// the symptom is wrong behaviour rather than a crash (#629).
        /// </remarks>
        internal static readonly DiagnosticDescriptor UntestedTryOutValueIsRead =
            new DiagnosticDescriptor(
                "WUH008",
                "A TryXxx out value is used without testing the call",
                "'{0}' returns whether it wrote '{1}', and this code uses '{1}' without testing that result. Definite assignment obliges the callee to write every 'out' before it returns, so the value is unspecified rather than unwritten: on the failing path this reads whatever the callee left there. Many APIs write 'default'; nothing in the contract promises it. Guard the use: 'if (!{0}(..., out var {1})) {{ return; }}'. When the value is unused, pass 'out _' instead.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A teardown override whose <c>base</c> call runs before body statements that still need
        /// what the base takes away.
        /// </summary>
        /// <remarks>
        /// Setup chains base-FIRST and teardown chains base-LAST, which is why "always call base
        /// first" is wrong advice and why the mistake is natural: base-first is correct everywhere
        /// else in the same file. The base call is where a <c>RuntimeSingleton</c> drops its
        /// registration, so anything after it runs against a half-dismantled object (#630).
        /// </remarks>
        internal static readonly DiagnosticDescriptor TeardownBaseCallIsNotLast =
            new DiagnosticDescriptor(
                "WUH009",
                "A teardown's base call runs before the body that still needs it",
                "'{0}' releases what this object registered -- a singleton registration, a messaging token -- and {1} statement(s) run after it, against an object that is already half dismantled. Teardown chains base-LAST: move the '{0}' call to the end of the body. (Setup is the opposite: 'Awake' and 'OnEnable' must chain base-first.)",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A read through a dictionary's key indexer, which has no answer for a key that is not
        /// there, where <c>TryGetValue</c> reports the miss.
        /// </summary>
        /// <remarks>
        /// <b>This is the one member of the family that is OFF by default, and rule 17 of
        /// <c>.llm/context.md</c> -- every <c>WUH###</c> is on by default -- is deliberately
        /// deviated from here.</b> The other ten report a shape that is wrong wherever it appears.
        /// This one reports a shape that is CORRECT wherever the key is known present, which is
        /// most of the places it appears, so shipping it on would hand a consumer a wall of
        /// findings on their first build after a package upgrade and bury the ten that are not
        /// judgment calls. A rule nobody can read is worse than a rule nobody enabled. The severity
        /// ceiling is unchanged: <see cref="DiagnosticSeverity.Warning"/>, never above.
        /// <para>
        /// The type test is <c>IDictionary&lt;TKey, TValue&gt;</c> or
        /// <c>IReadOnlyDictionary&lt;TKey, TValue&gt;</c> plus an indexer taking the key.
        /// <c>System.Text.RegularExpressions.GroupCollection</c> -- <c>match.Groups["name"]</c>,
        /// the site the owner flagged on #652 -- is covered on top of that test rather than by it,
        /// because it implements <c>IReadOnlyDictionary&lt;string, Group&gt;</c> only from .NET Core
        /// 3.0 and NOT on the netstandard2.1 surface Unity compiles against. Covering it is
        /// deliberate, and it is the worst case rather than an accidental one: its indexer does NOT
        /// throw on a name the pattern never declared. It hands back a <c>Group</c> whose
        /// <c>Success</c> is <c>false</c>, so a typo'd group name reads as "the group did not
        /// match" forever, and nothing anywhere says the group does not exist.
        /// </para>
        /// <para>
        /// <b>Scope, honestly stated: the shape is normal in a test OF a dictionary, and the
        /// package does not hold its own test trees to this rule.</b> Measured over Runtime/,
        /// Editor/ and Tests/ together, 346 sites, of which 286 are under Tests/ and are dominated
        /// by fixtures whose subject IS the indexer -- <c>Assert.AreEqual(1, map["a"])</c> asserts
        /// what the indexer does, and rewriting it through <c>TryGetValue</c> deletes the assertion.
        /// So <c>Generator~/CheckProjects.ruleset</c> is referenced by the two gates that compile
        /// Runtime/ and Editor/ and deliberately not by the two that compile Tests/. A consumer
        /// enabling WUH010 over their own test assembly should expect the same and scope it the
        /// same way.
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor DictionaryIndexerReadThrowsOnMiss =
            new DiagnosticDescriptor(
                "WUH010",
                "A dictionary indexer read has no answer for a missing key",
                "This reads '{0}' through its key indexer, which has nothing to return for a key that is absent: it throws 'KeyNotFoundException', or -- for 'GroupCollection' -- hands back a 'Group' that never matched, so a name the pattern does not declare reads as an ordinary miss forever. Call 'TryGetValue' and handle the absent key on the spot. WUH010 is off by default, as WUH013 is, because reading a key that is known present is correct and ubiquitous and an on-by-default rule here would bury the correctness rules; turn it on with a '<Rule Id=\"WUH010\" Action=\"Warning\" />' line in 'Assets/Default.ruleset'.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>
        /// A write that changes a serialized string comparer after a collection has already used
        /// that comparer to choose its key buckets.
        /// </summary>
        /// <remarks>
        /// The collection retains the comparer by reference, so the write changes how future
        /// lookups hash without moving any existing key. The entry remains present but unreachable.
        /// <c>SerializedStringComparer.Freeze()</c> pins the rule and makes later field writes safe
        /// no-ops (#663).
        /// </remarks>
        internal static readonly DiagnosticDescriptor ComparerModeChangesAfterCollectionUse =
            new DiagnosticDescriptor(
                "WUH011",
                "Changing this comparer can make collection keys unreachable",
                "'{0}' has already been handed to a collection, so changing 'compareMode' changes where that collection looks without moving the keys it already stored. Call 'Freeze()' when constructing the collection, or set 'compareMode' before the collection is built.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A walk of a Unity-serialized collection of object references that dereferences a row
        /// without testing it.
        /// </summary>
        /// <remarks>
        /// A serialized <c>List&lt;T&gt;</c> holds references. Delete or rename the asset a row
        /// names and Unity leaves the row behind, empty -- so "the list is authored correctly" is
        /// not a property any authoring step preserves, and no editing session has to have happened
        /// for it to stop being true. The row also empties when a component is taken off a prefab,
        /// which is a far more ordinary edit than deleting a file.
        /// <para>
        /// The asymmetry is the point. In two of the five sites measured the author had already
        /// thought about null, in the seam they wrote by hand, four lines from the offending loop:
        /// the guarded seam is the one somebody wrote, and the unguarded one is the serialized
        /// field, which nobody thinks of as an input. Compaction counts as the guard, because where
        /// a list is walked more than once the right repair is to drop the null rows once rather
        /// than test each row forever -- and a rule that makes the code worse in order to be
        /// satisfied is a rule people route around (#628).
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor SerializedRowDereferencedWithoutTest =
            new DiagnosticDescriptor(
                "WUH012",
                "A serialized collection of references is untrusted data",
                "'{0}' carries serialized references, so a row goes empty whenever the asset or component it names is deleted -- with nobody editing and nothing else changing. This walk dereferences '{1}' without testing it, and in OnEnable, Awake or Start the throw lands before everything after it in the same method. Test the row, or drop the null rows once with RemoveAll before the walk.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true,
                customTags: new[] { "CompilationEnd" }
            );

        /// <summary>
        /// A forward counting loop whose index only reads elements of an allocation-free sequence.
        /// </summary>
        /// <remarks>
        /// <c>foreach</c> over an array or a <c>List&lt;T&gt;</c> is allocation-free: the array form
        /// compiles to an indexed loop and <c>List&lt;T&gt;</c> returns a struct enumerator the JIT
        /// keeps on the stack. The exception is an interface -- <c>IReadOnlyList&lt;T&gt;</c> and
        /// <c>IList&lt;T&gt;</c> hand back <c>IEnumerator&lt;T&gt;</c>, which boxes -- so a counting
        /// loop there is correct and is not reported. Neither is a loop whose body reads the index,
        /// walks a non-unit stride, runs backwards, or does not start at zero.
        /// <para>
        /// The second member of this family that ships <b>off by default</b>, for the reason the
        /// criterion names: the rule is right and the shape is everywhere. Measured 2026-09-01 at
        /// <b>127 sites</b> across <c>Runtime/</c>, <c>Editor/</c> and <c>Tests/</c>, so on by
        /// default it would bury the eleven correctness rules on a consumer's first build after an
        /// upgrade. The package opts in once the population is worked down (#671).
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor CountingLoopOverAllocationFreeSequence =
            new DiagnosticDescriptor(
                "WUH013",
                "This loop can be a foreach",
                "'{0}' is a '{1}', which 'foreach' walks without boxing an enumerator, and this loop never uses '{2}' for anything but indexing it. Write it as 'foreach' so the loop says what it does. A counting loop is the right shape over an interface like 'IReadOnlyList<T>', whose enumerator boxes, and wherever the body needs the index itself. Off by default: turn it on with '<Rule Id=\"WUH013\" Action=\"Warning\" />' in 'Assets/Default.ruleset'.",
                "Style",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>
        /// A <c>struct</c> implementing <see cref="System.IDisposable"/> whose <c>Dispose</c>
        /// assigns, so every copy re-runs the same assignment.
        /// </summary>
        /// <remarks>
        /// This is the other half of "a disposable struct is <c>readonly</c>", and the half that
        /// shipped three times in one project. <c>readonly</c> settles the mutable-flag defect: a
        /// struct that tracks "have I been disposed?" in one of its own fields tracks it per COPY,
        /// so a copy handed to a method cannot see that the original finished. It settles nothing
        /// about a scope that captures a global and restores it from its own field -- every copy
        /// agrees about WHAT to put back and none of them about WHETHER it already has, so a second
        /// <c>Dispose</c> re-imposes a value the world has moved past, which reads as "something
        /// else changed it back".
        /// <para>
        /// The mechanical signal is an assignment inside <c>Dispose</c>, and the line is drawn at
        /// what the assignment TARGETS. A write to one of the struct's own fields, or to a static
        /// anywhere, is per-copy or global state and is reported. A write to a local, an array
        /// element, or a member of an object the struct merely holds a reference to is not: that
        /// object is shared by every copy, which is exactly where such state is supposed to live,
        /// and it is the shape of every correct disposable this package ships
        /// (<c>SemaphoreLease</c>, <c>PooledResource&lt;T&gt;</c>, <c>IndentLevelScope</c>). Giving
        /// a claim back is a CALL to whoever issued it; <c>RestorableGlobal&lt;T&gt;</c> is that
        /// issuer for the borrow-a-global case (#627).
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor DisposableStructDisposeAssigns =
            new DiagnosticDescriptor(
                "WUH014",
                "A disposable struct's cleanup assigns, so every copy re-applies it",
                "'{0}' is a disposable struct, and its cleanup assigns to {1}. A struct is copied by every assignment, argument pass and capture, and nothing outside the struct records that one of those copies has already run -- so this assignment is applied again by the next copy that is disposed, re-imposing a value the world has already moved past. Put the state every copy must agree on outside the struct: borrow the global through 'RestorableGlobal<T>', whose scope hands an id back to its owner, or call the object that issued the claim instead of assigning.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A core Unity lifecycle callback whose signature cannot be invoked as a callback.
        /// </summary>
        internal static readonly DiagnosticDescriptor InvalidUnityLifecycleSignature =
            new DiagnosticDescriptor(
                "WUH015",
                "Unity lifecycle callback has an invalid signature",
                "'{0}' is named as a Unity callback but must be a non-generic instance method with signature {1}. Rename it if it is an ordinary helper, or correct its signature.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A Unity callback hides an ancestor callback instead of overriding it.
        /// </summary>
        internal static readonly DiagnosticDescriptor HiddenUnityCallback =
            new DiagnosticDescriptor(
                "WUH016",
                "Unity callback hides an inherited callback",
                "'{0}' hides Unity callback '{1}'. Review which initialization or cleanup must run; use a virtual callback and override with an explicit base call where both are needed. Suppress this warning when hiding is intentional.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A <c>GetComponent</c> call compared against null, which is <c>TryGetComponent</c>'s
        /// question asked in the form Unity documents as the allocating one.
        /// </summary>
        /// <remarks>
        /// The comparison throws the component away, so the whole expression asks only whether one
        /// is present -- and that is the question <c>TryGetComponent</c> exists to answer. Unity
        /// documents the difference as an Editor allocation: <c>GetComponent</c> allocates when the
        /// component is absent and <c>TryGetComponent</c> does not. The cost is therefore invisible
        /// to a profiler run in a player and paid by every author every day, which is the worst
        /// shape a cost can have (#741).
        /// <para>
        /// <b>Scope is the same-object <c>GetComponent</c>, declared on
        /// <c>UnityEngine.Component</c> or <c>UnityEngine.GameObject</c>, in its generic and
        /// <c>System.Type</c> forms.</b> Three exclusions, each because the diagnostic could not
        /// name a fix that exists. <c>GetComponentInChildren</c> and <c>GetComponentInParent</c>
        /// search a hierarchy, and neither Unity nor this package ships a non-allocating existence
        /// query for one -- there is no <c>TryGetComponentInChildren</c>, and <c>HasComponent</c>
        /// forwards to <c>TryGetComponent</c>, so it is same-object too. <c>GetComponent(string)</c>
        /// has no <c>Try</c> counterpart at all. And <c>Helpers.GetComponent&lt;T&gt;(this
        /// Object)</c>, this package's own dispatching extension, hands back <c>default</c> for a
        /// target that is neither a <c>GameObject</c> nor a <c>Component</c>, so a null comparison
        /// there is a test of the TARGET rather than an existence query.
        /// </para>
        /// <para>
        /// The fix named for a concrete component type is <c>HasComponent&lt;T&gt;()</c>, which is
        /// in scope wherever this diagnostic can fire: the analyzer sits under
        /// <c>Runtime/Analyzers</c> beside the runtime asmdef, so Unity applies it to that assembly
        /// and to every assembly referencing it -- the same placement contract
        /// <c>scripts/tests/test-analyzer-placement.js</c> pins. Its <c>where T : Object</c>
        /// constraint is the one case where it is not: <c>GetComponent&lt;T&gt;()</c> accepts an
        /// interface, so an interface type argument is offered <c>TryGetComponent(out T _)</c>
        /// instead.
        /// </para>
        /// <para>
        /// <b>On by default</b>, which rule 17 of <c>.llm/context.md</c> asks of every member of
        /// this family and which the population supports rather than merely permits. Measured
        /// 2026-09-07 across <c>Runtime/</c>, <c>Editor/</c> and <c>Tests/</c>: <b>seven sites, all
        /// of them under <c>Tests/</c></b> and none in shipped code, against the 346 and 306 that
        /// put <see cref="DictionaryIndexerReadThrowsOnMiss"/> and
        /// <see cref="CountingLoopOverAllocationFreeSequence"/> behind an opt-in. The shape is also
        /// unlike theirs in kind: a key that is known present makes an indexer read correct, where
        /// a discarded <c>GetComponent</c> result has no case in which the comparison is the better
        /// spelling. All seven were converted.
        /// </para>
        /// <para>
        /// <c>is null</c> and <c>is not null</c> on a <c>GetComponent</c> result are reported here
        /// as well, and <see cref="NullPropagationOnUnityObject"/> reports them too. The overlap is
        /// deliberate: the two diagnostics report different defects in one expression -- WUH003 that
        /// a CLR null test does not see a destroyed object, WUH017 that the result is thrown away --
        /// and WUH003's fix alone leaves the allocation, so an author told only that would write
        /// <c>!= null</c> and keep it. <c>TryGetComponent</c> settles both.
        /// </para>
        /// </remarks>
        internal static readonly DiagnosticDescriptor GetComponentComparedAgainstNull =
            new DiagnosticDescriptor(
                "WUH017",
                "A GetComponent allocates in the Editor when the component is absent",
                "'{0}' calls 'GetComponent', which Unity documents as allocating in the Editor when the component is absent. '{1}' avoids that allocation and reports absence; use what it writes, or '{2}' where only the answer is wanted. The default shape reports a null comparison; the opt-in stricter shape also reports a stored or used result.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>
        /// A string equality operator whose comparison rules are implicit.
        /// </summary>
        /// <remarks>
        /// This rule is opt-in because ordinal equality is correct for identifiers and paths while
        /// culture-aware equality can be correct for user-facing text. The compiler cannot choose
        /// that policy for the caller, but it can require the caller to state it (#807).
        /// </remarks>
        internal static readonly DiagnosticDescriptor StringEqualityHasImplicitComparison =
            new DiagnosticDescriptor(
                "WUH018",
                "String comparison has implicit policy",
                "'{0}' uses an implicit string comparison policy. Pass an explicit StringComparison or CultureInfo that matches this data. WUH018 is off by default; turn it on with '<Rule Id=\"WUH018\" Action=\"Warning\" />' in 'Assets/Default.ruleset'.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );
        internal static readonly DiagnosticDescriptor RepeatedStableLoopBound =
            new DiagnosticDescriptor(
                "WUH019",
                "Counting loop repeatedly reads a stable bound",
                "Cache '{0}' in a named local only when the bound is stable and its getter is safe to read fewer times; otherwise keep a live 'while' loop or walk backwards when the body changes the bound. WUH019 is off by default; enable it in your analyzer ruleset.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>
        /// A throwing stack or queue read with an available non-throwing alternative.
        /// </summary>
        internal static readonly DiagnosticDescriptor HardCollectionRead = new DiagnosticDescriptor(
            "WUH020",
            "Use an available Try method for stack and queue reads",
            "'{0}.{1}' fails when the collection is empty. Use '{2}(out value)' and handle its boolean result, including after a Count guard; a separate guard can become stale before the read.",
            "Correctness",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        /// <summary>A repeated collection Count observation without an intervening execution boundary.</summary>
        internal static readonly DiagnosticDescriptor RepeatedCollectionCount =
            new DiagnosticDescriptor(
                "WUH021",
                "Collection size is read repeatedly",
                "'{0}' reads a size again on this evaluation path. Read the size once when one snapshot is intended. Getters and enumeration may execute custom code, and concurrent observations may differ; retain intentional live reads with a suppression. WUH021 is opt-in.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>A boxing conversion of a disposable value type.</summary>
        internal static readonly DiagnosticDescriptor DisposableStructBoxing =
            new DiagnosticDescriptor(
                "WUH022",
                "Boxing a disposable value can allocate",
                "Converting '{0}' to a reference type boxes a copy and can allocate. Keep the concrete disposable type in a using scope or use a generic parameter constrained to IDisposable. Suppress intentional interface boundaries; this allocation warning does not prove ownership or replace runtime copy safety.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>A public struct without its own typed equality interface.</summary>
        internal static readonly DiagnosticDescriptor PublicStructMissingTypedEquality =
            new DiagnosticDescriptor(
                "WUH023",
                "Public structs should implement typed equality",
                "'{0}' does not implement IEquatable of itself. Add typed Equals and matching object equality and hashing. WUH023 is opt-in; ref structs are excluded because Unity's C# version cannot implement this interface for them.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>A typed enum helper is available for this operation.</summary>
        internal static readonly DiagnosticDescriptor EnumHelperAvailable =
            new DiagnosticDescriptor(
                "WUH024",
                "Use a typed enum helper",
                "Consider '{0}' from WallstopStudios.UnityHelpers.Core.Extension. Typed flag checks avoid boxing; cached names retain previously seen values. WUH024 is opt-in.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>An unsupported relational field declaration.</summary>
        internal static readonly DiagnosticDescriptor UnsupportedRelationalField =
            new DiagnosticDescriptor(
                "WUH025",
                "Relational field type is unsupported",
                "Relational field '{0}' has unsupported type '{1}'. Use a component, interface, object base type, or a vector array, List<T>, or HashSet<T> of those values. Runtime binding leaves unsupported fields unchanged.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>A bitwise operator on boolean operands.</summary>
        internal static readonly DiagnosticDescriptor BooleanBitwiseOperation =
            new DiagnosticDescriptor(
                "WUH026",
                "Use explicit boolean logic",
                "Use '{0}' for boolean logic. Preserve both operand evaluations and their order with named locals when either may have side effects; do not short-circuit a required call. Nullable booleans require explicit null handling to preserve their three-valued truth table.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>An explicit caller name that the compiler can provide.</summary>
        internal static readonly DiagnosticDescriptor RedundantCallerName =
            new DiagnosticDescriptor(
                "WUH027",
                "Let the compiler provide the caller name",
                "Omit '{0}' and let CallerMemberName supply the caller name. The explicit value is the current method name and omitting it selects the same overload. Preserve forwarded names and intentional diagnostic labels.",
                "Maintainability",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>An immediate clear of an already empty pooled collection.</summary>
        internal static readonly DiagnosticDescriptor RedundantPooledClear =
            new DiagnosticDescriptor(
                "WUH028",
                "Use the empty collection returned by Buffers",
                "Remove this immediate Clear. Known Buffers collections are empty when rented and clear on return. Retain clears after actual use and the cleanup of custom pools.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>Member declarations outside the package's opt-in ordering policy.</summary>
        internal static readonly DiagnosticDescriptor MemberDeclarationsOutOfOrder =
            new DiagnosticDescriptor(
                "WUH029",
                "Member declarations are out of order",
                "'{0}' in '{1}' appears after {2}. Order constants, events, delegates, static properties, static fields, properties, fields, constructors, static methods and methods; use public, protected, internal, private order within each tier, and place nested types last. Review initializer and conditional-compilation dependencies before moving declarations.",
                "Maintainability",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>A string method without an explicit comparison or culture policy.</summary>
        internal static readonly DiagnosticDescriptor StringMethodHasImplicitComparison =
            new DiagnosticDescriptor(
                "WUH030",
                "State the string comparison or culture policy",
                "'{0}' leaves its comparison or culture policy implicit. Choose an overload with StringComparison or CultureInfo, or use invariant casing when appropriate.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>A player-assembly import of a namespace or type that only exists in editor builds.</summary>
        internal static readonly DiagnosticDescriptor EditorOnlyNamespaceImported =
            new DiagnosticDescriptor(
                "WUH031",
                "Editor-only namespace imported in player code",
                "'{0}' is imported outside any editor-only conditional, but it exists only in editor builds. The editor compile accepts this and a player build removes it, so the player fails where no editor or test run did. Guard the import with '#if UNITY_EDITOR', or remove it. A referenced assembly marks its editor-only types with 'EditorOnlyTypeAttribute' so this rule can see them.",
                "Correctness",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: true
            );

        /// <summary>An import of the System.Linq namespace family resolved in its lexical scope.</summary>
        internal static readonly DiagnosticDescriptor SystemLinqNamespaceImported =
            new DiagnosticDescriptor(
                "WUH032",
                "System.Linq namespace imported",
                "'{0}' is imported. Replace the import with explicit loops, or suppress this warning where the import is intentional. WUH032 is opt-in; enable it in your analyzer ruleset.",
                "Maintainability",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );

        /// <summary>A manual element-by-element copy loop with exact array or list types.</summary>
        internal static readonly DiagnosticDescriptor ManualCopyLoop = new DiagnosticDescriptor(
            "WUH033",
            "Manual copy loop can use a bulk copy",
            "'{0}' is copied into '{1}' one element at a time. Use '{2}' to copy it in bulk when the source and destination are non-null and, for an array destination, the destination is at least as long as the source. WUH033 is opt-in; enable it in your analyzer ruleset.",
            "Performance",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: false
        );

        /// <summary>Reports a rental that loses the lease needed to return a pooled item.</summary>
        internal static readonly DiagnosticDescriptor DiscardedPoolLease = new DiagnosticDescriptor(
            "WUH034",
            "A discarded pool lease prevents the item from returning to the pool",
            "Keep the lease returned by 'WallstopGenericPool<T>.{0}' and dispose it after the last use. If a caller needs the item, pass the lease with it or return an independent copy.",
            "Correctness",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        /// <summary>An iterator returned to a caller that never drives it.</summary>
        internal static readonly DiagnosticDescriptor DiscardedIterator = new DiagnosticDescriptor(
            "WUH035",
            "Discarded iterator",
            "'{0}' returns an IEnumerator that is discarded. An iterator body runs only when driven. Use yield return, a helper that drives it, or StartCoroutine and keep the handle.",
            "Correctness",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        /// <summary>A manual step that can skip a yielded child iterator.</summary>
        internal static readonly DiagnosticDescriptor UnobservedCurrent = new DiagnosticDescriptor(
            "WUH036",
            "Manual iterator step ignores Current",
            "'{0}' advances an iterator without consuming Current. A nested IEnumerator can be skipped. Use StartCoroutine or forward the Current value with yield return.",
            "Correctness",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: false
        );

        /// <summary>An iterator that needs a rendered frame to resume.</summary>
        internal static readonly DiagnosticDescriptor EndOfFrameWait = new DiagnosticDescriptor(
            "WUH037",
            "Iterator waits for rendering",
            "WaitForEndOfFrame needs rendering and cannot resume in Editor -batchmode. Use yield return null for a frame delay. Keep the wait for frame buffer capture or readback.",
            "Correctness",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: false
        );

        /// <summary>A direct yield operand allocated on each loop iteration.</summary>
        internal static readonly DiagnosticDescriptor LoopYieldAllocation =
            new DiagnosticDescriptor(
                "WUH038",
                "Yield instruction allocated in a loop",
                "'{0}' allocates on each pass through this yield. Cache the instruction outside the loop only if its timing is fixed and reuse is safe.",
                "Performance",
                DiagnosticSeverity.Warning,
                isEnabledByDefault: false
            );
    }
}
