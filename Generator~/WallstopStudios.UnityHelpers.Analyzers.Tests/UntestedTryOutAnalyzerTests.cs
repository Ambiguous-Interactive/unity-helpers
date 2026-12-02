// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Analyzers.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Linq;
    using Microsoft.CodeAnalysis;
    using Microsoft.CodeAnalysis.CSharp;
    using Microsoft.CodeAnalysis.Diagnostics;
    using NUnit.Framework;

    /// <summary>
    /// Pins the read of a <c>TryXxx</c> <c>out</c> value on a path where nobody looked at the
    /// call's <c>bool</c>.
    /// </summary>
    /// <remarks>
    /// The negative cases carry the weight. <c>if (TryX(out v))</c> and
    /// <c>if (!TryX(out v)) { return; }</c> are the overwhelming majority of every <c>TryXxx</c>
    /// call site in a tree, and a rule that reported them would be turned off the day it shipped;
    /// so would one that matched the discard rather than the read, because
    /// <c>_ = set.TryAdd(x, out Thing unused);</c> is a legitimate fire-and-forget (#629).
    /// </remarks>
    [TestFixture]
    public sealed class UntestedTryOutAnalyzerTests
    {
        private const string DiagnosticId = "WUH008";
        private const string StricterOptionName = "unity_helpers_wuh008_stricter";

        /// <summary>
        /// A consumer's own surface, so the fixtures prove the rule is about the <c>TryXxx</c>
        /// contract rather than about the BCL.
        /// </summary>
        private const string SupportTypes =
            @"namespace Support
              {
                  public sealed class Thing
                  {
                      public int Value;
                      public void Use() { }
                  }

                  public struct Point
                  {
                      public int X;
                      public int Y;
                  }

                  public sealed class Holder
                  {
                      public Thing Field;
                  }

                  public sealed class Source
                  {
                      public bool TryNext(out Thing thing) { thing = null; return false; }
                      public bool TryGetPoint(int key, out Point point) { point = default; return false; }
                      public bool TryGetPair(int key, out Thing first, out Thing second)
                      {
                          first = null;
                          second = null;
                          return false;
                      }
                      public int TryCount(out Thing thing) { thing = null; return 0; }
                      public bool TryPing() { return true; }
                      public bool TryFill(out Thing thing) { thing = null; return false; }
                  }
              }";

        private static Diagnostic Single(string body)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.AreEqual(1, reported.Length, "Expected exactly one diagnostic");
            return reported[0];
        }

        private static ImmutableArray<Diagnostic> Analyze(string body, bool stricter = false)
        {
            return Analyze(body, ReportDiagnostic.Default, stricter);
        }

        /// <summary>
        /// Compiles <paramref name="body"/> and runs the analyzer over it.
        /// </summary>
        /// <param name="body">Members of a static class in namespace <c>Consumer</c>.</param>
        /// <param name="reportedAs">
        /// What the compilation says about the diagnostic -- <see cref="ReportDiagnostic.Default"/>
        /// for a consumer who configures nothing, or anything else for the ruleset /
        /// <c>.editorconfig</c> entry they would write, expressed as the option Roslyn resolves both
        /// of them to.
        /// </param>
        /// <returns>Everything the analyzer reported.</returns>
        private static ImmutableArray<Diagnostic> Analyze(
            string body,
            ReportDiagnostic reportedAs,
            bool stricter = false,
            bool treeScoped = false
        )
        {
            string source =
                "using System;\n"
                + "using System.Collections.Generic;\n"
                + "using Support;\n"
                + "namespace Consumer { public static class Subject { "
                + body
                + " } }\n"
                + SupportTypes;

            List<MetadataReference> references = new List<MetadataReference>();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                {
                    references.Add(MetadataReference.CreateFromFile(assembly.Location));
                }
            }

            CSharpCompilation compilation = CSharpCompilation.Create(
                "ConsumerAssembly",
                new[]
                {
                    CSharpSyntaxTree.ParseText(
                        source,
                        new CSharpParseOptions(LanguageVersion.CSharp9)
                    ),
                },
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary
                ).WithSpecificDiagnosticOptions(
                    ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(
                        DiagnosticId,
                        reportedAs
                    )
                )
            );

            ImmutableArray<Diagnostic> compileErrors = compilation
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToImmutableArray();
            Assert.IsEmpty(
                compileErrors.Select(diagnostic => diagnostic.ToString()).ToArray(),
                "The fixture must compile"
            );

            AnalyzerOptions analyzerOptions = new AnalyzerOptions(
                ImmutableArray<AdditionalText>.Empty,
                new TestAnalyzerConfigOptionsProvider(
                    StricterOptionName,
                    stricter ? "true" : string.Empty,
                    treeScoped || stricter ? "true" : string.Empty
                )
            );

            return compilation
                .WithAnalyzers(
                    ImmutableArray.Create<DiagnosticAnalyzer>(new UntestedTryOutAnalyzer()),
                    analyzerOptions
                )
                .GetAnalyzerDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
        }

        [Test]
        public void AReadOfAnUntestedTryOutIsReportedAtTheRead()
        {
            Diagnostic reported = Single(
                @"public static void Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing thing);
                      thing.Use();
                  }"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
            string message = reported.GetMessage();
            StringAssert.Contains("TryGetValue", message);
            StringAssert.Contains("thing", message);

            Assert.AreEqual(
                "thing",
                reported.Location.SourceTree.GetText().ToString(reported.Location.SourceSpan),
                "the diagnostic must land on the read, not on the call"
            );
        }

        /// <summary>
        /// Every shape where the <c>bool</c> was dropped and the <c>out</c> was then read anyway.
        /// </summary>
        [TestCase(
            "an inline out declaration",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out Thing thing);
                  thing.Use();
              }"
        )]
        [TestCase(
            "a pre-declared local",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  Thing thing = null;
                  _ = map.TryGetValue(key, out thing);
                  thing.Use();
              }"
        )]
        [TestCase(
            "a statement-form call, with no discard at all",
            @"public static int Run(Dictionary<string, int> map, string key)
              {
                  map.TryGetValue(key, out int count);
                  return count;
              }"
        )]
        [TestCase(
            "a consumer's own TryXxx with a struct out",
            @"public static int Run(Source source, int key)
              {
                  _ = source.TryGetPoint(key, out Point point);
                  return point.X;
              }"
        )]
        [TestCase(
            "two out parameters where only the second is read",
            @"public static void Run(Source source, int key)
              {
                  _ = source.TryGetPair(key, out Thing first, out Thing second);
                  second.Use();
              }"
        )]
        [TestCase(
            "a read inside a nested block after the call",
            @"public static void Run(Dictionary<string, Thing> map, string key, bool flag)
              {
                  _ = map.TryGetValue(key, out Thing thing);
                  if (flag)
                  {
                      thing.Use();
                  }
              }"
        )]
        public void AnUntestedTryOutThatIsReadIsReported(string shape, string body)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.AreEqual(1, reported.Length, shape + " must report exactly once");
            Assert.AreEqual(DiagnosticId, reported[0].Id, shape + " must report only WUH008");
        }

        /// <summary>
        /// Everything the issue puts out of scope, plus the two tested shapes that make up nearly
        /// every <c>TryXxx</c> call site in a real tree.
        /// </summary>
        [TestCase(
            "an out discard, which has nothing to read",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out _);
              }"
        )]
        [TestCase(
            "a fire-and-forget whose out is never read",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out Thing unused);
              }"
        )]
        [TestCase(
            "the call tested by an if",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  if (map.TryGetValue(key, out Thing thing))
                  {
                      thing.Use();
                  }
              }"
        )]
        [TestCase(
            "the call tested by a negated early-return if",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  if (!map.TryGetValue(key, out Thing thing))
                  {
                      return;
                  }

                  thing.Use();
              }"
        )]
        [TestCase(
            "the call tested by a while",
            @"public static void Run(Source source)
              {
                  while (source.TryNext(out Thing thing))
                  {
                      thing.Use();
                  }
              }"
        )]
        [TestCase(
            "the result held in a local and tested through it",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  bool ok = map.TryGetValue(key, out Thing thing);
                  if (ok)
                  {
                      thing.Use();
                  }
              }"
        )]
        [TestCase(
            "a Try method that does not return bool",
            @"public static void Run(Source source)
              {
                  source.TryCount(out Thing thing);
                  thing.Use();
              }"
        )]
        [TestCase(
            "a bool Try method with no out at all",
            @"public static void Run(Source source, Thing thing)
              {
                  _ = source.TryPing();
                  thing.Use();
              }"
        )]
        [TestCase(
            "a read of a different variable",
            @"public static void Run(Dictionary<string, Thing> map, string key, Thing other)
              {
                  _ = map.TryGetValue(key, out Thing thing);
                  other.Use();
              }"
        )]
        [TestCase(
            "a read after an ordinary reassignment",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out Thing thing);
                  thing = new Thing();
                  thing.Use();
              }"
        )]
        [TestCase(
            "a read after a tested rebinding of the same variable",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out Thing thing);
                  if (!map.TryGetValue(key, out thing))
                  {
                      return;
                  }

                  thing.Use();
              }"
        )]
        public void AnOutValueThatWasTestedOrNeverReadIsNotReported(string shape, string body)
        {
            Assert.IsEmpty(Analyze(body), shape + " must not be reported");
        }

        /// <summary>
        /// A field names one slot only when it is static or reached through <c>this</c>, and those
        /// two are still tracked.
        /// </summary>
        [TestCase(
            "a static field",
            @"private static Thing Shared;
              public static void Run(Source source)
              {
                  _ = source.TryFill(out Shared);
                  Shared.Use();
              }"
        )]
        [TestCase(
            "an instance field through this",
            @"public sealed class Owner
              {
                  private Thing field;

                  public void Run(Source source)
                  {
                      _ = source.TryFill(out this.field);
                      this.field.Use();
                  }
              }"
        )]
        public void AnUntestedTryOutIntoAFieldOfThisIsReported(string shape, string body)
        {
            ImmutableArray<Diagnostic> reported = Analyze(body);
            Assert.AreEqual(1, reported.Length, shape + " must report exactly once");
            Assert.AreEqual(DiagnosticId, reported[0].Id, shape + " must report only WUH008");
        }

        /// <summary>
        /// A field symbol is shared by every instance, so it cannot pair a binding on one object
        /// with a read on another.
        /// </summary>
        /// <remarks>
        /// Tracking the field symbol alone reported <c>b.Field</c> here -- a slot nothing in the
        /// method had touched -- because <c>a.Field</c> and <c>b.Field</c> resolve to the same
        /// <c>IFieldSymbol</c>.
        /// </remarks>
        [Test]
        public void ABindingOnOneInstancesFieldDoesNotReportAReadOfAnothers()
        {
            Assert.IsEmpty(
                Analyze(
                    @"public static void Run(Source source, Holder a, Holder b)
                      {
                          _ = source.TryFill(out a.Field);
                          b.Field.Use();
                      }"
                ),
                "b.Field was never bound by the call, so nothing here is reportable"
            );
        }

        /// <summary>
        /// A <c>ref</c> argument is a write the analyzer already records as a binding, so it is not
        /// also a read.
        /// </summary>
        /// <remarks>
        /// Counting it both ways put the diagnostic on the <c>ref v</c> token of the REBINDING call
        /// -- the one line that does write the slot -- instead of on a use of the value.
        /// </remarks>
        [Test]
        public void ARefArgumentIsAWriteRatherThanAReadOfTheOutValue()
        {
            Assert.IsEmpty(
                Analyze(
                    @"private static void Fill(ref int value) { value = 0; }

                      public static void Run(Dictionary<string, int> map, string key)
                      {
                          _ = map.TryGetValue(key, out int value);
                          Fill(ref value);
                      }"
                ),
                "the ref argument rebinds the slot; it does not consume the untested value"
            );
        }

        /// <summary>
        /// One mistake is one warning. Reporting per use would put three squiggles on a single
        /// missing guard and train the reader to skip them.
        /// </summary>
        [Test]
        public void AValueReadThreeTimesAfterOneUntestedCallIsReportedOnce()
        {
            Diagnostic reported = Single(
                @"public static int Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing thing);
                      thing.Use();
                      thing.Use();
                      return thing.Value;
                  }"
            );

            Assert.AreEqual(DiagnosticId, reported.Id);
        }

        /// <summary>
        /// The opt-in stricter shape: a named local <c>out</c> the block never reads again is
        /// reported at the call, where <c>out _</c> is the repair.
        /// </summary>
        [Test]
        public void AStricterModeReportsANamedOutThatIsNeverRead()
        {
            const string body =
                @"public static void Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing unused);
                  }";

            Assert.IsEmpty(Analyze(body), "the default mode must keep the fire-and-forget quiet");

            ImmutableArray<Diagnostic> reported = Analyze(body, stricter: true);
            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
            string message = reported[0].GetMessage();
            StringAssert.Contains("TryGetValue", message);
            StringAssert.Contains("unused", message);
            StringAssert.Contains(
                "TryGetValue",
                reported[0].Location.SourceTree.GetText().ToString(reported[0].Location.SourceSpan),
                "the diagnostic must land on the call, where 'out _' belongs"
            );
        }

        [Test]
        public void AStricterModeReadsFileScopedOptions()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing unused);
                  }",
                ReportDiagnostic.Default,
                stricter: false,
                treeScoped: true
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(DiagnosticId, reported[0].Id);
        }

        /// <summary>
        /// A later write replaces the value before the read, so the call's <c>out</c> is unused.
        /// </summary>
        [Test]
        public void AStricterModeReportsAnOutOverwrittenBeforeItsRead()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Source source)
                  {
                      _ = source.TryFill(out Thing value);
                      value = new Thing();
                      value.Use();
                  }",
                stricter: true
            );

            Assert.AreEqual(1, reported.Length);
            StringAssert.Contains("TryFill", reported[0].GetMessage());
        }

        /// <summary>
        /// A conditional write does not run on every path, so a later read may still use the
        /// value the call wrote.
        /// </summary>
        [Test]
        public void AStricterModeKeepsAConditionalWriteFromHidingTheOut()
        {
            Assert.IsEmpty(
                Analyze(
                    @"public static void Run(Source source, bool condition)
                      {
                          _ = source.TryFill(out Thing value);
                          if (condition)
                          {
                              value = new Thing();
                          }

                          value.Use();
                      }",
                    stricter: true
                )
            );
        }

        /// <summary>
        /// A captured local's read is the default report; the stricter mode must not add a second
        /// unused-value report at the call.
        /// </summary>
        [Test]
        public void AStricterModeDoesNotDoubleReportACapturedRead()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Source source)
                  {
                      _ = source.TryFill(out Thing value);
                      Action consume = () => value.Use();
                      consume();
                  }",
                stricter: true
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(
                "value",
                reported[0].Location.SourceTree.GetText().ToString(reported[0].Location.SourceSpan),
                "the read in the lambda is the one place that needs the guard"
            );
        }

        /// <summary>
        /// A short-circuit write does not run on every path, so a later read may still use the
        /// value the first call wrote.
        /// </summary>
        [Test]
        public void AStricterModeKeepsAShortCircuitWriteFromHidingTheOut()
        {
            Assert.IsEmpty(
                Analyze(
                    @"public static void Run(Source source, bool condition)
                      {
                          _ = source.TryFill(out Thing value);
                          bool ok = condition && source.TryFill(out value);
                          if (!ok)
                          {
                              return;
                          }

                          value.Use();
                      }",
                    stricter: true
                )
            );
        }

        /// <summary>
        /// A <c>ref</c> use before the call can consume the value on the next loop iteration.
        /// </summary>
        [Test]
        public void AStricterModeCountsARefUseOnAnEarlierIteration()
        {
            Assert.IsEmpty(
                Analyze(
                    @"private static void Consume(ref Thing value) { }

                      public static void Run(Source source)
                      {
                          Thing value = null;
                          for (int index = 0; index < 2; index++)
                          {
                              Consume(ref value);
                              _ = source.TryFill(out value);
                          }
                      }",
                    stricter: true
                )
            );
        }

        [Test]
        public void AStricterModeCountsARefUseInADeconstructingForeach()
        {
            Assert.IsEmpty(
                Analyze(
                    @"private static void Consume(ref Thing value) { }

                      public static void Run(Source source)
                      {
                          Thing value = null;
                          (int, int)[] pairs = new (int, int)[1];
                          foreach ((int x, int y) in pairs)
                          {
                              Consume(ref value);
                              _ = source.TryFill(out value);
                          }
                      }",
                    stricter: true
                )
            );
        }

        /// <summary>
        /// A local declared inside the nested function is not a capture of an outer local.
        /// </summary>
        [Test]
        public void AStricterModeReportsAnUnusedOutInsideALambda()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Source source)
                  {
                      Action run = () => { source.TryFill(out Thing unused); };
                      run();
                  }",
                stricter: true
            );

            Assert.AreEqual(1, reported.Length);
            StringAssert.Contains("unused", reported[0].GetMessage());
        }

        /// <summary>
        /// Passing the value through <c>ref</c> can consume it, so the call is not an unused slot.
        /// </summary>
        [Test]
        public void AStricterModeTreatsARefArgumentAsConsumption()
        {
            Assert.IsEmpty(
                Analyze(
                    @"private static void Consume(ref int value) { value++; }

                      public static void Run(Dictionary<string, int> map, string key)
                      {
                          _ = map.TryGetValue(key, out int value);
                          Consume(ref value);
                      }",
                    stricter: true
                )
            );
        }

        /// <summary>
        /// A read before the call can run again on the next iteration, after the write.
        /// </summary>
        [Test]
        public void AStricterModeTreatsAReadInTheSameLoopAsConsumption()
        {
            Assert.IsEmpty(
                Analyze(
                    @"public static void Run(Source source)
                      {
                          Thing value = null;
                          for (int index = 0; index < 3; index++)
                          {
                              if (value != null)
                              {
                                  value.Use();
                              }

                              _ = source.TryFill(out value);
                          }
                      }",
                    stricter: true
                )
            );
        }

        /// <summary>
        /// A read after the call is the original WUH008 shape, even with the stricter option on.
        /// </summary>
        [Test]
        public void AStricterModeKeepsReportingTheReadRatherThanTheCall()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing thing);
                      thing.Use();
                  }",
                stricter: true
            );

            Assert.AreEqual(1, reported.Length);
            Assert.AreEqual(
                "thing",
                reported[0].Location.SourceTree.GetText().ToString(reported[0].Location.SourceSpan),
                "the read, not the call, is where the missing guard belongs"
            );
        }

        [TestCase(
            "a discard",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  _ = map.TryGetValue(key, out _);
              }"
        )]
        [TestCase(
            "a tested call",
            @"public static void Run(Dictionary<string, Thing> map, string key)
              {
                  if (map.TryGetValue(key, out Thing thing))
                  {
                      thing.Use();
                  }
              }"
        )]
        [TestCase(
            "an out bound to a static field",
            @"private static Thing Shared;
              public static void Run(Source source)
              {
                  _ = source.TryFill(out Shared);
              }"
        )]
        [TestCase(
            "an out bound to a parameter",
            @"public static void Run(Source source, Thing value)
              {
                  _ = source.TryFill(out value);
              }"
        )]
        public void AStricterModeIgnoresShapesThatDoNotNeedOutDiscard(string shape, string body)
        {
            Assert.IsEmpty(Analyze(body, stricter: true), shape + " must not be reported");
        }

        /// <summary>
        /// Each named local is its own slot: one read <c>out</c> must not hide an unused sibling.
        /// </summary>
        [Test]
        public void AStricterModeReportsTheUnusedSiblingAlongsideTheRead()
        {
            ImmutableArray<Diagnostic> reported = Analyze(
                @"public static void Run(Source source, int key)
                  {
                      _ = source.TryGetPair(key, out Thing first, out Thing second);
                      second.Use();
                  }",
                stricter: true
            );

            Assert.AreEqual(2, reported.Length);
            bool unusedSibling = false;
            bool untestedRead = false;
            foreach (Diagnostic diagnostic in reported)
            {
                string message = diagnostic.GetMessage();
                if (message.Contains("first"))
                {
                    unusedSibling = true;
                }
                if (message.Contains("second"))
                {
                    untestedRead = true;
                }
            }

            Assert.IsTrue(unusedSibling, "the unused 'first' slot must be reported");
            Assert.IsTrue(untestedRead, "the read of 'second' must keep its original report");
        }

        /// <summary>
        /// The consumer contract: on by default, so a project that has taken on this package gets
        /// the safety without discovering it, but never able to fail their build.
        /// </summary>
        [Test]
        public void TheDiagnosticIsOnByDefaultSuppressibleAndNeverAboveAWarning()
        {
            DiagnosticDescriptor descriptor =
                new UntestedTryOutAnalyzer().SupportedDiagnostics.Single(candidate =>
                    string.Equals(candidate.Id, DiagnosticId, System.StringComparison.Ordinal)
                );

            Assert.IsTrue(
                descriptor.IsEnabledByDefault,
                "a consumer using this package should get the safety without asking for it"
            );
            Assert.AreEqual(
                DiagnosticSeverity.Warning,
                descriptor.DefaultSeverity,
                "a warning is the ceiling; an error would fail a build over code that compiles"
            );

            const string offending =
                @"public static void Run(Dictionary<string, Thing> map, string key)
                  {
                      _ = map.TryGetValue(key, out Thing thing);
                      thing.Use();
                  }";

            Assert.IsNotEmpty(
                Analyze(offending, ReportDiagnostic.Default),
                "a consumer who configures nothing must still be told"
            );
            Assert.IsEmpty(
                Analyze(offending, ReportDiagnostic.Suppress),
                "and one who does not want it must be able to turn it off"
            );
        }

        private sealed class TestAnalyzerConfigOptionsProvider : AnalyzerConfigOptionsProvider
        {
            public override AnalyzerConfigOptions GlobalOptions => _global;

            private readonly AnalyzerConfigOptions _global;
            private readonly AnalyzerConfigOptions _tree;

            internal TestAnalyzerConfigOptionsProvider(
                string key,
                string globalValue,
                string treeValue
            )
            {
                _global = new TestAnalyzerConfigOptions(key, globalValue);
                _tree = new TestAnalyzerConfigOptions(key, treeValue);
            }

            public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
            {
                return _tree;
            }

            public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
            {
                return _tree;
            }
        }

        private sealed class TestAnalyzerConfigOptions : AnalyzerConfigOptions
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>(
                StringComparer.Ordinal
            );

            internal TestAnalyzerConfigOptions(string key, string value)
            {
                _values[key] = value;
            }

            public override bool TryGetValue(string key, out string value)
            {
                return _values.TryGetValue(key, out value);
            }
        }
    }
}
