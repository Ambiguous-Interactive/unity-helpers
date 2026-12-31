// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    [TestFixture]
    public sealed class CoroutineAnalyzerTests
    {
        private const string Drop = "WUH035";
        private const string Pump = "WUH036";
        private const string Wait = "WUH037";
        private const string Allocation = "WUH038";

        private const string Surroundings =
            @"
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using WallstopStudios.UnityHelpers.Utils;
using E = System.Collections;
using Frame = UnityEngine.WaitForEndOfFrame;
using static Factory;

namespace UnityEngine {
    public sealed class Coroutine { }
    public sealed class WaitForEndOfFrame { }
    public sealed class WaitForFixedUpdate { }
    public sealed class WaitForSeconds { public WaitForSeconds(float delay) { } }
    public sealed class WaitForSecondsRealtime { public WaitForSecondsRealtime(float delay) { } }
    public class MonoBehaviour {
        protected Coroutine StartCoroutine(IEnumerator routine) { return null; }
    }
}
namespace WallstopStudios.UnityHelpers.Utils {
    public static class Buffers {
        public static readonly Frame WaitForEndOfFrame = new();
    }
}
namespace Other {
    public interface IEnumerator { }
    public sealed class WaitForEndOfFrame { }
    public sealed class WaitForSeconds { }
    public sealed class Enumerator { public bool MoveNext() { return false; } }
}
public interface IRoutine { IEnumerator Run(); }
public sealed class Explicit : IRoutine { IEnumerator IRoutine.Run() { yield return null; } }
public sealed class Cursor : IEnumerator<int> {
    public int Current { get { return 0; } }
    object IEnumerator.Current { get { return Current; } }
    public bool MoveNext() { return false; }
    public void Reset() { }
    public void Dispose() { }
}
public sealed class Hidden : IEnumerator {
    public object Current { get { return null; } }
    bool IEnumerator.MoveNext() { return false; }
    public bool MoveNext() { return false; }
    public void Reset() { }
}
public struct ValueCursor : IEnumerator {
    public object Current { get { return null; } }
    public bool MoveNext() { return false; }
    public void Reset() { }
}
public class BaseCursor {
    public object Current { get; set; }
    public bool MoveNext() { return false; }
    public void Reset() { }
}
public sealed class Inherited : BaseCursor, IEnumerator { }
public static class Factory {
    public static E.IEnumerator Begin() { yield return null; }
    public static global::System.Collections.Generic.IEnumerator<T> Make<T>(T item) { yield return item; }
    public static bool MoveNext(this string text) { return false; }
}
public sealed class Subject : MonoBehaviour {
    private IEnumerator saved;
    private Coroutine handle;
    private WaitForSeconds cached = new(1);
    private static void Consume(object value) { }
    private static object Wrap(object value) { return value; }
    private static IEnumerator Child() { yield return Begin(); }
";
        private const string AllShapes =
            @"
void Open() { Begin(); }
IEnumerator Loop(IEnumerator e) {
    while (e.MoveNext()) { }
    while (true) { yield return new Frame(); }
}";

        private static readonly MetadataReference CoreLibrary = MetadataReference.CreateFromFile(
            typeof(object).Assembly.Location
        );

        private static ImmutableArray<Diagnostic> Analyze(
            string members,
            bool optIn = true,
            string only = null,
            ReportDiagnostic severity = ReportDiagnostic.Warn,
            string path = "Actions.cs",
            bool editor = false,
            bool standalone = false
        )
        {
            ImmutableDictionary<string, ReportDiagnostic> options = ImmutableDictionary<
                string,
                ReportDiagnostic
            >.Empty;
            if (only != null)
            {
                options = options.Add(only, severity);
            }
            else if (optIn)
            {
                options = options.Add(Pump, severity).Add(Wait, severity).Add(Allocation, severity);
            }
            CSharpParseOptions parse = new(LanguageVersion.CSharp9);
            if (editor)
            {
                parse = parse.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY_INCLUDE_TESTS");
            }
            SyntaxTree tree = CSharpSyntaxTree.ParseText(
                standalone ? members : Surroundings + members + "\n}",
                parse,
                path
            );
            CSharpCompilation compilation = CSharpCompilation.Create(
                "Actions.Tests",
                new[] { tree },
                new[] { CoreLibrary },
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(options)
            );
            Assert.IsEmpty(
                compilation
                    .GetDiagnostics()
                    .Where(item => item.Severity == DiagnosticSeverity.Error)
                    .Select(item => item.ToString())
                    .ToArray(),
                members
            );

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(
                        new DiscardedHandleAnalyzer(),
                        new IteratorPumpAnalyzer(),
                        new IteratorWaitAnalyzer()
                    )
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        private static void Expect(string members, params string[] ids)
        {
            ImmutableArray<Diagnostic> diagnostics = Analyze(members);
            Assert.That(diagnostics.Select(item => item.Id), Is.EquivalentTo(ids), members);
            foreach (Diagnostic diagnostic in diagnostics)
            {
                Assert.AreEqual(
                    DiagnosticSeverity.Warning,
                    diagnostic.Severity,
                    diagnostic.ToString()
                );
                Assert.IsTrue(diagnostic.Location.IsInSource);
            }
        }

        private static string PumpMethod(string body)
        {
            return "IEnumerator Run(IEnumerator e, IEnumerator<int> typed, Subject left, Subject right) { "
                + body
                + " yield break; }";
        }

        private static string Wrapper(string method)
        {
            return @"private sealed class Wrapper : IEnumerator {
    private IEnumerator inner;
    private bool ready;
    public object Current => inner.Current;
    public void Reset() { }
    "
                + method
                + " }";
        }

        [Test]
        public void IteratorDiagnosticsDoNotDependOnOtherPackageSymbols()
        {
            const string source =
                @"using System.Collections;
                class Driver {
                    void Run(IEnumerator e) {
                        Task();
                        while(e.MoveNext()) { }
                    }
                    IEnumerator Task() { yield return null; }
                }";
            Assert.That(
                Analyze(source, standalone: true).Select(item => item.Id),
                Is.EquivalentTo(new[] { Drop, Pump })
            );
        }

        [TestCase("void Start() { Begin(); }")]
        [TestCase("void Start() { Make(4); }")]
        [TestCase("void Start() => Begin();")]
        [TestCase("void Start() { ((IRoutine)new Explicit()).Run(); }")]
        [TestCase("void Start(IRoutine owner) { owner?.Run(); }")]
        [TestCase("void Start() { Action start = () => Child(); }")]
        [TestCase("void Start() { void Local() { Begin(); } Local(); }")]
        [TestCase("void Start() { _ = Begin(); }")]
        [TestCase("void Start(Func<IEnumerator> get) { get(); }")]
        [TestCase("void Start(IEnumerable<int> source) { source.GetEnumerator(); }")]
        public void DropsUseResolvedIteratorInterface(string members)
        {
            Expect(members, Drop);
        }

        [Test]
        public void AcquisitionAssertionsStillNeedToKeepTheEnumerator()
        {
            const string check =
                @"
private delegate void TestDelegate();
private static class Assert {
    public static void Throws<T>(TestDelegate action) where T : Exception { }
}
void Test() {
    IEnumerable<int> source = null;
";
            Expect(
                check + "Assert.Throws<NullReferenceException>(() => source.GetEnumerator()); }",
                Drop
            );
            Expect(
                check
                    + @"
    IEnumerator<int> enumerator = null;
    try {
        Assert.Throws<NullReferenceException>(() => enumerator = source.GetEnumerator());
    } finally {
        enumerator?.Dispose();
    }
}"
            );
        }

        [TestCase("void Start() { handle = StartCoroutine(Begin()); }")]
        [TestCase("Coroutine Start() { return StartCoroutine(Begin()); }")]
        [TestCase("IEnumerator Start() { yield return Child(); }")]
        [TestCase("void Start() { saved = Begin(); IEnumerator item = Child(); Consume(item); }")]
        [TestCase("void Start(IRoutine owner) { Consume(owner?.Run()); }")]
        [TestCase("void Start() { Func<IEnumerator> get = () => Child(); }")]
        [TestCase("IEnumerator Start() => Begin();")]
        [TestCase("void Start() { Consume(Make(1)); }")]
        [TestCase("void Start() { saved = _ = Begin(); }")]
        [TestCase(
            "void Start(IEnumerable<int> source) { foreach (int item in source) Consume(item); }"
        )]
        [TestCase("void Start() { IEnumerator _ = Child(); _ = Begin(); }")]
        [TestCase("void Start(Func<Cursor> get) { get(); }")]
        [TestCase("void Start(Func<Other.IEnumerator> get) { get(); }")]
        [TestCase("void Start(Func<IEnumerable<int>> get) { get(); }")]
        [TestCase("void Start(Func<Task<IEnumerator>> get) { get(); }")]
        [TestCase("void Start() { /* Begin(); */ Consume(\"Make(4);\"); }")]
        public void ObservedResultsAndOtherContractsAreSilent(string members)
        {
            Expect(members);
        }

        [TestCase("while (e.MoveNext()) { Consume(null); }")]
        [TestCase("for (; e.MoveNext(); e.MoveNext()) Consume(e.Current);")]
        [TestCase("for (;; e.MoveNext()) Consume(saved.Current);")]
        [TestCase("for (; e.MoveNext(); Consume(e.Current)) { e = Begin(); }")]
        [TestCase("while (e.MoveNext()) { var a = saved ?? e; yield return a.Current; }")]
        [TestCase(
            "while (e.MoveNext()) { e = null; var a = e ?? Begin(); yield return a.Current; }"
        )]
        [TestCase("for (; e.MoveNext();) { }")]
        [TestCase("do { Consume(null); } while (e.MoveNext());")]
        [TestCase("if (e.MoveNext()) { Consume(null); }")]
        [TestCase("if (e.MoveNext()) { } else { Consume(e.Current); }")]
        [TestCase("if (!e.MoveNext()) { Consume(e.Current); yield break; }")]
        [TestCase(
            "if (!e.MoveNext()) { Consume(e.Current); yield break; } else yield return null;"
        )]
        [TestCase(
            "if (!e.MoveNext() || !(saved.Current is IEnumerator child)) yield break; else yield return child;"
        )]
        [TestCase("if (e.Current == null || !e.MoveNext()) yield break; else yield return null;")]
        [TestCase(
            "if (!e.MoveNext() || (e = saved) == null || e.Current == null) yield break; else yield return e;"
        )]
        [TestCase("if (e.MoveNext() is false) Consume(e.Current);")]
        [TestCase("if (e?.MoveNext() is not true) { Consume(e.Current); yield break; }")]
        [TestCase("if (e.MoveNext() is not false) { } else { Consume(e.Current); }")]
        [TestCase("if (e.MoveNext() is true) yield break; yield return e.Current;")]
        [TestCase("if (e.MoveNext() is false) yield break; yield return saved.Current;")]
        [TestCase("if (e == null || !e.MoveNext()) yield break; yield return null;")]
        [TestCase("if (e == null || !e.MoveNext()) { Consume(e.Current); yield break; }")]
        [TestCase("if (e.MoveNext() || left == null) yield break; yield return e.Current;")]
        [TestCase("if (e.MoveNext() || e.Current != null) yield return null;")]
        [TestCase(
            "IEnumerator alias; alias = e = saved; e = Begin(); while (e.MoveNext()) yield return alias.Current;"
        )]
        [TestCase("if (!e.MoveNext() && e.Current != null) yield break;")]
        [TestCase("if (e?.MoveNext() is true || e.Current != null) yield return null;")]
        [TestCase(
            "Subject original = left; while (left.saved.MoveNext()) { left.saved = (left = right).saved; yield return original.saved.Current; }"
        )]
        [TestCase(
            "var list = new List<IEnumerator>(); while (list[0].MoveNext()) yield return list[1].Current;"
        )]
        [TestCase("if (e?.MoveNext() == true) { }")]
        [TestCase("while (e.MoveNext()) { } Consume(e.Current);")]
        [TestCase("Consume(e.Current); while (e.MoveNext()) { }")]
        [TestCase("while (true) { Consume(e.Current); if (!e.MoveNext()) break; }")]
        [TestCase("while (e.MoveNext()) { _ = e.Current; }")]
        [TestCase("while (e.MoveNext()) { Consume(nameof(e.Current)); }")]
        [TestCase("while (e.MoveNext()) { Func<object> later = () => e.Current; }")]
        [TestCase("while (e.MoveNext()) { IEnumerator Later() { yield return e.Current; } }")]
        [TestCase("while (e.MoveNext()) { yield return saved.Current; }")]
        [TestCase("while (e.MoveNext()) { e = saved; yield return e.Current; }")]
        [TestCase(
            "while (e.MoveNext()) { e = saved.Current as IEnumerator; yield return e?.Current; }"
        )]
        [TestCase("while (e.MoveNext()) { if ((e = saved) != null) yield return e.Current; }")]
        [TestCase("e = e.MoveNext() ? saved : null; yield return e?.Current;")]
        [TestCase(
            "IEnumerator alias = e; alias = saved; while (e.MoveNext()) { yield return alias.Current; }"
        )]
        [TestCase(
            "IEnumerator saved = e; while (saved.MoveNext()) { yield return this.saved.Current; }"
        )]
        [TestCase("while (left.saved.MoveNext()) { yield return right.saved.Current; }")]
        [TestCase("while (((IEnumerator)typed).MoveNext()) { Consume(e.Current); }")]
        [TestCase("while (typed.MoveNext()) { }")]
        [TestCase("while (new Cursor().MoveNext()) { }")]
        [TestCase("while (((IEnumerator)new Hidden()).MoveNext()) { }")]
        [TestCase("Consume(e.MoveNext());")]
        [TestCase("Action refresh = () => Consume(e.MoveNext());")]
        [TestCase("IEnumerator a = e; e = saved; while (a.MoveNext()) yield return e.Current;")]
        [TestCase("IEnumerator a = e; e = Begin(); while (a.MoveNext()) yield return e.Current;")]
        [TestCase("var a = new Inherited(); while (a.MoveNext()) { }")]
        [TestCase("var a = new Inherited(); while (a.MoveNext()) a.Current = null;")]
        [TestCase(
            "ValueCursor cursor = default; IEnumerator boxed = cursor; while (cursor.MoveNext()) yield return boxed.Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (((IEnumerator)cursor).MoveNext()) yield return cursor.Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; ValueCursor copy = cursor; while (cursor.MoveNext()) yield return copy.Current;"
        )]
        [TestCase(
            "IEnumerator a = saved; saved = Begin(); while (a.MoveNext()) yield return saved.Current;"
        )]
        [TestCase(
            "IEnumerator a = left.saved; left.saved = Begin(); while (a.MoveNext()) yield return left.saved.Current;"
        )]
        [TestCase(
            "Subject proxy = left; proxy = right; while (left.saved.MoveNext()) yield return proxy.saved.Current;"
        )]
        [TestCase(
            "Subject proxy = left; left = right; while (left.saved.MoveNext()) yield return proxy.saved.Current;"
        )]
        [TestCase(
            "while (left.saved.MoveNext()) { left = right; yield return left.saved.Current; }"
        )]
        [TestCase("while (e.MoveNext()) { _ = e?.Current; }")]
        [TestCase("while (e.MoveNext()) { _ = _ = e.Current; }")]
        [TestCase(
            "IEnumerator original = e; IEnumerator alias = e = saved; while (original.MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator original = left.saved; IEnumerator alias = left.saved = right.saved; while (original.MoveNext()) yield return alias.Current;"
        )]
        [TestCase("if (left != null && !e.MoveNext()) Consume(e.Current);")]
        [TestCase("if (left != null && e.MoveNext() is false) yield return e.Current;")]
        [TestCase(
            "if (left != null && !e.MoveNext()) yield break; else yield return saved.Current;"
        )]
        [TestCase("if (!!e.MoveNext()) yield break; else Consume(e.Current);")]
        [TestCase("if (!!e.MoveNext() || e.Current != null) yield return null;")]
        [TestCase("if (!(!e.MoveNext() || left == null)) yield return null; Consume(e.Current);")]
        [TestCase("if (e.MoveNext() && left != null) yield return null; Consume(e.Current);")]
        [TestCase("if (e.MoveNext() || (saved = e) == null) yield return saved.Current;")]
        [TestCase("while (!e.MoveNext()) Consume(e.Current);")]
        [TestCase("for (; e.MoveNext() == false;) Consume(e.Current);")]
        [TestCase("do { yield return e.Current; } while (!!!e.MoveNext());")]
        [TestCase("if (e?.MoveNext() ?? false) Consume(null); else Consume(e?.Current);")]
        [TestCase("if (e?.MoveNext() ?? e?.Current != null) yield return null;")]
        [TestCase("if (e?.MoveNext() ?? (saved = e) == null) yield return saved.Current;")]
        [TestCase(
            "bool ready = left != null; if (e.MoveNext() ? ready : e.Current != null) yield return null;"
        )]
        [TestCase("yield return e.MoveNext() ? null : e.Current;")]
        [TestCase("if (!e.MoveNext() ? e.Current == null : left != null) yield break;")]
        [TestCase("if (left != null ? e.MoveNext() : e.Current != null) yield return null;")]
        [TestCase(
            "if (left != null ? (saved = e) == null : e.MoveNext()) yield return saved.Current;"
        )]
        [TestCase("if ((e.MoveNext() ? true : false) || e.Current != null) yield return null;")]
        [TestCase("bool ready = left != null; if (ready) e.MoveNext(); else Consume(e.Current);")]
        [TestCase("if (left != null) { e.MoveNext(); } else { Consume(e.Current); }")]
        [TestCase(
            "bool ready = left != null, running = right != null; while (running) { if (ready) { e.MoveNext(); } else { yield return e.Current; } }"
        )]
        [TestCase("while (!(e?.MoveNext() ?? false)) yield return e.Current;")]
        [TestCase("for (; e.MoveNext() ? false : left != null;) yield return e.Current;")]
        [TestCase("do { yield return e.Current; } while (e.MoveNext() ? false : true);")]
        [TestCase("if (e.MoveNext()) yield break; else Consume(null); yield return e.Current;")]
        [TestCase(
            "if (e.MoveNext()) Consume(null); else yield return null; yield return e.Current;"
        )]
        [TestCase(
            "void Replace(out IEnumerator cursor) { cursor = saved; } while (e.MoveNext()) { Replace(out e); yield return e.Current; }"
        )]
        [TestCase(
            "bool moved; if (moved = e.MoveNext()) yield return null; else yield return e.Current;"
        )]
        [TestCase("bool moved; if (!(moved = e.MoveNext())) yield return e.Current;")]
        [TestCase("bool moved; if (moved = !e.MoveNext()) yield return e.Current;")]
        [TestCase("bool moved; while ((moved = e.MoveNext()) == false) yield return e.Current;")]
        [TestCase(
            "bool moved; if ((moved = e.MoveNext()) || e.Current != null) yield return null;"
        )]
        [TestCase(
            "bool? moved; if ((moved = e?.MoveNext()) ?? false) yield break; else yield return e.Current;"
        )]
        [TestCase("do { e.MoveNext(); yield return e.Current; } while (e.MoveNext());")]
        [TestCase("do { yield return e.Current; } while (e.MoveNext() && e.MoveNext());")]
        [TestCase(
            "bool Replace(out IEnumerator x) { x = Begin(); return true; } do { yield return e.Current; } while (e.MoveNext() && Replace(out e));"
        )]
        [TestCase("do { yield return e.Current; } while (e.MoveNext() && (e = saved) != null);")]
        [TestCase(
            "do { IEnumerator alias = saved; yield return alias.Current; alias = e; } while (e.MoveNext());"
        )]
        [TestCase(
            "do { IEnumerator alias = saved; Consume(alias.Current); alias = e; } while (e.MoveNext());"
        )]
        [TestCase(
            "do { object item = left.saved.Current; yield return item; } while (right.saved.MoveNext());"
        )]
        [TestCase("do { _ = e.Current; } while (e.MoveNext());")]
        [TestCase(
            "do { Func<object> later = () => e.Current; Consume(later); } while (e.MoveNext());"
        )]
        [TestCase("do { e.MoveNext(); Consume(e.Current); } while (e.MoveNext());")]
        [TestCase("do { Consume(e.Current); } while (e.MoveNext() && (e = saved) != null);")]
        [TestCase("do { e = Begin(); yield return e.Current; } while (e.MoveNext());")]
        [TestCase("do { e = new Cursor(); yield return e.Current; } while (e.MoveNext());")]
        [TestCase(
            "do { e = new Inherited { Current = null }; yield return e.Current; } while (e.MoveNext());"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { ValueCursor copy = cursor; copy = default; yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { ValueCursor copy = cursor; if (copy.MoveNext()) yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { IEnumerator copy = cursor; if (copy.MoveNext()) yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) yield return ((IEnumerator)new ValueCursor()).Current;"
        )]
        [TestCase("IEnumerator alias; if ((alias = e).MoveNext()) yield return saved.Current;")]
        [TestCase("IEnumerator alias; while (e.MoveNext()) yield return (alias = saved).Current;")]
        [TestCase(
            "IEnumerator alias; if ((alias = Begin()).MoveNext()) yield return Begin().Current;"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = Begin()).MoveNext()) { alias = Begin(); yield return alias.Current; }"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = new Cursor()).MoveNext()) yield return new Cursor().Current;"
        )]
        [TestCase(
            "IEnumerator alias; List<int>.Enumerator cursor = default; if ((alias = cursor).MoveNext()) yield return cursor.Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; ValueCursor copy; if ((copy = cursor).MoveNext()) Consume(copy.Current);"
        )]
        [TestCase("if ((left.saved = Begin()).MoveNext()) yield return right.saved.Current;")]
        [TestCase(
            "ValueCursor cursor = default; ValueCursor copy; while (cursor.MoveNext()) yield return (copy = new ValueCursor()).Current;"
        )]
        [TestCase(
            "while (e.MoveNext()) { IEnumerator alias; if ((alias = e).MoveNext()) yield return alias.Current; }"
        )]
        public void PumpRequiresTheMatchingCurrentInScope(string body)
        {
            Expect(PumpMethod(body), Pump);
        }

        [TestCase("while (e.MoveNext()) { yield return e.Current; }")]
        [TestCase(
            "for (bool moved = e.MoveNext(); moved; moved = e.MoveNext()) yield return e.Current;"
        )]
        [TestCase("for (; e.MoveNext(); e = Begin()) yield return e.Current;")]
        [TestCase("for (;; Consume(e.Current)) { if (!e.MoveNext()) break; }")]
        [TestCase("while (e.MoveNext()) { var a = e ?? Begin(); yield return a.Current; }")]
        [TestCase("for (; e.MoveNext();) { Consume(e.Current); }")]
        [TestCase("do { yield return e.Current; } while (e.MoveNext());")]
        [TestCase("if (e.MoveNext()) yield return e.Current;")]
        [TestCase("if (e?.MoveNext() == true) yield return e.Current;")]
        [TestCase("while (true) { if (!e.MoveNext()) break; yield return e.Current; }")]
        [TestCase("if (!e.MoveNext()) yield break; yield return e.Current;")]
        [TestCase("if (e?.MoveNext() is not true) yield break; yield return e.Current;")]
        [TestCase("if (e.MoveNext() is false) yield break; yield return e.Current;")]
        [TestCase("if (e.MoveNext() is true) yield return e.Current;")]
        [TestCase("if (e.MoveNext() is not false) yield return e.Current;")]
        [TestCase(
            "if (e == null || e.MoveNext() is not true) yield break; yield return e.Current;"
        )]
        [TestCase("if (e.MoveNext() is not not false) yield break; yield return e.Current;")]
        [TestCase("if (e == null || !e.MoveNext()) yield break; yield return e.Current;")]
        [TestCase("if (!e.MoveNext() || left == null) yield break; yield return e.Current;")]
        [TestCase("if (e == null || e.MoveNext() == false) yield break; yield return e.Current;")]
        [TestCase("if (e.MoveNext() == false) yield break; yield return e.Current;")]
        [TestCase("if (e?.MoveNext() != true) yield break; yield return e.Current;")]
        [TestCase("while (e.MoveNext()) { object child = e.Current; yield return child; }")]
        [TestCase("if (!e.MoveNext()) Consume(null); else Consume(e.Current);")]
        [TestCase(
            "if (!e.MoveNext() || (e = e.Current as IEnumerator) == null) yield break; else yield return e;"
        )]
        [TestCase(
            "if (!e.MoveNext() || !(e.Current is IEnumerator child)) yield break; else yield return child;"
        )]
        [TestCase(
            "if (e?.MoveNext() is not true || e.Current == null) yield break; else yield return e;"
        )]
        [TestCase(
            "while (e.MoveNext()) { e = e.Current as IEnumerator; if (e == null) yield break; yield return e; }"
        )]
        [TestCase(
            "while (left.saved.MoveNext()) { left.saved = left.saved.Current as IEnumerator; yield return left.saved; }"
        )]
        [TestCase("while (e.MoveNext()) { e = saved = e.Current as IEnumerator; yield return e; }")]
        [TestCase(
            "IEnumerator alias = e; e = e.MoveNext() ? saved : null; yield return alias.Current;"
        )]
        [TestCase("if (e.MoveNext() && e.Current != null) Consume(0);")]
        [TestCase("if (e.MoveNext() && e.Current != null) yield return null;")]
        [TestCase(
            "IEnumerator alias; alias = e = saved; while (e.MoveNext()) yield return alias.Current;"
        )]
        [TestCase("if (!e.MoveNext() || e.Current != null) yield break;")]
        [TestCase("if (e?.MoveNext() is true && e.Current != null) yield return null;")]
        [TestCase(
            "while (right.saved.MoveNext()) { left.saved = (left = right).saved; yield return right.saved.Current; }"
        )]
        [TestCase("while (typed.MoveNext()) { yield return typed.Current; }")]
        [TestCase("while (((IEnumerator)typed).MoveNext()) { Consume(typed.Current); }")]
        [TestCase("while (left.saved.MoveNext()) { yield return left.saved.Current; }")]
        [TestCase("while (saved.MoveNext()) { yield return this.saved.Current; }")]
        [TestCase("IEnumerator alias = e; while (alias.MoveNext()) { yield return e.Current; }")]
        [TestCase("while (e.MoveNext()) { IEnumerator alias = e; yield return alias.Current; }")]
        [TestCase(
            "while (true) { bool moved; try { moved = e.MoveNext(); } catch { yield break; } if (!moved) break; yield return e.Current; }"
        )]
        [TestCase("bool moved = e.MoveNext(); Consume(moved); Consume(e.Current);")]
        [TestCase("while (new Other.Enumerator().MoveNext()) { }")]
        [TestCase("while (new Hidden().MoveNext()) { }")]
        [TestCase("while (\"text\".MoveNext()) { }")]
        [TestCase("yield return StartCoroutine(Child());")]
        [TestCase("var a = new Inherited(); while (a.MoveNext()) yield return a.Current;")]
        [TestCase("IEnumerator a = e; while (e.MoveNext()) { a = saved; yield return e.Current; }")]
        [TestCase("IEnumerator a = e; while (a.MoveNext()) { e = saved; yield return a.Current; }")]
        [TestCase("e = Begin(); IEnumerator a = e; while (e.MoveNext()) yield return a.Current;")]
        [TestCase("IEnumerator a = e; e = saved; while (e.MoveNext()) yield return saved.Current;")]
        [TestCase("var a = new BaseCursor(); while (a.MoveNext()) { }")]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) yield return cursor.Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; IEnumerator boxed = cursor; while (boxed.MoveNext()) yield return boxed.Current;"
        )]
        [TestCase(
            "IEnumerator boxed = new ValueCursor(); IEnumerator copy = boxed; while (boxed.MoveNext()) yield return copy.Current;"
        )]
        [TestCase(
            "IEnumerator a = saved, b = saved; saved = Begin(); while (a.MoveNext()) yield return b.Current;"
        )]
        [TestCase(
            "IEnumerator a = saved; while (saved.MoveNext()) { saved = Begin(); yield return a.Current; }"
        )]
        [TestCase(
            "Subject proxy = left; while (left.saved.MoveNext()) yield return proxy.saved.Current;"
        )]
        [TestCase(
            "Subject proxy = left; right.saved = Begin(); while (left.saved.MoveNext()) yield return proxy.saved.Current;"
        )]
        [TestCase(
            "Subject proxy = left; while (left.saved.MoveNext()) { left = right; yield return proxy.saved.Current; }"
        )]
        [TestCase("while (e.MoveNext()) { yield return _ = e.Current; }")]
        [TestCase("while (e.MoveNext()) { object item = _ = e?.Current; yield return item; }")]
        [TestCase(
            "IEnumerator alias = e = saved; while (e.MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator alias = left.saved = right.saved; while (right.saved.MoveNext()) yield return alias.Current;"
        )]
        [TestCase("if (left != null && !e.MoveNext()) yield break; else yield return e.Current;")]
        [TestCase(
            "if (left != null && !e.MoveNext()) yield break; else if (left != null) yield return e.Current;"
        )]
        [TestCase(
            "if (left != null && e.MoveNext() is false) yield break; if (left != null) yield return e.Current;"
        )]
        [TestCase("if (!!e.MoveNext()) yield return e.Current;")]
        [TestCase("if (!!e.MoveNext() && e.Current != null) yield return null;")]
        [TestCase("if (!(!e.MoveNext() || left == null)) yield return e.Current;")]
        [TestCase("if ((e.MoveNext() && left != null) || e.Current != null) yield return null;")]
        [TestCase("if (e.MoveNext() && left != null) yield break; else Consume(e.Current);")]
        [TestCase("if (e.MoveNext() || (e = saved) == null) yield return e.Current;")]
        [TestCase("if (e.MoveNext() || e.MoveNext()) yield return e.Current;")]
        [TestCase("while (!!e.MoveNext()) Consume(e.Current);")]
        [TestCase("for (; e.MoveNext() != false;) Consume(e.Current);")]
        [TestCase("do { yield return e.Current; } while (!!e.MoveNext());")]
        [TestCase("if (e?.MoveNext() ?? false) Consume(e?.Current); else Consume(null);")]
        [TestCase("if (!(e?.MoveNext() ?? false)) yield break; yield return e.Current;")]
        [TestCase("if (e?.MoveNext() ?? (e = saved) == null) yield return e.Current;")]
        [TestCase(
            "bool ready = left != null; if (e.MoveNext() ? e.Current != null : ready) yield return null;"
        )]
        [TestCase("yield return e.MoveNext() ? e.Current : null;")]
        [TestCase("if (!e.MoveNext() ? left != null : e.Current == null) yield break;")]
        [TestCase("if (left != null ? e.MoveNext() : (e = saved) == null) yield return e.Current;")]
        [TestCase(
            "IEnumerator original = e; if (left != null ? (e = saved) == null : e.MoveNext()) yield return original.Current;"
        )]
        [TestCase("if (e.MoveNext() ? false : true) yield break; yield return e.Current;")]
        [TestCase(
            "while (left != null) { if (right != null) { e.MoveNext(); yield return e.Current; } else { yield return null; } }"
        )]
        [TestCase("while (e?.MoveNext() ?? false) yield return e.Current;")]
        [TestCase("for (; e.MoveNext() ? left != null : false;) yield return e.Current;")]
        [TestCase("do { yield return e.Current; } while (e.MoveNext() ? true : false);")]
        [TestCase("if (e.MoveNext()) Consume(null); else yield break; yield return e.Current;")]
        [TestCase(
            "if (!e.MoveNext()) { yield break; } else { Consume(null); } yield return e.Current;"
        )]
        [TestCase(
            "while (true) { if (e.MoveNext()) Consume(null); else { break; } yield return e.Current; }"
        )]
        [TestCase(
            "void Replace(out IEnumerator cursor) { cursor = saved; } while (e.MoveNext()) { IEnumerator original = e; Replace(out e); yield return original.Current; }"
        )]
        [TestCase(
            "void Replace(out IEnumerator cursor, object value) { cursor = saved; } while (e.MoveNext()) { Replace(out e, e.Current); yield return e; }"
        )]
        [TestCase(
            "bool moved; if (moved = e.MoveNext()) yield return e.Current; else yield break;"
        )]
        [TestCase("bool moved; if (!(moved = e.MoveNext())) yield break; yield return e.Current;")]
        [TestCase(
            "bool moved; if (moved = !e.MoveNext()) yield break; else yield return e.Current;"
        )]
        [TestCase("bool moved; while ((moved = e.MoveNext()) != false) yield return e.Current;")]
        [TestCase(
            "bool moved; if ((moved = e.MoveNext()) && e.Current != null) yield return null;"
        )]
        [TestCase("bool? moved; if ((moved = e?.MoveNext()) ?? false) yield return e.Current;")]
        [TestCase(
            "do { if (saved.MoveNext()) yield return saved.Current; yield return e.Current; } while (e.MoveNext());"
        )]
        [TestCase(
            "do { yield return e.Current; e.MoveNext(); yield return e.Current; } while (e.MoveNext());"
        )]
        [TestCase(
            "bool Replace(out IEnumerator x) { x = Begin(); return true; } do { yield return e.Current; } while (e.MoveNext() && Replace(out saved));"
        )]
        [TestCase(
            "do { yield return e.Current; } while (e.MoveNext() && (e = e.Current as IEnumerator) != null);"
        )]
        [TestCase(
            "if (!e.MoveNext()) yield break; do { object item = e.Current; yield return item; } while (e.MoveNext());"
        )]
        [TestCase(
            "if (!e.MoveNext()) yield break; do { Consume(e.Current); } while (e.MoveNext());"
        )]
        [TestCase("do { object item = e.Current; Consume(item); } while (e.MoveNext());")]
        [TestCase("do { Consume(e?.Current); } while (e.MoveNext());")]
        [TestCase(
            "do { IEnumerator alias = e; yield return alias.Current; alias = saved; } while (e.MoveNext());"
        )]
        [TestCase(
            "do { IEnumerator alias = e; Consume(alias.Current); alias = saved; } while (e.MoveNext());"
        )]
        [TestCase(
            "do { object item = left.saved.Current; yield return item; } while (left.saved.MoveNext());"
        )]
        [TestCase(
            "do { if (saved.MoveNext()) Consume(saved.Current); Consume(e.Current); } while (e.MoveNext());"
        )]
        [TestCase("do { Consume(e.Current); e = Begin(); } while (e.MoveNext());")]
        [TestCase(
            "List<int>.Enumerator cursor = default; while (cursor.MoveNext()) { var copy = cursor; yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) yield return ((IEnumerator)cursor).Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { IEnumerator copy = cursor; yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { ValueCursor copy = cursor; ValueCursor next = copy; yield return next.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { ValueCursor copy = cursor; cursor = default; yield return copy.Current; }"
        )]
        [TestCase(
            "ValueCursor cursor = default; while (cursor.MoveNext()) { ValueCursor copy = cursor; if (copy.MoveNext()) Consume(copy.Current); yield return cursor.Current; }"
        )]
        [TestCase("IEnumerator alias; if ((alias = e).MoveNext()) yield return alias.Current;")]
        [TestCase("IEnumerator alias; if ((alias = e).MoveNext()) yield return e.Current;")]
        [TestCase("IEnumerator alias; while (e.MoveNext()) yield return (alias = e).Current;")]
        [TestCase(
            "IEnumerator alias; if ((alias = Begin()).MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = new Cursor()).MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator alias; List<int>.Enumerator cursor = default; if ((alias = cursor).MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = new Inherited { Current = null }).MoveNext()) yield return alias.Current;"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = saved = Begin()).MoveNext()) yield return saved.Current;"
        )]
        [TestCase(
            "IEnumerator alias; while ((alias = Begin()).MoveNext()) yield return alias.Current;"
        )]
        [TestCase("if ((left.saved = Begin()).MoveNext()) yield return left.saved.Current;")]
        [TestCase("if ((e = Begin()).MoveNext() && e.Current != null) yield return null;")]
        [TestCase("do { yield return e.Current; } while ((e = Begin()).MoveNext());")]
        [TestCase(
            "ValueCursor cursor = default; ValueCursor copy; while (cursor.MoveNext()) yield return (copy = cursor).Current;"
        )]
        [TestCase(
            "ValueCursor cursor = default; IEnumerator alias; while (cursor.MoveNext()) yield return (alias = cursor).Current;"
        )]
        [TestCase(
            "IEnumerator alias; if ((alias = e).MoveNext()) { e = saved; yield return alias.Current; }"
        )]
        public void ConsumptionAndUnrelatedMethodsAreSilent(string body)
        {
            Expect(PumpMethod(body));
        }

        [TestCase("for (bool moved = e.MoveNext(); moved; moved = e.MoveNext()) Consume(null);")]
        [TestCase(
            "for (bool moved = e.MoveNext(); moved; moved = e.MoveNext()) { e = Begin(); Consume(e.Current); }"
        )]
        public void CountedStepsNeedEachItem(string body)
        {
            Expect(PumpMethod(body), Pump, Pump);
        }

        [TestCase("Cursor", true)]
        [TestCase("ReadOnly", true)]
        [TestCase("ByRef", false)]
        [TestCase("Reference", false)]
        [TestCase("field", false)]
        [TestCase("local", false)]
        public void StructPropertiesCanReturnSeparateCopies(string receiver, bool warn)
        {
            const string members =
                @"
private List<int>.Enumerator field;
private List<int>.Enumerator Cursor { get; set; }
private ref readonly List<int>.Enumerator ReadOnly => ref field;
private ref List<int>.Enumerator ByRef => ref field;
private IEnumerator<int> Reference { get; set; }
";
            string body =
                $"List<int>.Enumerator local = default; while ({receiver}.MoveNext()) yield return {receiver}.Current;";
            Expect(members + PumpMethod(body), warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("IEnumerator Fresh => new Cursor();", true)]
        [TestCase("Cursor Fresh => new();", true)]
        [TestCase("Cursor Fresh { get => new Cursor(); }", true)]
        [TestCase("IEnumerator Fresh { get { return (new Cursor()); } }", true)]
        [TestCase("Cursor Fresh { get; } = new();", false)]
        [TestCase("IEnumerator Fresh => saved;", false)]
        [TestCase("IEnumerator Fresh => Child();", false)]
        public void ReferenceGettersCanProduceSeparateIterators(string property, bool warn)
        {
            const string loop =
                "IEnumerator Run() { while (Fresh.MoveNext()) yield return Fresh.Current; }";
            Expect(property + loop, warn ? new[] { Pump } : Array.Empty<string>());
        }

        [Test]
        public void StoringAFreshIteratorPreservesItsCurrentItem()
        {
            Expect(
                "IEnumerator Fresh => new Cursor(); "
                    + "IEnumerator Run() { var e = Fresh; while (e.MoveNext()) yield return e.Current; }"
            );
        }

        [TestCase("void Run() { while (field.MoveNext()) Consume(field.Current); }", true)]
        [TestCase("void Run() { while (shared.MoveNext()) Consume(shared.Current); }", true)]
        [TestCase(
            "void Run(in List<int>.Enumerator cursor) { while (cursor.MoveNext()) Consume(cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run() { ref readonly List<int>.Enumerator cursor = ref mutable; while (cursor.MoveNext()) Consume(cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run() { while (shelf.cursor.MoveNext()) Consume(shelf.cursor.Current); }",
            true
        )]
        [TestCase(
            "Subject(Subject other) { while (other.field.MoveNext()) Consume(other.field.Current); }",
            true
        )]
        [TestCase("Subject() { while (shared.MoveNext()) Consume(shared.Current); }", true)]
        [TestCase("void Run() { while (mutable.MoveNext()) Consume(mutable.Current); }", false)]
        [TestCase(
            "void Run(ref List<int>.Enumerator cursor) { while (cursor.MoveNext()) Consume(cursor.Current); }",
            false
        )]
        [TestCase(
            "void Run() { ref List<int>.Enumerator cursor = ref mutable; while (cursor.MoveNext()) Consume(cursor.Current); }",
            false
        )]
        [TestCase("void Run() { while (reference.MoveNext()) Consume(reference.Current); }", false)]
        [TestCase(
            "void Run(in IEnumerator cursor) { while (cursor.MoveNext()) Consume(cursor.Current); }",
            false
        )]
        [TestCase("void Run() { while (reader.MoveNext()) Consume(reader.Current); }", false)]
        [TestCase("void Run() { while (ReadOnly.MoveNext()) Consume(ReadOnly.Current); }", false)]
        [TestCase("Subject() { while (field.MoveNext()) Consume(field.Current); }", false)]
        [TestCase("static Subject() { while (shared.MoveNext()) Consume(shared.Current); }", false)]
        [TestCase(
            "void Run() { if (Snapshot.cursor.MoveNext()) Consume(Snapshot.cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run() { if (Live.cursor.MoveNext()) Consume(Live.cursor.Current); }",
            false
        )]
        [TestCase(
            "void Run() { if (Snapshot.reference.MoveNext()) Consume(Snapshot.reference.Current); }",
            false
        )]
        [TestCase(
            "void Run() { Shelf local = Snapshot; while (local.cursor.MoveNext()) Consume(local.cursor.Current); }",
            false
        )]
        [TestCase(
            "void Run(List<int>.Enumerator? e) { while (e?.MoveNext() == true) Consume(e?.Current); }",
            true
        )]
        [TestCase(
            "void Run(List<int>.Enumerator? e) { while (e?.MoveNext() ?? false) Consume(e?.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf? s) { while (s?.cursor.MoveNext() == true) Consume(s?.cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf? s) { while (s?.reference.MoveNext() == true) Consume(s?.reference.Current); }",
            false
        )]
        [TestCase(
            "void Run(Reader? e) { while (e?.MoveNext() ?? false) Consume(e?.Current); }",
            false
        )]
        [TestCase(
            "void Run(List<int>.Enumerator? e) { var local = e.Value; while (local.MoveNext()) Consume(local.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf s) { while (s.cursor.MoveNext()) { var copy = s; Consume(copy.cursor.Current); } }",
            false
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; while (s.reference.MoveNext()) Consume(copy.reference.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf s) { while (s.reference.MoveNext()) { var copy = s; Consume(copy.reference.Current); } }",
            false
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; while (s.cursor.MoveNext()) Consume(copy.cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { while (s.cursor.MoveNext()) { var copy = s; s.cursor = default; Consume(copy.cursor.Current); } }",
            false
        )]
        [TestCase(
            "void Run(Shelf s) { while (s.cursor.MoveNext()) { var copy = s; copy.cursor = default; Consume(copy.cursor.Current); } }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; copy.reference = Begin(); while (s.reference.MoveNext()) Consume(copy.reference.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; s.reference = Begin(); while (s.reference.MoveNext()) Consume(copy.reference.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; while (s.reference.MoveNext()) { s.reference = Begin(); Consume(copy.reference.Current); } }",
            false
        )]
        [TestCase(
            "void Run(Shelf s, Shelf other) { while (s.cursor.MoveNext()) { var copy = other; Consume(copy.cursor.Current); } }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { while (s.cursor.MoveNext()) { var copy = s; Consume(copy.reference.Current); } }",
            true
        )]
        [TestCase(
            "void Run(Shelf s) { var copy = s; while (copy.reference.MoveNext()) Consume(s.reference.Current); }",
            false
        )]
        [TestCase(
            "Subject() { Action a = () => { while (field.MoveNext()) Consume(field.Current); }; }",
            true
        )]
        [TestCase(
            "Subject() { void Step() { while (field.MoveNext()) Consume(field.Current); } }",
            true
        )]
        [TestCase(
            "static Subject() { Action a = () => { while (shared.MoveNext()) Consume(shared.Current); }; }",
            true
        )]
        [TestCase(
            "Subject() { Action a = () => { while (mutable.MoveNext()) Consume(mutable.Current); }; }",
            false
        )]
        [TestCase(
            "Subject() { Action a = () => { while (reference.MoveNext()) Consume(reference.Current); }; }",
            false
        )]
        [TestCase(
            "IEnumerator Run(IEnumerator[] es) { while (es[0].MoveNext()) yield return es[0].Current; }",
            false
        )]
        [TestCase(
            "void Run(List<int>.Enumerator[] es) { while (es[1].MoveNext()) Consume(es[1].Current); }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { var other = es; while (es[0].MoveNext()) Consume(other[0].Current); }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { const int first = 0; while (es[first].MoveNext()) Consume(es[0].Current); }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { while (es[0].MoveNext()) Consume(es[1].Current); }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es, IEnumerator[] other) { while (es[0].MoveNext()) Consume(other[0].Current); }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { while (es[0].MoveNext()) { es[0] = Begin(); Consume(es[0].Current); } }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { while (es[0].MoveNext()) { es[1] = Begin(); Consume(es[0].Current); } }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[] es, int i) { while (es[0].MoveNext()) { es[i] = Begin(); Consume(es[0].Current); } }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es, int i) { while (es[i++].MoveNext()) Consume(es[i++].Current); }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es, IEnumerator[] other) { while (es[0].MoveNext()) { es = other; Consume(es[0].Current); } }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { var alias = es; while (es[0].MoveNext()) { alias[0] = Begin(); Consume(es[0].Current); } }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[] es) { while (es[0].MoveNext()) { var keep = es[0]; es[0] = Begin(); Consume(keep.Current); } }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[] es, IEnumerator e) { es[0] = e; while (es[0].MoveNext()) Consume(e.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf[] es) { while (es[0].reference.MoveNext()) Consume(es[0].reference.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf[] es) { var other = es; while (es[0].cursor.MoveNext()) Consume(other[0].cursor.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf[] es) { var copy = es[0]; while (es[0].reference.MoveNext()) Consume(copy.reference.Current); }",
            false
        )]
        [TestCase(
            "void Run(Shelf[] es) { while (es[0].cursor.MoveNext()) { es[1] = default; Consume(es[0].cursor.Current); } }",
            false
        )]
        [TestCase(
            "void Run(Shelf[] es) { while (es[0].cursor.MoveNext()) { es[0] = default; Consume(es[0].cursor.Current); } }",
            true
        )]
        [TestCase(
            "void Run(Shelf[] es) { var copy = es[0]; while (es[0].cursor.MoveNext()) Consume(copy.cursor.Current); }",
            true
        )]
        [TestCase(
            "void Run(Shelf[] es) { while (es[0].reference.MoveNext()) { es[0].reference = Begin(); Consume(es[0].reference.Current); } }",
            true
        )]
        [TestCase(
            "void Run(IEnumerator[][] es) { var inner = es[0]; while (es[0][0].MoveNext()) Consume(inner[0].Current); }",
            false
        )]
        [TestCase(
            "void Run(IEnumerator[][] es) { while (es[0][0].MoveNext()) { es[0][0] = Begin(); Consume(es[0][0].Current); } }",
            true
        )]
        [TestCase(
            "IEnumerator[] Items => new IEnumerator[] { Begin() }; void Run() { while (Items[0].MoveNext()) Consume(Items[0].Current); }",
            true
        )]
        [TestCase(
            "IEnumerator[] Items { get => new[] { Begin() }; } void Run() { while (Items[0].MoveNext()) Consume(Items[0].Current); }",
            true
        )]
        [TestCase(
            "IEnumerator[] Items { get { return new[] { Begin() }; } } void Run() { while (Items[0].MoveNext()) Consume(Items[0].Current); }",
            true
        )]
        [TestCase(
            "IEnumerator[] Items => new[] { Begin() }; void Run() { var es = Items; while (es[0].MoveNext()) Consume(es[0].Current); }",
            false
        )]
        [TestCase(
            "IEnumerator[] Items { get; } = new[] { Begin() }; void Run() { while (Items[0].MoveNext()) Consume(Items[0].Current); }",
            false
        )]
        [TestCase(
            "IEnumerator[] items; IEnumerator[] Items => items; void Run() { while (Items[0].MoveNext()) Consume(Items[0].Current); }",
            false
        )]
        public void StructStepsRespectReadOnlyStorage(string member, bool warn)
        {
            const string storage =
                @"
private readonly List<int>.Enumerator field;
private static readonly List<int>.Enumerator shared;
private List<int>.Enumerator mutable;
private readonly IEnumerator reference;
private readonly Shelf shelf;
private Shelf mutableShelf;
private Shelf Snapshot => shelf;
private ref Shelf Live => ref mutableShelf;
private readonly Reader reader;
private ref readonly Reader ReadOnly => ref reader;
private struct Shelf { public List<int>.Enumerator cursor; public IEnumerator reference; }
private struct Reader : IEnumerator {
    private IEnumerator inner;
    public readonly bool MoveNext() => inner.MoveNext();
    public readonly object Current => inner.Current;
    public void Reset() => inner.Reset();
}
";
            Expect(storage + member, warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("Step", "null", true)]
        [TestCase("Step", "cursor.Current", false)]
        [TestCase("Read", "cursor.Current", false)]
        [TestCase("ReadAgain", "cursor.Current", false)]
        [TestCase("TypedStep<int>", "null", true)]
        [TestCase("StepAgain", "null", true)]
        [TestCase("TypedRead", "cursor.Current", false)]
        [TestCase("HiddenStep", "null", false)]
        [TestCase("HiddenRead", "cursor.Current", true)]
        public void OverridesKeepTheInterfaceContract(string type, string result, bool warn)
        {
            const string cursors =
                @"
private class Manual : IEnumerator {
    public virtual bool MoveNext() => false;
    public virtual object Current => null;
    public void Reset() { }
}
private class Step : Manual { public override bool MoveNext() => false; }
private class Read : Manual { public override object Current => null; }
private class ReadAgain : Read { public override object Current => null; }
private class HiddenStep : Manual { public new bool MoveNext() => false; }
private class HiddenRead : Manual { public new object Current => null; }
private class Typed<T> : IEnumerator<T> {
    public virtual bool MoveNext() => false;
    public virtual T Current => default;
    object IEnumerator.Current => Current;
    public void Reset() { }
    public void Dispose() { }
}
private class TypedStep<T> : Typed<T> { public override bool MoveNext() => false; }
private class StepAgain : TypedStep<int> { public override bool MoveNext() => false; }
private class TypedRead : Typed<int> { public override int Current => 0; }
";
            string body =
                $"{type} cursor = new(); while (cursor.MoveNext()) yield return {result};";
            Expect(cursors + PumpMethod(body), warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("Replace(ref e); yield return e.Current;", true)]
        [TestCase("var alias = e; Replace(ref e); yield return alias.Current;", false)]
        [TestCase("Replace(ref e, e.Current); yield return e;", false)]
        [TestCase("Inspect(in e); yield return e.Current;", false)]
        [TestCase("saved = e; Replace(ref saved); yield return saved.Current;", true)]
        [TestCase("var a = new[] { e }; Replace(ref a[0]); yield return a[0].Current;", true)]
        [TestCase("var a = new[] { e }; Replace(ref e); yield return a[0].Current;", false)]
        public void ReferenceArgumentsTakeEffectAfterArgumentEvaluation(string body, bool warn)
        {
            const string methods =
                @"
private void Replace(ref IEnumerator cursor, object item = null) { cursor = saved; }
private void Inspect(in IEnumerator cursor) { }";
            Expect(
                methods + PumpMethod($"while (e.MoveNext()) {{ {body} }}"),
                warn ? new[] { Pump } : Array.Empty<string>()
            );
        }

        [TestCase("var a = new[] { e }; while (e.MoveNext()) yield return a[0].Current;", false)]
        [TestCase(
            "IEnumerator[] a = { saved, e }; while (a[1].MoveNext()) yield return e.Current;",
            false
        )]
        [TestCase(
            "IEnumerator[] a; a = new[] { e, e }; while (a[0].MoveNext()) yield return a[1].Current;",
            false
        )]
        [TestCase(
            "var a = new[] { e, saved }; while (a[0].MoveNext()) yield return a[1].Current;",
            true
        )]
        [TestCase(
            "var a = new[] { e }; var b = new[] { saved }; while (a[0].MoveNext()) yield return b[0].Current;",
            true
        )]
        [TestCase(
            "var a = new[] { e }; var b = new[] { e }; a[0] = saved; while (e.MoveNext()) yield return b[0].Current;",
            false
        )]
        [TestCase(
            "var a = new[] { e }; a[0] = saved; while (e.MoveNext()) yield return a[0].Current;",
            true
        )]
        [TestCase(
            "var a = new[] { e }; int index = 0; a[index] = saved; while (e.MoveNext()) yield return a[0].Current;",
            true
        )]
        [TestCase(
            "var a = new[] { e, e = Begin() }; while (a[0].MoveNext()) yield return e.Current;",
            true
        )]
        [TestCase(
            "var a = new[] { e, e = Begin() }; while (a[1].MoveNext()) yield return e.Current;",
            false
        )]
        [TestCase(
            "var a = new[] { new[] { saved }, new[] { e } }; while (e.MoveNext()) yield return a[1][0].Current;",
            false
        )]
        [TestCase(
            "ValueCursor cursor = new(); var a = new[] { cursor }; while (cursor.MoveNext()) yield return a[0].Current;",
            true
        )]
        [TestCase(
            "ValueCursor cursor = new(); while (cursor.MoveNext()) { var a = new[] { cursor }; yield return a[0].Current; }",
            false
        )]
        public void ArrayInitializersCaptureEachElementInOrder(string body, bool warn)
        {
            Expect(PumpMethod(body), warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("new Holder(out e) { Item = e.Current }", true)]
        [TestCase("new Holder(out e, e.Current)", false)]
        public void ConstructorOutputsPrecedeObjectInitializers(string expression, bool warn)
        {
            const string holder =
                @"
private sealed class Holder {
    public object Item;
    public Holder(out IEnumerator iterator, object value = null) {
        iterator = Begin();
        Item = value;
    }
}";
            string body =
                $"while (e.MoveNext()) {{ var item = {expression}; yield return item.Item; }}";
            Expect(holder + PumpMethod(body), warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("public override bool MoveNext() => base.MoveNext();", false)]
        [TestCase("public override bool MoveNext() { return base.MoveNext(); }", false)]
        [TestCase("public override bool MoveNext() { base.MoveNext(); return false; }", true)]
        [TestCase("public bool Advance() => base.MoveNext();", true)]
        public void OnlyForwardedBaseStepsExposeTheInheritedCurrent(string member, bool warn)
        {
            string source =
                @"
private class Base : IEnumerator {
    public virtual bool MoveNext() => false;
    public object Current => null;
    public void Reset() { }
}
private class Derived : Base { "
                + member
                + " }";
            Expect(source, warn ? new[] { Pump } : Array.Empty<string>());
        }

        [TestCase("public bool MoveNext() => inner.MoveNext();")]
        [TestCase("bool IEnumerator.MoveNext() { return inner.MoveNext(); }")]
        [TestCase("public bool MoveNext() { if (ready) return inner.MoveNext(); return false; }")]
        [TestCase("public bool MoveNext() { return ready ? inner.MoveNext() : false; }")]
        [TestCase("public bool MoveNext() => ready && inner.MoveNext();")]
        public void DelegatingEnumeratorsCanExposeCurrentSeparately(string forward)
        {
            Expect(Wrapper(forward));
        }

        [TestCase("public bool MoveNext() { while (inner.MoveNext()) { } return false; }")]
        [TestCase("public bool MoveNext() { return !inner.MoveNext(); }")]
        [TestCase("public bool MoveNext() => new Cursor().MoveNext();")]
        [TestCase(
            "public bool MoveNext() { Func<bool> check = () => inner.MoveNext(); return check(); }"
        )]
        [TestCase("public bool MoveNext() { bool Check() => inner.MoveNext(); return Check(); }")]
        [TestCase("public bool MoveNext() => false; public bool Skip() => inner.MoveNext();")]
        public void NestedPumpsStillRequireCurrent(string method)
        {
            Expect(Wrapper(method), Pump);
        }

        [TestCase("return inner.MoveNext();")]
        [TestCase("return ready ? inner.MoveNext() : ready && inner.MoveNext();")]
        [TestCase("switch (ready) { case true: return inner.MoveNext(); default: return false; }")]
        public void PatternEnumeratorsCanForwardFieldSteps(string body)
        {
            Expect(
                @"private struct Adapter {
                private bool ready;
                private IEnumerator inner;
                public object Current => inner.Current;
                public bool MoveNext() { "
                    + body
                    + " } }"
            );
        }

        [TestCase("public static object Current => null; public bool MoveNext()")]
        [TestCase("private object Current => inner.Current; public bool MoveNext()")]
        [TestCase("public object Current { set { } } public bool MoveNext()")]
        [TestCase("public object Current { private get; set; } public bool MoveNext()")]
        [TestCase("public object Current => inner.Current; private bool MoveNext()")]
        [TestCase("public object Current => inner.Current; public bool MoveNext(int index)")]
        [TestCase("public object Current => inner.Current; public bool MoveNext<T>()")]
        public void APartialEnumeratorPatternDoesNotHideManualSteps(string members)
        {
            Expect(
                "private struct Adapter { private IEnumerator inner; "
                    + members
                    + " => inner.MoveNext(); }",
                Pump
            );
        }

        [Test]
        public void UnrelatedMoveNextMethodsDoNotHideManualSteps()
        {
            Expect(
                "private sealed class Driver { private IEnumerator inner; public bool MoveNext() => inner.MoveNext(); }",
                Pump
            );
        }

        [Test]
        public void InitializerWritesBelongToTheNewObject()
        {
            Expect(
                PumpMethod(
                    "Subject other = new Subject { saved = e }; while (saved.MoveNext()) yield return e.Current;"
                ),
                Pump
            );
            Expect(
                PumpMethod(
                    "Subject other = new Subject { saved = e }; while (other.saved.MoveNext()) yield return e.Current;"
                )
            );
        }

        [Test]
        public void ChainedConditionalReceiversKeepTheCorrectOwner()
        {
            Expect(
                PumpMethod("if (left?.saved?.MoveNext() == true) yield return left.saved.Current;")
            );
            Expect(
                PumpMethod(
                    "if (left?.saved?.MoveNext() == true) yield return right.saved.Current;"
                ),
                Pump
            );
            Expect(
                PumpMethod(
                    "if (left?.saved?.MoveNext() == true) yield return left?.saved?.Current;"
                )
            );
            Expect(
                PumpMethod("while (left?.saved?.MoveNext() == true) _ = left?.saved?.Current;"),
                Pump
            );
        }

        [Test]
        public void ASecondStepCannotObserveThePreviousResult()
        {
            Expect(PumpMethod("e.MoveNext(); e.MoveNext(); yield return e.Current;"), Pump);
        }

        [TestCase("yield return new Frame();")]
        [TestCase("yield return Buffers.WaitForEndOfFrame;")]
        [TestCase("Frame cachedFrame = Buffers.WaitForEndOfFrame; yield return null;")]
        [TestCase("yield return wait;")]
        [TestCase("yield return Wrap(wait) as Frame;")]
        [TestCase("yield return wait != null ? wait : new Frame();")]
        [TestCase("Consume(new global::UnityEngine.WaitForEndOfFrame()); yield return null;")]
        public void FrameWaitUsesTheUnitySymbolAndTheContainingIterator(string body)
        {
            Expect("IEnumerator Run(Frame wait) { " + body + " }", Wait);
        }

        [TestCase("while (true) yield return new WaitForSeconds(1);")]
        [TestCase("while (true) yield return new WaitForSeconds(delay++);")]
        [TestCase("do { yield return new WaitForSecondsRealtime(2); } while (true);")]
        [TestCase("for (;;) { yield return new WaitForFixedUpdate(); }")]
        [TestCase("foreach (int value in items) yield return (object)new WaitForSeconds(value);")]
        public void OnlyDirectLoopYieldConstructionsAllocate(string body)
        {
            Expect("IEnumerator Run(int[] items, int delay) { " + body + " }", Allocation);
        }

        [Test]
        public void TargetTypedConstructionIsAnAllocation()
        {
            Expect(
                "IEnumerator<WaitForSeconds> Run() { while (true) yield return new(1f); }",
                Allocation
            );
        }

        [TestCase("void Setup() { Consume(new Frame()); }")]
        [TestCase("IEnumerator Setup() { Consume(new Frame()); return Begin(); }")]
        [TestCase(
            "IEnumerator Setup() { Consume(new Frame()); IEnumerator Nested() { yield break; } return Nested(); }"
        )]
        [TestCase(
            "IEnumerator Run() { Action later = () => Consume(new Frame()); yield return null; }"
        )]
        [TestCase("IEnumerator Run() { yield return new WaitForSeconds(1); }")]
        [TestCase("IEnumerator Run() { yield return default(UnityEngine.WaitForEndOfFrame); }")]
        [TestCase("IEnumerator Run() { yield return (UnityEngine.WaitForEndOfFrame)null; }")]
        [TestCase("IEnumerator Run() { const Frame empty = null; yield return empty; }")]
        [TestCase("IEnumerator Run() { while (true) { yield return null; yield return cached; } }")]
        [TestCase("IEnumerator Run() { while (true) yield return Wrap(new WaitForSeconds(1)); }")]
        [TestCase(
            "IEnumerator Run() { while (true) { IEnumerator Nested() { yield return new WaitForSeconds(1); } yield return Nested(); } }"
        )]
        [TestCase("IEnumerator Run() { while (true) yield return new Other.WaitForSeconds(); }")]
        [TestCase("IEnumerator Run() { while (true) yield return new Other.WaitForEndOfFrame(); }")]
        [TestCase(
            "IEnumerator Run() { Consume(nameof(Buffers.WaitForEndOfFrame)); yield return null; }"
        )]
        public void OneShotDelaysAndUnrelatedScopesAreSilent(string members)
        {
            Expect(members);
        }

        [TestCase(Drop, "Begin()", "StartCoroutine")]
        [TestCase(Pump, "e.MoveNext()", "Current")]
        [TestCase(Wait, "new Frame()", "yield return null")]
        [TestCase(Allocation, "new Frame()", "Cache")]
        public void DiagnosticsIdentifyTheActionAndExplainTheRemedy(
            string id,
            string expression,
            string remedy
        )
        {
            Diagnostic diagnostic = Analyze(AllShapes)
                .Single(item => string.Equals(item.Id, id, StringComparison.Ordinal));
            Assert.AreEqual(
                expression,
                diagnostic.Location.SourceTree.GetText().ToString(diagnostic.Location.SourceSpan)
            );
            StringAssert.Contains(remedy, diagnostic.GetMessage());
        }

        [Test]
        public void OnlyDiscardedIteratorsAreNewDefaultWarnings()
        {
            ImmutableArray<Diagnostic> warnings = Analyze(AllShapes, optIn: false);
            Assert.AreEqual(Drop, warnings.Single().Id);
            Assert.AreEqual(DiagnosticSeverity.Warning, warnings.Single().Severity);
            Expect(AllShapes, Drop, Pump, Wait, Allocation);
        }

        [TestCase(Drop, "void Start() { Begin(); }")]
        [TestCase(Pump, "void Step(IEnumerator e) { e.MoveNext(); }")]
        [TestCase(Wait, "IEnumerator Run() { while (true) yield return new Frame(); }")]
        [TestCase(Allocation, "IEnumerator Run() { while (true) yield return new Frame(); }")]
        public void EachRuleCanBePromotedOrSuppressedIndependently(string id, string members)
        {
            ImmutableArray<Diagnostic> errors = Analyze(
                members,
                only: id,
                severity: ReportDiagnostic.Error
            );
            Assert.AreEqual(id, errors.Single().Id);
            Assert.AreEqual(DiagnosticSeverity.Error, errors.Single().Severity);
            Assert.IsEmpty(Analyze(members, only: id, severity: ReportDiagnostic.Suppress));
        }

        [Test]
        public void NarrowSuppressionInATestDriverDoesNotHideOtherSteps()
        {
            Expect(
                @"void Step(IEnumerator e) {
#pragma warning disable WUH036 // Synchronous driver with known one-shot waits.
    Consume(e.MoveNext());
#pragma warning restore WUH036
    Consume(e.MoveNext());
}",
                Pump
            );
        }

        [Test]
        public void GeneratedAndInactiveCodeIsExcluded()
        {
            Assert.IsEmpty(Analyze(AllShapes, path: "Actions.g.cs"));
            string guarded =
                "\n#if UNITY_EDITOR && UNITY_INCLUDE_TESTS\n" + AllShapes + "\n#endif\n";
            Assert.IsEmpty(Analyze(guarded));
            Assert.AreEqual(4, Analyze(guarded, editor: true).Length);
        }
    }
}
